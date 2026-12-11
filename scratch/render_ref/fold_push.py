"""Local filter: rewrite `mov ax, X` immediately followed by `push ax` as `pushv X`. Nothing is reordered.

usage: python3 -I fold_push.py IN.txt > OUT.txt
"""
import re, sys

lines = open(sys.argv[1]).read().splitlines()
out = []
i = 0
while i < len(lines):
    a = re.match(r"(\s+[0-9A-F]{5}): mov ax, (.+)$", lines[i])
    if a and i + 1 < len(lines) and re.match(r"\s+[0-9A-F]{5}: push ax$", lines[i + 1]):
        vals = [a.group(2)]
        j = i + 2
        # following bare `push ax` lines repeat the same value
        while j < len(lines) and re.match(r"\s+[0-9A-F]{5}: push ax$", lines[j]):
            vals.append(a.group(2)); j += 1
        out.append(f"{a.group(1)}: pushv " + ", ".join(vals))
        i = j
        continue
    out.append(lines[i])
    i += 1
print("\n".join(out))
