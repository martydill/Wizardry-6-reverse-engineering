"""Build a SAVEGAME.DBS from NEWGAME.DBS plus roster characters from PCFILE.DBS.

The party is placed at a chosen map cell and facing, so "Resume saved game"
starts there. Used to capture reference frames of the game's own 3D view.

usage: python3 -I make_savegame.py NEWGAME.DBS PCFILE.DBS OUT MAP COL ROW FACING [--slots 0,1]
COL/ROW are world coordinates; facing 0=+row 1=+col 2=-row 3=-col.
"""
import argparse, struct

HEADER, REC, PARTY = 0x19E, 0xC0E, 0xC27E


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("newgame"); ap.add_argument("pcfile"); ap.add_argument("out")
    for n in ("map", "col", "row", "facing"):
        ap.add_argument(n, type=int)
    ap.add_argument("--slots", default="0,1")
    a = ap.parse_args()
    write(a.newgame, a.pcfile, a.out, a.map, a.col, a.row, a.facing, [int(s) for s in a.slots.split(",")])


def write(newgame, pcfile, out, m, col, row, facing, slots):
    data = bytearray(open(newgame, "rb").read())
    pc = open(pcfile, "rb").read()
    size, _, first = struct.unpack_from("<HHH", pc, 0)
    base = HEADER + m * REC
    for b in range(12):
        oc, orow = data[base + 0x1E0 + b], data[base + 0x1EC + b]
        if oc <= col < oc + 8 and orow <= row < orow + 8:
            break
    else:
        raise SystemExit("no block covers that cell")
    words = [m, col, row, col - oc, row - orow, b, facing]
    for i, w in enumerate(words):
        struct.pack_into("<H", data, PARTY + i * 2, w)
        struct.pack_into("<H", data, PARTY + (7 + i) * 2, w)
    struct.pack_into("<H", data, PARTY + 32 * 2, len(slots))
    for s in slots:
        data += pc[first + s * size: first + (s + 1) * size]
    open(out, "wb").write(bytes(data))


if __name__ == "__main__":
    main()
