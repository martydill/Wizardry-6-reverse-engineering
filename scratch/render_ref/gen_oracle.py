"""Reference draw lists for the C# maze-view port, made by running WMAZE 0x903B itself (Unicorn).

usage: python3 gen_oracle.py SNAPSHOT NEWGAME.DBS OUT.txt [step]
For every map with content, every cell of every block (every `step`-th cell) and all four facings,
writes one line:  map block row col facing anim | op;op;...
  op = R,rec,mode,alt   (MAZEDATA display record draw, alt 65535 = none)
     | S,slot,x,y,clipL,clipR,frame   (sprite draw, frame is the 1-based PIC frame)
The party's world position is the block origin plus the local row/col, as the game keeps it.
"""
import struct
import sys
from unicorn import Uc, UC_ARCH_X86, UC_MODE_16, UC_HOOK_CODE
from unicorn.x86_const import UC_X86_REG_CS, UC_X86_REG_DS, UC_X86_REG_ES, UC_X86_REG_SS, UC_X86_REG_SP, \
    UC_X86_REG_IP, UC_X86_REG_BP, UC_X86_REG_EFLAGS

CS, DS = 0x01A2, 0x117A
RET = 0xFFF0
HDR, MAPSIZE, ASIZE = 0x19E, 0xC0E, 0x542


def main():
    snap = open(sys.argv[1], "rb").read()
    world = open(sys.argv[2], "rb").read()
    out = open(sys.argv[3], "w")
    step = int(sys.argv[4]) if len(sys.argv) > 4 else 1
    uc = Uc(UC_ARCH_X86, UC_MODE_16)
    uc.mem_map(0, 0x110000)
    uc.mem_write(0, snap)
    dsimg = snap[DS * 16: DS * 16 + 0x10000]
    pa = struct.unpack_from("<H", dsimg, 0x4FAA)[0]
    log = []

    def stub(u, name):
        sp = u.reg_read(UC_X86_REG_SP)
        ss = u.reg_read(UC_X86_REG_SS) * 16
        ret, *a = struct.unpack("<9H", u.mem_read(ss + sp, 18))
        if name == "rec":
            log.append(f"R,{a[0]},{a[1]},{a[2]}")
        elif name == "sprite":
            fr = u.mem_read(ss + a[7], 1)[0]
            log.append("S,%d,%d,%d,%d,%d,%d" % (a[0], struct.unpack("<h", struct.pack("<H", a[1]))[0],
                                                struct.unpack("<h", struct.pack("<H", a[2]))[0], a[3], a[4], fr))
        u.reg_write(UC_X86_REG_SP, sp + 2)
        u.reg_write(UC_X86_REG_IP, ret)

    for off, name in {0x3664: "x", 0x3670: "sprite", 0x367C: "x", 0x3688: "x", 0x3694: "x",
                      0x36A0: "x", 0x36AC: "rec"}.items():
        lin = CS * 16 + off
        uc.hook_add(UC_HOOK_CODE, (lambda n: lambda u, a, s, _d: stub(u, n))(name), begin=lin, end=lin)

    n = 0
    for m in range(16):
        rec = world[HDR + m * MAPSIZE: HDR + (m + 1) * MAPSIZE]
        if not any(rec):
            continue
        a = rec[:ASIZE]
        for block in range(12):
            ox, oy = a[0x1E0 + block], a[0x1EC + block]
            for cell in range(0, 64, step):
                row, col = divmod(cell, 8)
                for facing in range(4):
                    anim = (cell + facing + block) & 1
                    ds = bytearray(dsimg)
                    ds[pa:pa + ASIZE] = a
                    for addr, v in ((0x4F9A, facing), (0x4F9C, block), (0x4F9E, row), (0x4FA0, col),
                                    (0x4FA2, oy + row), (0x4FA4, ox + col), (0x363C, m), (0x4FA6, block),
                                    (0x3646, anim), (0x363E, 0)):
                        struct.pack_into("<H", ds, addr, v)
                    struct.pack_into("<H", ds, 0xF000, RET)
                    uc.mem_write(DS * 16, bytes(ds))
                    uc.reg_write(UC_X86_REG_CS, CS)
                    for r in (UC_X86_REG_DS, UC_X86_REG_ES, UC_X86_REG_SS):
                        uc.reg_write(r, DS)
                    uc.reg_write(UC_X86_REG_SP, 0xF000)
                    uc.reg_write(UC_X86_REG_BP, 0)
                    uc.reg_write(UC_X86_REG_EFLAGS, 0x202)
                    log.clear()
                    uc.emu_start(CS * 16 + 0x903B, CS * 16 + RET, count=2_000_000)
                    out.write(f"{m} {block} {row} {col} {facing} {anim} | {';'.join(log)}\n")
                    n += 1
    print("cases:", n)


main()
