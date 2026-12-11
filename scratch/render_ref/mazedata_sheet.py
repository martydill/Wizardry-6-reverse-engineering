"""Decode MAZEDATA.EGA tiles (see file_format_docs/MAZEDATA_EGA.md) into a labelled contact sheet.

usage: python3 -I mazedata_sheet.py MAZEDATA.EGA OUT.png
"""
import struct, sys
from PIL import Image, ImageDraw

PAL = [(0,0,0),(255,255,255),(85,85,255),(255,85,255),(255,85,85),(255,255,85),(85,255,85),(85,255,255),
       (85,85,85),(170,170,170),(0,0,170),(170,0,170),(170,0,0),(170,85,0),(0,170,0),(0,170,170)]


def tiles(data):
    n, n2 = struct.unpack_from("<HH", data, 0)
    pix = 4 + n * 5 + n2 * 5
    out = []
    for i in range(n):
        seg, b2, w, h = struct.unpack_from("<HBBB", data, 4 + i * 5)
        off = pix + seg * 16 + b2
        img = Image.new("RGB", (max(1, w * 8), max(1, h)))
        bpr = w
        ps = bpr * h
        px = img.load()
        for y in range(h):
            for x in range(w * 8):
                c = 0
                for p in range(4):
                    if data[off + p * ps + y * bpr + x // 8] & (0x80 >> (x % 8)):
                        c |= 1 << p
                px[x, y] = PAL[c]
        out.append(img)
    return out


def main():
    data = open(sys.argv[1], "rb").read()
    ts = tiles(data)
    cols = 12
    cw, ch = 180, 140
    sheet = Image.new("RGB", (cols * cw, ((len(ts) + cols - 1) // cols) * ch), (40, 40, 60))
    d = ImageDraw.Draw(sheet)
    for i, t in enumerate(ts):
        x, y = (i % cols) * cw, (i // cols) * ch
        sheet.paste(t, (x + 2, y + 14))
        d.text((x + 2, y + 1), f"{i} {t.width}x{t.height}", fill=(255, 255, 0))
    sheet.save(sys.argv[2])


if __name__ == "__main__":
    main()
