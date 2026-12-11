#!/usr/bin/env python3
"""Write a synthetic NEWGAME.DBS (0xC2C0 bytes) for smoke-testing the map editor.

The content is invented (no game data): map 0 gets three blocks with walls, doors,
features, special bits, a lair seed, encounter tables and a few events of each kind.

With --names it also writes small invented SCENARIO.DBS, MASTER.HDR, DISK.HDR,
MSG.DBS, MSG.HDR and MISC.HDR files next to it, so name lookups can be tested.
The Huffman tree is a complete 8-level tree, so every code is the raw byte.

Usage: python scratch/make_synthetic_newgame.py OUT_PATH [--names]
"""
import struct
import sys

HDR, REC, A = 0x19E, 0xC0E, 0x542


def setbits(buf, off, idx, width, val):
    p = idx * width
    for i in range(width):
        b = p + i
        if (val >> i) & 1:
            buf[off + b // 8] |= 1 << (b % 8)
        else:
            buf[off + b // 8] &= ~(1 << (b % 8)) & 0xFF


def main(out):
    data = bytearray(HDR + 16 * REC + 0x42)
    base = HDR
    rec = bytearray(REC)
    origins = {0: (120, 110), 1: (128, 110), 2: (120, 118)}
    for b, (c, r) in origins.items():
        rec[0x1E0 + b] = c
        rec[0x1EC + b] = r
        for i in range(8):
            setbits(rec, 0x60, b * 64 + 7 * 8 + i, 2, 2)   # +row border
            setbits(rec, 0x120, b * 64 + i * 8 + 7, 2, 2)  # +col border
    # interior walls / doors in block 0
    for row in range(1, 7):
        setbits(rec, 0x120, 0 * 64 + row * 8 + 3, 2, 2)
    setbits(rec, 0x120, 0 * 64 + 4 * 8 + 3, 2, 3)   # door
    setbits(rec, 0x60, 0 * 64 + 2 * 8 + 5, 2, 1)    # doorway
    setbits(rec, 0x120, 0 * 64 + 3 * 8 + 7, 2, 3)   # door into block 1
    setbits(rec, 0x60, 0 * 64 + 7 * 8 + 2, 2, 0)    # opening into block 2
    # features
    setbits(rec, 0x1F8, 0 * 64 + 1 * 8 + 1, 4, 3); setbits(rec, 0x378, 0 * 64 + 1 * 8 + 1, 2, 2)  # sconce
    setbits(rec, 0x1F8, 0 * 64 + 5 * 8 + 6, 4, 4); setbits(rec, 0x378, 0 * 64 + 5 * 8 + 6, 2, 1)  # fountain
    setbits(rec, 0x1F8, 1 * 64 + 2 * 8 + 2, 4, 0xE)  # pit
    setbits(rec, 0x1F8, 1 * 64 + 4 * 8 + 4, 4, 0xB); setbits(rec, 0x378, 1 * 64 + 4 * 8 + 4, 2, 0)
    setbits(rec, 0x43A, 1 * 64 + 2 * 8 + 2, 1, 1)   # special A
    for c in range(2, 6):
        setbits(rec, 0x49A, 2 * 64 + 3 * 8 + c, 1, 1)  # special B
    # lair seed in block 2
    setbits(rec, 0x4FA, 2 * 5 + 0, 3, 4); setbits(rec, 0x512, 2 * 5 + 0, 3, 5)
    for c in range(8):
        setbits(rec, 0x120, 2 * 64 + 4 * 8 + c, 2, 2) if c in (1,) else None
    # encounter tables
    for t in range(8):
        for r in range(4):
            for tier in range(3):
                rec[t * 12 + r * 3 + tier] = (t * 10 + r * 3 + tier) % 200
    rec[0x52A + 0] = 0x21; rec[0x536 + 0] = 70
    rec[0x52A + 2] = 0x43; rec[0x536 + 2] = 50
    # events (structure of arrays in chunk B)
    events = [
        # op, block, row, col, w0, w1, w2, flag, param
        (0x10, 0, 1, 1, 10070, 0, 0x0001, 1, 0),
        (0x03, 0, 6, 1, 10070, 10080, 0x0100, 2, 1),
        (0x07, 0, 4, 3, 2021, 0, (1 << 2), 0, 3),
        (0x19, 0, 5, 6, 2047, 0x13, 0x0005, 0, 1),
        (0x01, 1, 6, 6, 0, 0, (2 << 3) | (1 << 6) | 3, 0, 1),
        (0x09, 1, 2, 2, 10000, 0, (4 << 8), 0, 0),
        (0x04, 2, 2, 2, 0, 0, 0x0010, 3, 12),
        (0x05, 2, 6, 6, 0, 0, 0, 0, 2),
        (0x0B, 2, 1, 1, 1, 0, (1 << 12) | 5, 0, 0),
    ]
    first = [0xFF] * 12
    for i, (op, b, r, c, w0, w1, w2, flag, param) in enumerate(events):
        struct.pack_into("<H", rec, A + i * 2, w0)
        struct.pack_into("<H", rec, A + 0x120 + i * 2, w1)
        struct.pack_into("<H", rec, A + 0x240 + i * 2, w2)
        rec[A + 0x360 + i] = op
        rec[A + 0x3F0 + i] = c
        rec[A + 0x480 + i] = r
        rec[A + 0x510 + i] = b
        rec[A + 0x5A0 + i] = flag
        rec[A + 0x630 + i] = param
        if first[b] == 0xFF:
            first[b] = i
    rec[A + 0x6C0: A + 0x6CC] = bytes(first)
    data[base: base + REC] = rec
    for m in range(1, 16):
        data[HDR + m * REC + A + 0x6C0: HDR + m * REC + A + 0x6CC] = b"\xff" * 12
    # party: map 0, block 0 local (1,1)
    blob = HDR + 16 * REC
    struct.pack_into("<7H", data, blob, 0, 121, 111, 1, 1, 0, 0)
    open(out, "wb").write(data)


def write_names(folder):
    import os
    # MISC.HDR: complete binary tree in heap order; child index >= 255 is leaf (index - 255).
    tree = bytearray()
    for i in range(255):
        kids = []
        for c in (2 * i + 1, 2 * i + 2):
            kids.append(c - 255 if c >= 255 else -c)
        tree += struct.pack("<hh", *kids)
    open(os.path.join(folder, "MISC.HDR"), "wb").write(tree)

    messages = {
        2021: "LOCKED", 2047: "WHO DRINKS?", 2048: "NO EFFECT", 10000: "YOU FELL TO YOUR DEATH",
        10070: "OPEN ME FIRST", 10080: "INSIDE THE CHEST ARE HEALING POTIONS",
        5300: "NO TRAP", 5301: "VORPAL BLADES",
    }
    dbs = bytearray()
    ranges = []
    for mid in sorted(messages):
        text = messages[mid].encode("ascii")
        rec = bytes([len(text)]) + text
        bank, off = divmod(len(dbs), 1024)
        if off + len(rec) + 1 > 1024:
            dbs += bytes(1024 - off)
            bank, off = divmod(len(dbs), 1024)
        if ranges and ranges[-1][0] + ranges[-1][2] + 1 == mid and ranges[-1][3] == bank:
            ranges[-1][2] += 1
        else:
            ranges.append([mid, off, 0, bank])
        dbs += bytes([len(rec)]) + rec
    dbs += bytes((-len(dbs)) % 1024)
    hdr = struct.pack("<H", len(ranges)) + b"".join(struct.pack("<HHH", a, o, sp | (b << 8)) for a, o, sp, b in ranges)
    open(os.path.join(folder, "MSG.DBS"), "wb").write(dbs)
    open(os.path.join(folder, "MSG.HDR"), "wb").write(hdr)

    sizes = [0] * 20
    sizes[1], sizes[4], sizes[5], sizes[7] = 74, 222, 142, 40
    names = {1: ["DAGGER", "LONG SWORD", "HEAL POTION", "AMULET=LIFE"],
             4: ["RAT", "GIANT SPIDER", "BANDIT", "SKELETON"] + [f"MONSTER {i}" for i in range(4, 90)],
             5: ["QUEEN", "RATTKIN", "SMITH"]}
    scen = bytearray(0x100)
    bases = [0] * 10
    for t in range(10):
        bases[t] = len(scen)
        if t in names:
            for n in names[t]:
                r = bytearray(sizes[t]); r[:len(n)] = n.encode(); scen += r
        elif t == 7:
            for k in range(3):
                r = bytearray(40)
                struct.pack_into("<HHBB", r, 0, 50, 10, 1, 100)       # 10-49 gold
                struct.pack_into("<HHBB", r, 6, 2, 1, 2, 60)          # heal potion 60%
                struct.pack_into("<H", r, 0x24, 0b11); r[0x27] = 1    # trap: vorpal blades
                scen += r
    open(os.path.join(folder, "SCENARIO.DBS"), "wb").write(scen)
    open(os.path.join(folder, "MASTER.HDR"), "wb").write(struct.pack("<20H", *sizes))
    open(os.path.join(folder, "DISK.HDR"), "wb").write(b"\0" * 4 + struct.pack("<10I", *bases))


if __name__ == "__main__":
    main(sys.argv[1])
    if "--names" in sys.argv:
        import os
        write_names(os.path.dirname(os.path.abspath(sys.argv[1])))
