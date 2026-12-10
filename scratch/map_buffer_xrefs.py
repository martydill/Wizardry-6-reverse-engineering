"""List every code site that reads the live map buffers ([0x4FAA] chunk A, [0x4FA8] chunk B).

Sites whose surrounding instruction text (addresses stripped) is identical in several
overlays are collapsed into one entry.
Usage: python scratch/map_buffer_xrefs.py <asm_dir> [before] [after] > out.txt
(asm_dir produced by scratch/disasm_all_overlays.py)
"""
import re
import sys
from collections import OrderedDict
from pathlib import Path

d = Path(sys.argv[1])
before = int(sys.argv[2]) if len(sys.argv) > 2 else 8
after = int(sys.argv[3]) if len(sys.argv) > 3 else 12
groups: "OrderedDict[str, list]" = OrderedDict()
for f in sorted(d.glob("*.asm")):
    lines = f.read_text().splitlines()
    for i, l in enumerate(lines):
        if not re.search(r"0x4fa[a8]\]", l):
            continue
        ctx = lines[max(0, i - before): i + after]
        key = "\n".join(re.sub(r"^\S+: \S+\s+", "", x) for x in ctx)
        key = re.sub(r"0x1?[0-9a-f]{4}\b(?!\])", "X", key)  # normalise jump targets
        groups.setdefault(key, []).append((f.stem, l.split(":")[0], ctx))
for n, (k, sites) in enumerate(groups.items()):
    print(f"#### group {n}: " + ", ".join(f"{s}:{a}" for s, a, _ in sites))
    for x in sites[0][2]:
        print("   " + re.sub(r"^(\S+): \S+\s+", r"\1: ", x))
