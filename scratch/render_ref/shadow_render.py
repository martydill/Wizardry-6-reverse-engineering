"""Software version of EGA.DRV's MAZEDATA record draw (driver 0x0B93, WROOT thunk 0x36AC).

Shadow buffer: 4 planes of 0x2000 bytes, 40 bytes per row (320 px wide).
draw(rec, mode, placement):
  placement == 0xFFFF: tile = rec.tile; dest byte = (signed)rec.x + rec.skip + rec.y*40;
      for each tile row, copy rec.count bytes from source column (tile.b2 + rec.skip).
  otherwise (mirrored): tile = rec.tile, placement record gives x/y/skip/count; source
      starts at tile.b2 + tile.w - 1 - placement.skip and walks left with bit-reversed bytes.
  mode 0 overwrites, mode != 0 ORs into every plane.
"""
import struct

PAL = [(0,0,0),(255,255,255),(85,85,255),(255,85,255),(255,85,85),(255,255,85),(85,255,85),(85,255,255),
       (85,85,85),(170,170,170),(0,0,170),(170,0,170),(170,0,0),(170,85,0),(0,170,0),(0,170,170)]
REV = bytes(int(f"{b:08b}"[::-1], 2) for b in range(256))


class Maze:
    def __init__(self, data):
        self.data = data
        n, n2 = struct.unpack_from("<HH", data, 0)
        self.n, self.n2 = n, n2
        self.tiles = [struct.unpack_from("<HBBB", data, 4 + i * 5) for i in range(n)]
        self.recs = [data[4 + n * 5 + i * 5: 4 + n * 5 + i * 5 + 5] for i in range(n2)]
        self.pix = 4 + n * 5 + n2 * 5


class Shadow:
    def __init__(self):
        self.planes = [bytearray(0x2000) for _ in range(4)]

    def draw(self, maze, rec, mode, placement):
        r = maze.recs[rec]
        seg, b2, w, h = maze.tiles[r[0]]
        base = maze.pix + seg * 16
        psize = w * h
        if placement == 0xFFFF:
            p = r
            src = b2 + p[3]
            step, mirror = 1, False
        else:
            p = maze.recs[placement]
            src = b2 + w - 1 - p[3]
            step, mirror = -1, True
        count = p[4]
        if count == 0:
            return
        x = struct.unpack("b", bytes([p[1]]))[0] + p[3]
        di = x + p[2] * 40
        for row in range(h):
            for plane in range(4):
                s = base + plane * psize + src
                for i in range(count):
                    v = maze.data[s + i * step]
                    if mirror:
                        v = REV[v]
                    d = di + i
                    if 0 <= d < 0x2000:
                        if mode:
                            self.planes[plane][d] |= v
                        else:
                            self.planes[plane][d] = v
            di += 40
            src += w

    def image(self, x0=72, y0=32, w=176, h=112):
        from PIL import Image
        img = Image.new("RGB", (w, h))
        px = img.load()
        for y in range(h):
            for x in range(w):
                X, Y = x0 + x, y0 + y
                o = Y * 40 + X // 8
                bit = 0x80 >> (X % 8)
                c = sum(1 << p for p in range(4) if self.planes[p][o] & bit)
                px[x, y] = PAL[c]
        return img


def decode_rle(data):
    """MON*.PIC RLE (file_format_docs/MONSTER_PIC.md): 0x1000-byte chunks, last byte of each skipped."""
    out = bytearray()
    pos = 0
    while pos < len(data):
        chunk = data[pos:pos + 0x1000]
        i = 0
        while i < min(0xFFF, len(chunk)):
            c = chunk[i]
            if c == 0:
                return bytes(out)
            if c < 0x80:
                out += chunk[i + 1:i + 1 + c]
                i += 1 + c
            else:
                out += bytes([chunk[i + 1]]) * (256 - c)
                i += 2
        pos += 0x1000
    return bytes(out)


class Pic:
    """Decoded frames of a MON*.PIC file: list of (width, height, pixels) with 15 = transparent.

    Frame records are 24 bytes from offset 0; record 0's offset word doubles as the header length."""

    def __init__(self, raw):
        d = decode_rle(raw)
        hl = struct.unpack_from("<H", d, 0)[0]
        self.frames = []
        for f in range(hl // 24):
            o = f * 24
            off, wh = struct.unpack_from("<HH", d, o)
            mask = d[o + 4:o + 24]
            tw, th = wh & 0xFF, wh >> 8
            if tw == 0 or th == 0:
                self.frames.append(None)
                continue
            w, h = tw * 8, th * 8
            px = [15] * (w * h)
            ptr = off
            for t in range(tw * th):
                if t // 8 >= len(mask) or not mask[t // 8] & (1 << (t % 8)):
                    continue
                blk = d[ptr:ptr + 32]
                ptr += 32
                tx, ty = (t % tw) * 8, (t // tw) * 8
                for r in range(8):
                    for c in range(8):
                        bit = 0x80 >> c
                        v = sum(1 << p for p in range(4) if blk[r + p * 8] & bit)
                        px[(ty + r) * w + tx + c] = v
            self.frames.append((w, h, px))


def draw_sprite(shadow, frame, x, y, clip_left, clip_right):
    if frame is None:
        return
    w, h, px = frame
    for j in range(h):
        for i in range(w):
            v = px[j * w + i]
            X, Y = x + i, y + j
            if v == 15 or not (clip_left <= X < clip_right) or not (0 <= Y < 200):
                continue
            o = Y * 40 + X // 8
            bit = 0x80 >> (X % 8)
            for p in range(4):
                if v & (1 << p):
                    shadow.planes[p][o] |= bit
                else:
                    shadow.planes[p][o] &= ~bit & 0xFF
