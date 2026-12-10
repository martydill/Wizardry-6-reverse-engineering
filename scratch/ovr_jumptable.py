"""Dump a near jump table (CS-relative word table) from an overlay.

Usage: python scratch/ovr_jumptable.py gamedata/WMAZE.OVR <table_addr_as_in_jmp_operand> <count> [first_case]
"""
import sys

# True load: file offset 0x0E -> CS:0x4572. Table addresses are true CS values,
# so this uses the 0x0E header (the repo-wide 0xF2 convention is 0xE4 low).
OVR_BASE, OVR_HDR = 0x4572, 0x0E
d = open(sys.argv[1], "rb").read()
t, n = int(sys.argv[2], 16), int(sys.argv[3], 0)
first = int(sys.argv[4], 0) if len(sys.argv) > 4 else 0
o = t - OVR_BASE + OVR_HDR
for i in range(n):
    v = int.from_bytes(d[o + 2 * i:o + 2 * i + 2], "little")
    print(f"case {first + i:#x} -> true {v:04X}  repo-frame {v - 0xE4:04X}")
