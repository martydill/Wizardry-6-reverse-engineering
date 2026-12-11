"""Linear-sweep disassemble WROOT.EXE code and every .OVR into text files.

Overlays: 0xF2-byte header, loaded at CS:0x4572 (same code segment as WROOT).
WROOT: MZ image, code at image offset 0.
Usage: python scratch/disasm_all_overlays.py gamedata outdir
"""
import sys
from pathlib import Path
from capstone import CS_ARCH_X86, CS_MODE_16, Cs

OVR_BASE, OVR_HDR = 0x4572, 0xF2


def dump(data: bytes, base: int, out: Path) -> None:
    md = Cs(CS_ARCH_X86, CS_MODE_16)
    md.skipdata = True
    with out.open("w") as f:
        for ins in md.disasm(data, base):
            f.write(f"{ins.address:04X}: {ins.bytes.hex():<14} {ins.mnemonic:<6} {ins.op_str}\n")


def main() -> None:
    gd, od = Path(sys.argv[1]), Path(sys.argv[2])
    od.mkdir(parents=True, exist_ok=True)
    for p in sorted(gd.iterdir()):
        n = p.name.upper()
        if n.endswith(".OVR"):
            d = p.read_bytes()
            dump(d[OVR_HDR:], OVR_BASE, od / (n[:-4] + ".asm"))
        elif n == "WROOT.EXE":
            d = p.read_bytes()
            hdr = int.from_bytes(d[8:10], "little") * 16
            dump(d[hdr:hdr + OVR_BASE], 0, od / "WROOT.asm")


if __name__ == "__main__":
    main()
