"""Decoder for Wizardry 6 monster .PIC images.

The .PIC files contain RLE-compressed sprite data for individual monsters.
Each file decompresses to a small sprite (typically 48×68 or 64×51 pixels),
not a full-screen image.

Compression scheme (high-bit RLE):
  - 0x00: Terminator (end of compressed stream)
  - Byte with bit 7 clear (< 0x80): Read next N literal bytes
  - Byte with bit 7 set (>= 0x80): Repeat next byte (-N) times (two's complement)

After RLE decompression (see file_format_docs/MONSTER_PIC.md):
  - Bytes 0..header_len-1: 24-byte frame records, starting at offset 0. The
    first word is record 0's payload offset, which is also header_len
    (0x0258 = 600 bytes = 25 records).
  - The rest: sparse tiled planar pixel data for the frames.

The game numbers frames from 1: frame N is record N-1. Use
``decode_pic_records`` when frame numbers must match the game's;
``decode_pic_frames`` drops empty records and renumbers what is left.
"""

from __future__ import annotations

from dataclasses import dataclass
import struct

from bane.data.sprite_decoder import DEFAULT_16_PALETTE, TITLEPAG_PALETTE, Sprite, EGADecoder


PIC_DATA_SIZE = 0x5800
PIC_WIDTH = 256
PIC_HEIGHT = 176
PIC_FRAME_RECORD_SIZE = 24
PIC_MAX_RECORDS = 25          # the game's frame table is 0x258 bytes
PIC_MASK_BYTES = 20
PIC_MAX_TILES = PIC_MASK_BYTES * 8  # the mask can describe at most 160 tiles


@dataclass(frozen=True)
class PicHeader:
    total_size: int
    header_len: int


def _decode_rle(data: bytes) -> bytes:
    """Decode Wizardry 6 RLE compression.

    Exact port of the reference implementation:
    https://github.com/kirbunkle/wizardry6PicUnpacker

    The compressor writes the file in 0x1000-byte chunks. Each chunk starts with
    a control byte, and the decompressor reads the file 0x1000 bytes at a time,
    processing only bytes at indices 0..0x0FFE (i < 0x0FFF) as potential control
    bytes within each chunk. 0x00 is a true end-of-stream terminator.

    Encoding rules:
      * 0x00: End of stream — stop decompression
      * Byte with bit 7 clear (0x01–0x7F): Read next N literal bytes
      * Byte with bit 7 set  (0x80–0xFF): Repeat next byte (256 - N) times
    """
    CHUNK = 0x1000
    out = bytearray()
    done = False
    offset = 0

    while not done and offset < len(data):
        chunk = data[offset:offset + CHUNK]
        offset += CHUNK
        i = 0
        while i < 0x0FFF:
            if i >= len(chunk):
                break
            ctrl = chunk[i]; i += 1
            if ctrl == 0x00:
                done = True
                break
            elif (ctrl & 0x80) == 0x00:
                for _ in range(ctrl):
                    if i < len(chunk):
                        out.append(chunk[i]); i += 1
            else:
                if i < len(chunk):
                    value = chunk[i]; i += 1
                    out.extend([value] * (256 - ctrl))

    return bytes(out)


def _parse_frame_records(
    decompressed: bytes,
    header_size: int,
    *,
    max_records: int | None = PIC_MAX_RECORDS,
    max_tiles: int | None = PIC_MAX_TILES,
) -> list[tuple[int, int, int, bytes] | None]:
    """Parse the frame table into one entry per record (None for an empty one).

    The list index is the record number, so record ``i`` is the game's frame
    ``i + 1``. Each record is 24 bytes: word 0 = payload offset, word 1 =
    dimensions (low byte = width in tiles, high byte = height in tiles), then
    a 20-byte LSB-first tile presence mask. A record is empty when either
    dimension is zero, or when it has more tiles than the mask can describe.
    At most 25 records are read, as the game's table never has more.
    ``max_records`` / ``max_tiles`` = None lift those two limits.
    """
    record_count = header_size // PIC_FRAME_RECORD_SIZE
    if max_records is not None:
        record_count = min(record_count, max_records)
    records: list[tuple[int, int, int, bytes] | None] = []

    for idx in range(record_count):
        start = idx * PIC_FRAME_RECORD_SIZE
        end = start + PIC_FRAME_RECORD_SIZE
        if end > len(decompressed):
            break

        record_data = decompressed[start:end]
        offset, wh = struct.unpack("<2H", record_data[:4])
        mask_bytes = record_data[4:]  # 20 bytes

        width_tiles = wh & 0xFF
        height_tiles = (wh >> 8) & 0xFF
        if (
            width_tiles == 0
            or height_tiles == 0
            or (max_tiles is not None and width_tiles * height_tiles > max_tiles)
        ):
            records.append(None)
            continue

        records.append((offset, width_tiles, height_tiles, mask_bytes))

    return records


def _iter_frame_entries(
    decompressed: bytes,
    header_size: int,
) -> list[tuple[int, int, int, bytes]]:
    """Non-empty frame records in table order (renumbered: see _parse_frame_records).

    Kept as before: every record in the header (no 25-record cap), and frames
    of any tile count (tiles past the 160 the mask describes are absent).
    """
    records = _parse_frame_records(decompressed, header_size, max_records=None, max_tiles=None)
    return [r for r in records if r is not None]


def _decode_frame(
    decompressed: bytes,
    offset: int,
    width_tiles: int,
    height_tiles: int,
    mask_bytes: bytes,
    msb_first: bool,
) -> Sprite:
    """Decode one frame record's sparse tiles into a Sprite.

    Absent tiles are 0xFF (palette index 15, transparent). If the payload is
    cut short, the tiles that are there are drawn and the rest stay absent.
    """
    total_tiles = width_tiles * height_tiles
    full_data = bytearray(b"\xff" * (total_tiles * 32))
    ptr = offset

    # Tile indices are row-major; mask bit N (LSB-first) = tile N.
    for tile_idx in range(total_tiles):
        byte_pos = tile_idx // 8
        if byte_pos >= len(mask_bytes) or not mask_bytes[byte_pos] & (1 << (tile_idx % 8)):
            continue
        if ptr + 32 > len(decompressed):
            break
        full_data[tile_idx * 32:(tile_idx + 1) * 32] = decompressed[ptr:ptr + 32]
        ptr += 32

    decoder = EGADecoder(palette=list(TITLEPAG_PALETTE))
    return decoder.decode_tiled_planar(
        bytes(full_data), width_tiles * 8, height_tiles * 8, msb_first=msb_first
    )


def _decompress_with_header(data: bytes, header_skip: int | None) -> tuple[bytes, int]:
    decompressed = _decode_rle(data)
    if len(decompressed) < 2:
        raise ValueError(f"Decompressed data too short: {len(decompressed)} bytes")

    header_size = struct.unpack("<H", decompressed[:2])[0] if header_skip is None else header_skip
    if len(decompressed) < header_size:
        raise ValueError(f"Decompressed data ({len(decompressed)} bytes) < header size ({header_size} bytes)")
    return decompressed, header_size


def decode_pic_records(
    data: bytes,
    header_skip: int | None = None,
    msb_first: bool = True,
) -> list[Sprite | None]:
    """Decode a .PIC file into one entry per frame record (None = empty record).

    Index ``i`` is the game's frame ``i + 1``.
    """
    decompressed, header_size = _decompress_with_header(data, header_skip)
    return [
        None if rec is None else _decode_frame(decompressed, *rec, msb_first=msb_first)
        for rec in _parse_frame_records(decompressed, header_size)
    ]


def decode_pic_frames(
    data: bytes,
    header_skip: int | None = None,
    msb_first: bool = True,
) -> list[Sprite]:
    """Decode the non-empty frames of a .PIC file, in table order.

    Empty records are dropped, so list positions are not the game's frame
    numbers when a file has gaps; use decode_pic_records for those.

    This keeps its original behaviour, which callers that pick frames by list
    position (e.g. loaders/render_credits.py) rely on: no 25-record cap,
    frames over 160 tiles are decoded (tiles the mask cannot describe are
    transparent), and a frame whose payload runs past the data is dropped.
    """
    decompressed, header_size = _decompress_with_header(data, header_skip)
    frames: list[Sprite] = []
    for offset, width_tiles, height_tiles, mask_bytes in _iter_frame_entries(decompressed, header_size):
        byte_len = sum(b.bit_count() for b in mask_bytes) * 32
        if offset + byte_len > len(decompressed):
            continue
        frames.append(
            _decode_frame(decompressed, offset, width_tiles, height_tiles, mask_bytes, msb_first)
        )
    return frames


def _transpose_packed_to_planar_OLD(data: bytes, header_size: int = 0x258) -> bytes:
    """Transpose packed 4bpp data to tiled planar format.

    Based on the reference implementation at:
    https://github.com/kirbunkle/wizardry6PicUnpacker

    The first header_size bytes are preserved as-is.
    After that, packed 4bpp data (2 pixels per byte) is transposed into
    tiled planar format where each 32-byte block contains 4 planes of 8 bytes each.
    """
    # Preserve header
    out = bytearray(data[:header_size])

    # Transpose remaining data
    i = header_size
    read_mask = 0x80

    while i < len(data):
        j_start = len(out)
        # Reserve space for 32 bytes (4 planes * 8 bytes)
        out.extend([0] * 32)

        # Process 32 input bytes (64 pixels)
        j = j_start
        while j < j_start + 8:
            if i >= len(data):
                break

            val = data[i]
            i += 1

            # High nibble (bits 7-4) - pixel 0
            if val & 0x80: out[j + 24] |= read_mask  # bit 7 -> plane 3
            if val & 0x40: out[j + 16] |= read_mask  # bit 6 -> plane 2
            if val & 0x20: out[j + 8]  |= read_mask  # bit 5 -> plane 1
            if val & 0x10: out[j]      |= read_mask  # bit 4 -> plane 0

            read_mask >>= 1

            # Low nibble (bits 3-0) - pixel 1
            if val & 0x08: out[j + 24] |= read_mask  # bit 3 -> plane 3
            if val & 0x04: out[j + 16] |= read_mask  # bit 2 -> plane 2
            if val & 0x02: out[j + 8]  |= read_mask  # bit 1 -> plane 1
            if val & 0x01: out[j]      |= read_mask  # bit 0 -> plane 0

            read_mask >>= 1

            if read_mask == 0:
                j += 1
                read_mask = 0x80

    return bytes(out)


def decode_pic_bytes(
    data: bytes,
    width: int | None = None,
    height: int | None = None,
    layout: str = "planar-row",
    header_skip: int | None = None,
    plane_order: list[int] | None = None,
    frame_index: int = 0,
    msb_first: bool = True,
) -> Sprite:
    """Decode a .PIC file into a Sprite.

    Args:
        data: Raw RLE-compressed .PIC bytes.
        width: Sprite width in pixels (if None, auto-detect from payload size).
        height: Sprite height in pixels (if None, auto-detect from payload size).
        layout: Ignored (kept for compatibility).
        header_skip: If provided, override the header length from the file.
        plane_order: Ignored (kept for compatibility).
        frame_index: 0-based index into the non-empty frames.
        msb_first: Bit order of the tile planes (MSB = leftmost pixel).
    """
    # Try frame table decoding first (common for monster PICs)
    frames = decode_pic_frames(data, header_skip=header_skip, msb_first=msb_first)
    if frames:
        if frame_index < 0 or frame_index >= len(frames):
            raise IndexError(f"Frame index {frame_index} out of range (0..{len(frames) - 1})")
        return frames[frame_index]

    # Fallback to single-frame decode
    decompressed = _decode_rle(data)
    if len(decompressed) < 2:
        raise ValueError(f"Decompressed data too short: {len(decompressed)} bytes")

    header_size = struct.unpack("<H", decompressed[:2])[0] if header_skip is None else header_skip
    if len(decompressed) < header_size:
        raise ValueError(f"Decompressed data ({len(decompressed)} bytes) < header size ({header_size} bytes)")

    payload = decompressed[header_size:]

    # Auto-detect dimensions if not provided
    if width is None or height is None:
        # For tiled planar: each 32-byte tile = 64 pixels
        payload_size = len(payload)
        tiles = payload_size // 32
        total_pixels = tiles * 64

        # Try common sprite dimensions (in order of likelihood)
        candidates = [(48, 68), (64, 51), (32, 102), (96, 34), (64, 48), (68, 48), (40, 80)]
        for w, h in candidates:
            if w * h == total_pixels:
                width, height = w, h
                break

        # Fallback if no exact match
        if width is None or height is None:
            width = 64
            height = max(1, total_pixels // 64)

    # Decode from tiled planar format (row-major tile order)
    decoder = EGADecoder(palette=list(TITLEPAG_PALETTE))
    sprite = decoder.decode_tiled_planar(payload, width, height, msb_first=msb_first)

    return sprite


def decode_pic_file(
    path: str,
    width: int | None = None,
    height: int | None = None,
    layout: str = "planar-row",
    header_skip: int | None = None,
    plane_order: list[int] | None = None,
    frame_index: int = 0,
    msb_first: bool = True,
) -> Sprite:
    """Load and decode a .PIC file from disk.

    Args:
        path: Path to the .PIC file.
        width: Sprite width (if None, auto-detect).
        height: Sprite height (if None, auto-detect).
        layout: Ignored (kept for compatibility).
        header_skip: If provided, override the header length from the file.
        plane_order: Ignored (kept for compatibility).
    """
    with open(path, "rb") as handle:
        data = handle.read()
    return decode_pic_bytes(
        data,
        width=width,
        height=height,
        layout=layout,
        header_skip=header_skip,
        plane_order=plane_order,
        frame_index=frame_index,
        msb_first=msb_first,
    )
