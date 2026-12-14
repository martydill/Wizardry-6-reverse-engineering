"""Tests for the monster .PIC decoder (file_format_docs/MONSTER_PIC.md)."""

import struct

from bane.data.pic_decoder import decode_pic_frames, decode_pic_records


def _rle(raw: bytes) -> bytes:
    """Encode as literal runs only (enough for files under one 0x1000 chunk)."""
    out = bytearray()
    for i in range(0, len(raw), 127):
        part = raw[i:i + 127]
        out.append(len(part))
        out += part
    out.append(0)
    assert len(out) < 0xFFF
    return bytes(out)


def _tile(color: int) -> bytes:
    return b"".join(bytes([0xFF if (color >> p) & 1 else 0x00] * 8) for p in range(4))


def _record(header: bytearray, index: int, offset: int, w: int, h: int, mask: bytes) -> None:
    struct.pack_into("<HH", header, index * 24, offset, (h << 8) | w)
    header[index * 24 + 4:index * 24 + 4 + len(mask)] = mask


def _pic_with_gaps() -> bytes:
    header = bytearray(600)
    _record(header, 0, 600, 1, 1, b"\x01")          # frame 1: one tile, colour 1
    # record 1 empty                                 # frame 2
    _record(header, 2, 632, 2, 1, b"\x02")          # frame 3: right tile only, colour 2
    _record(header, 3, 664, 1, 1, b"\x01")          # frame 4: colour 4
    _record(header, 4, 696, 13, 13, b"\xff" * 20)   # frame 5: 169 tiles > 160, unusable
    return _rle(bytes(header) + _tile(1) + _tile(2) + _tile(4))


def test_records_keep_game_frame_numbers():
    records = decode_pic_records(_pic_with_gaps())
    assert len(records) == 25
    assert records[0] is not None and records[0].pixels[0] == 1
    assert records[1] is None
    assert records[2] is not None and (records[2].width, records[2].height) == (16, 8)
    assert records[3] is not None and records[3].pixels[0] == 4
    assert records[4] is None  # more tiles than the 20-byte mask can describe
    assert all(r is None for r in records[5:])


def test_absent_tiles_are_transparent_and_present_tiles_follow_mask():
    sprite = decode_pic_records(_pic_with_gaps())[2]
    assert sprite.pixels[0] == 15   # tile 0 absent
    assert sprite.pixels[8] == 2    # tile 1 present


def test_frames_drop_empty_records():
    frames = decode_pic_frames(_pic_with_gaps())
    assert [f.pixels[0] for f in frames] == [1, 15, 4]


def test_truncated_payload_keeps_frame_with_available_tiles():
    header = bytearray(600)
    _record(header, 0, 600, 2, 1, b"\x03")  # two tiles, only one stored
    sprite = decode_pic_records(_rle(bytes(header) + _tile(5)))[0]
    assert sprite is not None
    assert sprite.pixels[0] == 5
    assert sprite.pixels[8] == 15


def test_frames_keep_original_behaviour_for_callers_that_index_by_position():
    header = bytearray(600)
    _record(header, 0, 600, 2, 1, b"\x03")           # two tiles, only one stored: dropped
    _record(header, 1, 600, 21, 8, b"\x01")          # 168 tiles > 160: still decoded
    frames = decode_pic_frames(_rle(bytes(header) + _tile(5)))
    assert len(frames) == 1
    assert (frames[0].width, frames[0].height) == (168, 64)
    assert frames[0].pixels[0] == 5
