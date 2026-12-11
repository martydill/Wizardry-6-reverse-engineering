#!/usr/bin/env python3
"""Dump every field of a Wizardry 6 map record (NEWGAME.DBS / SAVEGAME.DBS).

Layout recovered from WMAZE/WBASE code (see file_format_docs/MAP_NEWGAME_DBS.md):
  0x000 header (0x19E bytes)  = raw copy of DS:0x33F8..0x3595
  0x19E + map*0xC0E           = map record: chunk A (0x542) + chunk B (0x6CC)
  0x19E + 16*0xC0E = 0xC27E   = trailing party-state blob (0x42 bytes)

Usage:
  python scratch/dump_map_record.py [--dbs gamedata/NEWGAME.DBS] [--map N] [--events] [--checks]
"""
from __future__ import annotations

import argparse
from pathlib import Path

HDR = 0x19E
REC = 0xC0E
A_SIZE = 0x542
NMAPS = 16

OPCODE_NAMES = {
    1: "TELEPORT", 2: "SPINNER", 3: "TREASURE", 4: "FIXED_COMBAT", 5: "NPC",
    6: "ITEM_CHECK", 7: "DOOR_LOCK", 8: "SEARCH_SPOT", 9: "TRAP", 10: "SET_WALLS",
    11: "FLAG_OP", 12: "CHOICE_PUZZLE", 13: "TYPED_ANSWER", 16: "MESSAGE",
    19: "ITEM_USE", 21: "GATE", 22: "RANDOM_BRANCH", 23: "SET_FEATURE",
    24: "GLOBAL_FLAG_TEST", 25: "STAT_EFFECT",
}


def getbits(buf: bytes, off: int, idx: int, width: int) -> int:
    """LSB-first packed bitstream, element idx of `width` bits (WROOT getbits)."""
    p = idx * width
    chunk = buf[off + p // 8: off + p // 8 + 3].ljust(3, b"\0")
    return (int.from_bytes(chunk, "little") >> (p % 8)) & ((1 << width) - 1)


def u16(b: bytes, o: int) -> int:
    return b[o] | (b[o + 1] << 8)


class MapRecord:
    def __init__(self, data: bytes, map_id: int):
        base = HDR + map_id * REC
        self.map_id = map_id
        self.A = data[base: base + A_SIZE]
        self.B = data[base + A_SIZE: base + REC]

    # ---- chunk A ----
    def encounter_tables(self):
        # 8 tables x 4 rows x 3 tiers of monster IDs
        return [[list(self.A[t * 12 + r * 3: t * 12 + r * 3 + 3]) for r in range(4)] for t in range(8)]

    def wall(self, plane: str, block: int, row: int, col: int) -> int:
        off = 0x60 if plane == "A" else 0x120
        return getbits(self.A, off, block * 64 + row * 8 + col, 2)

    def origins(self):
        return list(zip(self.A[0x1E0:0x1EC], self.A[0x1EC:0x1F8]))  # (col, row)

    def feature(self, block, row, col):
        return getbits(self.A, 0x1F8, block * 64 + row * 8 + col, 4)

    def feature_facing(self, block, row, col):
        return getbits(self.A, 0x378, block * 64 + row * 8 + col, 2)

    def special_a(self, block, row, col):
        return getbits(self.A, 0x43A, block * 64 + row * 8 + col, 1)

    def special_b(self, block, row, col):
        return getbits(self.A, 0x49A, block * 64 + row * 8 + col, 1)

    def lair_seeds(self, block):
        out = []
        for i in range(5):
            c = getbits(self.A, 0x4FA, block * 5 + i, 3)
            r = getbits(self.A, 0x512, block * 5 + i, 3)
            out.append((c, r))
        return out

    def block_encounter(self, block):
        b = self.A[0x52A + block]
        return (b & 0xF, b >> 4, self.A[0x536 + block])

    def block_empty(self, block):
        return not any(self.wall("A", block, r, c) or self.wall("B", block, r, c) or self.feature(block, r, c)
                       for r in range(8) for c in range(8))

    # ---- chunk B (event table, structure of arrays) ----
    def events(self):
        B = self.B
        for i in range(144):
            op = B[0x360 + i]
            if op == 0:
                continue
            yield dict(idx=i, w0=u16(B, i * 2), w1=u16(B, 0x120 + i * 2), w2=u16(B, 0x240 + i * 2),
                       op=op, col=B[0x3F0 + i], row=B[0x480 + i], block=B[0x510 + i],
                       flag=B[0x5A0 + i], param=B[0x630 + i])

    def block_first_event(self, block):
        return self.B[0x6C0 + block]


def _describe(e) -> str:
    """Named description from the renderer's decoder (item/monster/NPC/treasure/message names)."""
    try:
        import sys
        sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "loaders"))
        from render_map_walls_reconstructed import Event
    except ImportError:
        return ""
    ev = Event(idx=e["idx"], op=e["op"], block=e["block"], row=e["row"], col=e["col"],
               flag=e["flag"], param=e["param"], w0=e["w0"], w1=e["w1"], w2=e["w2"])
    return ev.describe()


def fmt_event(e) -> str:
    name = OPCODE_NAMES.get(e["op"], f"OP{e['op']:02X}")
    s = (f"  #{e['idx']:3d} blk{e['block']:2d} ({e['col']},{e['row']}) flag{e['flag']:3d} {name:16s}"
         f" w0={e['w0']:5d} w1=0x{e['w1']:04X} w2=0x{e['w2']:04X} p={e['param']}")
    w2, p = e["w2"], e["param"]
    if e["op"] == 1:
        s += f"  -> map {p} blk{(w2 >> 6) & 15} ({w2 & 7},{(w2 >> 3) & 7})"
    elif e["op"] in (10, 15 + 6, 23):
        s += f"  target blk{(w2 >> 6) & 15} ({w2 & 7},{(w2 >> 3) & 7})"
        if e["op"] == 10:
            s += " walls[d0..d3]=" + ",".join(str((p >> (2 * d)) & 3) for d in range(4))
    elif e["op"] == 7:
        s += " lock[d0..d3]=" + ",".join(str((w2 >> (2 * d)) & 3) for d in range(4))
        s += " hide[d0..d3]=" + ",".join(str((w2 >> (8 + 2 * d)) & 3) for d in range(4))
    return s


def checks(data: bytes):
    print("== sanity checks ==")
    for m in range(NMAPS):
        r = MapRecord(data, m)
        if not any(r.A) and not any(r.B):
            print(f"map {m}: all-zero record (unused slot)")
            continue
        org = r.origins()
        # 1) unused blocks: origin (0,0) must be empty, with no events
        for b, (c, w) in enumerate(org):
            if (c, w) == (0, 0) and not r.block_empty(b):
                print(f"map {m} block {b}: origin (0,0) but has data")
        # 2) overlapping live blocks
        live = [b for b in range(12) if not r.block_empty(b)]
        for i, b1 in enumerate(live):
            for b2 in live[i + 1:]:
                (c1, r1), (c2, r2) = org[b1], org[b2]
                if abs(c1 - c2) < 8 and abs(r1 - r2) < 8:
                    print(f"map {m}: blocks {b1}@{org[b1]} and {b2}@{org[b2]} overlap")
        # 3) opcode-7 hidden directions should sit on solid (2) walls
        for e in r.events():
            if e["op"] != 7:
                continue
            for d in range(4):
                if ((e["w2"] >> (8 + 2 * d)) & 3) == 0:
                    continue
                b, row, col = e["block"], e["row"], e["col"]
                if d == 0:
                    v = r.wall("A", b, row, col)
                elif d == 1:
                    v = r.wall("B", b, row, col)
                elif d == 2:
                    v = r.wall("A", b, row - 1, col) if row > 0 else None
                else:
                    v = r.wall("B", b, row, col - 1) if col > 0 else None
                tag = "ok" if v == 2 else "CHECK"
                if tag != "ok":
                    print(f"map {m} ev#{e['idx']} hidden dir {d}: wall={v} {tag}")
        # 4) the per-block first-event index matches the first entry of that block
        firsts = {}
        for e in r.events():
            firsts.setdefault(e["block"], e["idx"])
        for b in range(12):
            exp = firsts.get(b, 0xFF)
            if r.block_first_event(b) != exp:
                print(f"map {m} block {b}: first-event {r.block_first_event(b)} != {exp}")
    print("checks done")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dbs", default="gamedata/NEWGAME.DBS")
    ap.add_argument("--map", type=int)
    ap.add_argument("--events", action="store_true")
    ap.add_argument("--checks", action="store_true")
    a = ap.parse_args()
    data = Path(a.dbs).read_bytes()
    if a.checks:
        checks(data)
        return
    maps = [a.map] if a.map is not None else range(NMAPS)
    for m in maps:
        r = MapRecord(data, m)
        print(f"===== map {m} =====")
        for b in range(12):
            if r.block_empty(b):
                continue
            t0, t1, pct = r.block_encounter(b)
            seeds = [s for s in r.lair_seeds(b) if s != (0, 0)]
            print(f" block {b:2d} origin(col,row)={r.origins()[b]} enc tables {t0}/{t1} ({pct}% first)"
                  f" lair seeds {seeds} first-event {r.block_first_event(b)}")
        if a.events:
            for e in r.events():
                print(fmt_event(e))
                desc = _describe(e)
                if desc:
                    print("        " + desc)
    blob = data[HDR + NMAPS * REC:]
    w = [u16(blob, i * 2) for i in range(min(33, len(blob) // 2))]
    if len(w) >= 7:
        print(f"party: map {w[0]} world(col,row)=({w[1]},{w[2]}) local=({w[3]},{w[4]}) block {w[5]} facing {w[6]}")


if __name__ == "__main__":
    main()
