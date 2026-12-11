"""Run the game's own maze-view routine (WMAZE 0x903B) in Unicorn and log its draw calls.

Needs a 1 MiB memory snapshot of the running game taken in the maze with the
DOSBox debugger (MEMDUMPBIN 0:0 100000). WROOT code is at CS=0x01A2 with WMAZE
loaded at CS:0x4572; DGROUP is 0x117A. The driver thunks (0x3664..0x36AC) are
stubbed: 0x36AC (MAZEDATA display record draw) and 0x3670 (queued sprite draw)
calls are logged with their arguments.

The party position is written into DGROUP before the call:
  [0x4F9A] facing, [0x4F9C] block, [0x4F9E] local row, [0x4FA0] local col,
  [0x4FA2] world row, [0x4FA4] world col.
Other maps: chunk A is copied to DS:[0x4FAA] and chunk B to DS:[0x4FA8].

usage (library): EmuView(snapshot).render(map_bytes_a, map_bytes_b, facing, block, row, col, wrow, wcol)
"""
import struct
from unicorn import Uc, UC_ARCH_X86, UC_MODE_16, UC_HOOK_CODE, UC_HOOK_INTR, UcError
from unicorn.x86_const import (UC_X86_REG_CS, UC_X86_REG_DS, UC_X86_REG_ES, UC_X86_REG_SS, UC_X86_REG_SP,
                               UC_X86_REG_IP, UC_X86_REG_BP, UC_X86_REG_EFLAGS)

CS, DS = 0x01A2, 0x117A
STUBS = {0x3664: "load", 0x3670: "sprite", 0x367C: "x367c", 0x3688: "desc", 0x3694: "shadow",
         0x36A0: "present", 0x36AC: "rec"}
RET = 0x0FFF0  # sentinel return IP in CS (never executed)


class EmuView:
    def __init__(self, snapshot):
        self.snapshot = snapshot

    def w16(self, uc, addr, val):
        uc.mem_write(DS * 16 + addr, struct.pack("<H", val & 0xFFFF))

    def r16(self, uc, addr):
        return struct.unpack("<H", uc.mem_read(DS * 16 + addr, 2))[0]

    def render(self, chunk_a, chunk_b, facing, block, row, col, wrow, wcol, extra=None):
        uc = Uc(UC_ARCH_X86, UC_MODE_16)
        uc.mem_map(0, 0x110000)
        uc.mem_write(0, self.snapshot)
        pa, pb = self.r16(uc, 0x4FAA), self.r16(uc, 0x4FA8)
        if chunk_a is not None:
            uc.mem_write(DS * 16 + pa, chunk_a)
            uc.mem_write(DS * 16 + pb, chunk_b)
        for addr, v in ((0x4F9A, facing), (0x4F9C, block), (0x4F9E, row), (0x4FA0, col),
                        (0x4FA2, wrow), (0x4FA4, wcol)):
            self.w16(uc, addr, v)
        for addr, v in (extra or {}).items():
            self.w16(uc, addr, v)
        log = []

        def stub(uc_, address, size, name):
            sp = uc_.reg_read(UC_X86_REG_SP)
            ss = uc_.reg_read(UC_X86_REG_SS) * 16
            ret, *args = struct.unpack("<9H", uc_.mem_read(ss + sp, 18))
            if name == "rec":
                log.append(("rec", args[0], args[1], args[2]))
            elif name == "sprite":
                frame = uc_.mem_read(ss + args[7], 1)[0]
                log.append(("sprite", args[0], args[1], args[2], args[3], args[4], frame))
            elif name not in ("shadow", "present"):
                log.append((name,) + tuple(args[:4]))
            uc_.reg_write(UC_X86_REG_SP, sp + 2)
            uc_.reg_write(UC_X86_REG_IP, ret)

        for off, name in STUBS.items():
            lin = CS * 16 + off
            uc.hook_add(UC_HOOK_CODE, (lambda n: lambda u, a, s, _ud: stub(u, a, s, n))(name), begin=lin, end=lin)

        def intr(uc_, intno, _):
            raise RuntimeError(f"interrupt {intno:#x} at {uc_.reg_read(UC_X86_REG_CS):04X}:{uc_.reg_read(UC_X86_REG_IP):04X}")
        uc.hook_add(UC_HOOK_INTR, intr)

        uc.reg_write(UC_X86_REG_CS, CS)
        for r in (UC_X86_REG_DS, UC_X86_REG_ES, UC_X86_REG_SS):
            uc.reg_write(r, DS)
        sp = 0xF000
        uc.mem_write(DS * 16 + sp, struct.pack("<H", RET))
        uc.reg_write(UC_X86_REG_SP, sp)
        uc.reg_write(UC_X86_REG_BP, 0)
        uc.reg_write(UC_X86_REG_EFLAGS, 0x202)
        uc.emu_start(CS * 16 + 0x903B, CS * 16 + RET, count=5_000_000)
        return log
