"""Disassemble a Wizardry 6 overlay (.OVR) or WROOT.EXE at its runtime code addresses.

Overlays: 14-byte header (0xF2, code_dest, code_len, data_dest, data_len, bss_len,
entry); code is loaded at CS:code_dest, in the same code segment as WROOT.
WROOT.EXE: MZ image with a 0x200-byte header; CS offset = file offset - 0x200.

usage: python3 -I disasm_overlay.py FILE OUT.txt
"""
import struct, sys
from capstone import Cs, CS_ARCH_X86, CS_MODE_16


def load(path):
    d = open(path, "rb").read()
    if d[:2] == b"MZ":
        hdr = struct.unpack_from("<H", d, 8)[0] * 16
        return 0, d[hdr:]
    magic, code_dest, code_len = struct.unpack_from("<3H", d, 0)
    assert magic == 0xF2
    return code_dest, d[14:14 + code_len]


def main():
    base, code = load(sys.argv[1])
    md = Cs(CS_ARCH_X86, CS_MODE_16)
    md.skipdata = True
    with open(sys.argv[2], "w") as out:
        for ins in md.disasm(code, base):
            out.write(f"{ins.address:05X}: {ins.bytes.hex():<14} {ins.mnemonic} {ins.op_str}\n")


if __name__ == "__main__":
    main()
