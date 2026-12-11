"""Disassemble WROOT functions using overlay-CS addresses (image offset = addr + 0xE4).

Usage: python scratch/wroot_dis.py gamedata/WROOT.EXE 0x2841 [0x27cb ...]
"""
import sys
from capstone import CS_ARCH_X86, CS_MODE_16, Cs

WROOT_CS_DELTA = 0xE4

d = open(sys.argv[1], "rb").read()
img = d[int.from_bytes(d[8:10], "little") * 16:]
md = Cs(CS_ARCH_X86, CS_MODE_16)
for a in sys.argv[2:]:
    s = int(a, 16)
    print(f"---- {s:04X}")
    for i in md.disasm(img[s + WROOT_CS_DELTA: s + WROOT_CS_DELTA + 0x200], s):
        print(f"{i.address:04X}: {i.mnemonic} {i.op_str}")
        if i.mnemonic in ("ret", "retf"):
            break
