"""Recursive-descent disassembler for Wizardry 6 overlays, with Turbo C switch-table decoding.

Follows branches from the given entry points, decodes `jmp word ptr cs:[bx + T]`
jump tables (bound taken from the preceding `cmp ax, N` / `jae`), and prints
each function's instructions in address order with case labels.

usage: python3 -I disasm_rd.py FILE.OVR ENTRY [ENTRY ...] > out.txt   (hex entries)
"""
import re, struct, sys
from capstone import Cs, CS_ARCH_X86, CS_MODE_16

sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from disasm_overlay import load  # noqa: E402

JT = re.compile(r"word ptr cs:\[bx ([+-]) (0x[0-9a-f]+)\]")


def main():
    base, code = load(sys.argv[1])
    end = base + len(code)
    md = Cs(CS_ARCH_X86, CS_MODE_16)
    entries = [int(a, 16) for a in sys.argv[2:]]
    funcs = list(entries)
    seen_funcs = set()
    while funcs:
        f = funcs.pop(0)
        if f in seen_funcs:
            continue
        seen_funcs.add(f)
        insns, labels, cases = {}, set(), {}
        work = [f]
        while work:
            a = work.pop()
            run = []
            while base <= a < end and a not in insns:
                ins = next(md.disasm(code[a - base:a - base + 16], a), None)
                if ins is None:
                    break
                insns[a] = ins
                run.append(ins)
                m, op = ins.mnemonic, ins.op_str
                nxt = a + ins.size
                if m == "call" and op.startswith("0x"):
                    t = int(op, 16)
                    if base <= t < end and t not in seen_funcs and t not in funcs and t not in entries:
                        funcs.append(t)
                if m == "jmp" and JT.search(op):
                    sign, disp = JT.search(op).groups()
                    tbl = (int(disp, 16) * (1 if sign == "+" else -1)) & 0xFFFF
                    n = None
                    for bi in reversed(run[-6:]):
                        mm = re.match(r"ax, (0x[0-9a-f]+|\d+)$", bi.op_str)
                        if bi.mnemonic == "cmp" and mm:
                            n = int(mm.group(1), 0)
                            break
                    n = n or 1
                    targets = [struct.unpack_from("<H", code, tbl - base + 2 * i)[0] for i in range(n)]
                    cases[a] = (tbl, targets)
                    for i, t in enumerate(targets):
                        labels.add(t)
                        work.append(t)
                    break
                if m.startswith("j") or m in ("loop", "loope", "loopne", "jcxz"):
                    if op.startswith("0x"):
                        t = int(op, 16)
                        labels.add(t)
                        work.append(t)
                    if m == "jmp":
                        break
                if m in ("ret", "retf", "iret"):
                    break
                a = nxt
        print(f"\n===== function {f:05X} =====")
        for a in sorted(insns):
            ins = insns[a]
            if a in labels:
                print(f"  L{a:05X}:")
            print(f"    {a:05X}: {ins.mnemonic} {ins.op_str}")
            if a in cases:
                tbl, targets = cases[a]
                for i, t in enumerate(targets):
                    print(f"              case {i}: -> L{t:05X}")


if __name__ == "__main__":
    main()
