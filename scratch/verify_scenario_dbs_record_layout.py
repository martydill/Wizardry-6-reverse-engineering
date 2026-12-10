"""Verify SCENARIO.DBS record layout from MASTER.HDR (record sizes) and DISK.HDR (base offsets).

Usage: python scratch/verify_scenario_dbs_record_layout.py [gamedata_dir]

Checks:
  * each record-type region divides evenly by its MASTER.HDR record size
  * types 2/3 (0x542 / 0x6CC) equal NEWGAME.DBS map chunks A/B byte-for-byte
"""

import struct
import sys
from pathlib import Path


def find(gd: Path, name: str) -> Path:
    for p in gd.iterdir():
        if p.name.lower() == name.lower():
            return p
    raise FileNotFoundError(name)


def main() -> None:
    gd = Path(sys.argv[1] if len(sys.argv) > 1 else "gamedata")
    scen = find(gd, "scenario.dbs").read_bytes()
    newgame = find(gd, "newgame.dbs").read_bytes()
    sizes = struct.unpack("<20H", find(gd, "master.hdr").read_bytes()[:40])
    # DISK.HDR is loaded at 0x3044; the WROOT:0x0882 base table starts at 0x3048 (= file +4).
    bases = list(struct.unpack("<10I", find(gd, "disk.hdr").read_bytes()[4:44])) + [len(scen)]

    print("type  size   base      span    count")
    for t in range(10):
        span = bases[t + 1] - bases[t]
        print(f"{t:4} {sizes[t]:5}  0x{bases[t]:05X} {span:7}  {span / sizes[t]:7.2f}")

    a, b = sizes[2], sizes[3]
    for m in range(16):
        rec = newgame[0x19E + m * 0xC0E : 0x19E + (m + 1) * 0xC0E]
        ca = scen[bases[2] + m * a : bases[2] + (m + 1) * a]
        cb = scen[bases[3] + m * b : bases[3] + (m + 1) * b]
        ok = ca == rec[:a] and cb == rec[a:]
        print(f"map {m:2}: SCENARIO chunk A+B == NEWGAME record: {ok}")


if __name__ == "__main__":
    main()
