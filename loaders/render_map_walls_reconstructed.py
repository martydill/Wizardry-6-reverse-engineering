"""Interactive renderer for Wizardry 6 map records (NEWGAME.DBS / SAVEGAME.DBS).

Decodes every map field described in file_format_docs/MAP_NEWGAME_DBS.md:

Chunk A (record +0x000, runtime [0x4FAA], 0x542 bytes)
  +0x000  8 random-encounter tables (4 rows x 3 tiers of monster IDs)
  +0x060  wall plane A, 2-bit x 768: edge between row and row+1 (facing 0)
  +0x120  wall plane B, 2-bit x 768: edge between col and col+1 (facing 1)
  +0x1E0  block column origins, +0x1EC block row origins (12 bytes each)
  +0x1F8  feature id, 4-bit x 768
  +0x378  feature facing, 2-bit x 768
  +0x43A  special floor bit A (pit/chute/push-back, per map)
  +0x49A  special bit B (ceiling marker; blocks movement on map 2)
  +0x4FA / +0x512  lair seeds, 3-bit col/row x 5 per block
  +0x52A  per-block encounter table pair (2 nibbles), +0x536 % for the first
Chunk B (record +0x542, runtime [0x4FA8], 0x6CC bytes)
  144-entry event table (structure of arrays) + per-block first-entry index
Trailing blob: party position (drawn as an arrow on its map).

All packed arrays are LSB-first bitstreams indexed by block*64 + row*8 + col
(WROOT getbits). Facing: 0 = +row, 1 = +col, 2 = -row, 3 = -col.

Keys: Left/Right = previous/next map, W = wall-value markers,
F = features, S = special bits, L = lairs, E = events, Y = flip the row axis,
Esc = quit. Hover a cell (atlas or stitched view) for full details.

Headless: --screenshot out.png renders one frame and exits.
"""
from __future__ import annotations

import argparse
import os
from dataclasses import dataclass, field
from pathlib import Path

DBS_PATH = Path("gamedata/NEWGAME.DBS")

MAP_HEADER_SIZE = 0x019E
MAP_RECORD_SIZE = 0x0C0E
CHUNK_A_SIZE = 0x0542
NUM_MAPS = 16
NUM_BLOCKS = 12
NUM_EVENTS = 144

# Maps whose out-of-bounds edges read as open (WMAZE 0x7A37); others read 2.
OOB_OPEN_MAPS = (0x0A, 0x0C)

WALL_NAMES = {0: "open", 1: "doorway", 2: "wall", 3: "door"}
DIR_NAMES = {0: "+row", 1: "+col", 2: "-row", 3: "-col"}

# Feature id -> (kind, label). Kind comes from the view code. Labels are
# backed by the events placed with each feature (see MAP_DECODING_2026-12.md):
# 1/2 face the stair cell (the cell holding a teleport) across an open edge,
# 4 carries the drink/stat event, 5 search + set-feature, 7 gate events,
# A/B treasure + set-feature, E traps/teleports.
FEATURES = {
    0x1: ("wall", "stairs up"),
    0x2: ("wall", "stairs down"),
    0x3: ("wall", "sconce"),
    0x4: ("wall", "fountain"),
    0x5: ("wall", "button"),
    0x6: ("floor", "pressure plate"),
    0x7: ("wall", "portcullis"),
    0x8: ("wall", "shackles"),
    0x9: ("wall", "niche"),
    0xA: ("wall", "niche with box (blue)"),
    0xB: ("wall", "niche with box (red)"),
    0xC: ("wall", "niche (bones)"),
    0xD: ("floor", "water"),
    0xE: ("floor", "floor pit"),
    0xF: ("ceiling", "ceiling hole"),
}

FEATURE_COLORS = {
    0x1: (120, 210, 255),
    0x2: (90, 160, 255),
    0x3: (255, 120, 0),
    0x4: (0, 220, 220),
    0x5: (255, 60, 160),
    0x6: (230, 230, 0),
    0x7: (0, 200, 80),
    0x8: (180, 180, 255),
    0x9: (140, 90, 255),
    0xA: (40, 120, 255),
    0xB: (255, 40, 40),
    0xC: (220, 220, 220),
    0xD: (0, 140, 255),
    0xE: (220, 0, 0),
    0xF: (200, 200, 255),
}

# What special bit A does on each map when entered (WMAZE 0x56D1 jump table).
SPECIAL_A_EFFECT = {
    0: "pit: death fall", 2: "pit: death fall", 3: "pit: death fall", 4: "pit: death fall",
    6: "pit: death fall", 11: "pit: death fall",
    1: "chute in block 10 (drops to block 4/5), death fall elsewhere",
    8: "water: pushed back ('not on water') unless on the raft",
    10: "water: pushed back ('not on water') unless on the raft",
    12: "water: pushed back unless on the raft (none in blocks 9-11)",
}
# Special bit B blocks movement only on map 2: message 2022 "you are in rock".
SPECIAL_B_EFFECT = {2: "solid rock: blocks movement ('you are in rock')"}

TELEPORT_VARIANTS = {0: "", 1: "", 2: " [chute: 'A CHUTE' + fall]", 3: " [disabled]",
                     4: " [stair sound]", 5: " [stair sound]", 6: " [stair sound]"}
TRAP_TYPES = {0: "damage only", 1: "unconscious", 2: "stone", 3: "death", 4: "fall to death",
              5: "lost"}
CONDITIONS = ["silenced", "frightened", "asleep", "paralyzed", "blinded", "poisoned",
              "diseased", "veggified", "nauseous", "cursed"]
STAT_EFFECT_BITS = {0: "+stamina", 1: "+SP (all realms)", 2: "+HP", 3: "cure poison",
                    4: "cure paralysis", 5: "cure status 2", 6: "cure minor conditions",
                    8: "-stamina", 9: "-SP", 10: "-HP (can kill)", 11: "poison",
                    12: "paralyze", 13: "status 2", 14: "sleep"}


def _names():
    try:
        from scenario_names import get_names
    except ImportError:
        try:
            from loaders.scenario_names import get_names
        except ImportError:
            return None
    return get_names(str(DBS_PATH.parent))


def _msg(mid: int) -> str:
    n = _names()
    return f'"{n.message(mid, 40)}"' if n and mid else f"msg {mid}"

# opcode -> (name, glyph, color)
OPCODES = {
    0x01: ("TELEPORT", "T", (80, 230, 120)),
    0x02: ("SPINNER", "S", (80, 230, 120)),
    0x03: ("TREASURE", "$", (255, 210, 60)),
    0x04: ("FIXED_COMBAT", "C", (255, 70, 70)),
    0x05: ("NPC", "N", (80, 230, 230)),
    0x06: ("ITEM_CHECK", "i", (170, 170, 170)),
    0x07: ("DOOR_LOCK", "D", (255, 150, 40)),
    0x08: ("SEARCH_SPOT", "?", (230, 230, 120)),
    0x09: ("TRAP", "X", (230, 80, 230)),
    0x0A: ("SET_WALLS", "W", (100, 150, 255)),
    0x0B: ("FLAG_OP", "f", (170, 170, 170)),
    0x0C: ("CHOICE_PUZZLE", "P", (240, 240, 240)),
    0x0D: ("TYPED_ANSWER", "A", (240, 240, 240)),
    0x10: ("MESSAGE", "M", (240, 240, 240)),
    0x13: ("ITEM_USE", "U", (170, 170, 170)),
    0x15: ("GATE", "G", (100, 150, 255)),
    0x16: ("RANDOM_BRANCH", "R", (170, 170, 170)),
    0x17: ("SET_FEATURE", "F", (100, 150, 255)),
    0x18: ("GLOBAL_FLAG_TEST", "g", (170, 170, 170)),
    0x19: ("STAT_EFFECT", "H", (255, 140, 200)),
}
# Logic-only opcodes are listed in the hover panel but not given a glyph.
LOGIC_OPCODES = {0x06, 0x0B, 0x13, 0x16, 0x18}


# --------------------------------------------------------------------------
# Decoding
# --------------------------------------------------------------------------

def getbits(buf: bytes, off: int, idx: int, width: int) -> int:
    """WROOT getbits: LSB-first bitstream, element idx of `width` bits."""
    p = idx * width
    chunk = buf[off + p // 8: off + p // 8 + 3].ljust(3, b"\0")
    return (int.from_bytes(chunk, "little") >> (p % 8)) & ((1 << width) - 1)


def u16(b: bytes, o: int) -> int:
    return b[o] | (b[o + 1] << 8)


def cell_index(block: int, row: int, col: int) -> int:
    return block * 64 + row * 8 + col


def unpack_target(w2: int):
    """Target-cell packing used by opcodes 1/0xA/0x15/0x17: (block, row, col)."""
    return (w2 >> 6) & 0xF, (w2 >> 3) & 7, w2 & 7


@dataclass
class Event:
    idx: int
    op: int
    block: int
    row: int
    col: int
    flag: int
    param: int
    w0: int
    w1: int
    w2: int

    @property
    def name(self) -> str:
        return OPCODES.get(self.op, (f"OP{self.op:02X}",))[0]

    def describe(self) -> str:
        w0, w1, w2, p = self.w0, self.w1, self.w2, self.param
        op = self.op
        n = _names()
        item = (lambda i: n.item(i)) if n else (lambda i: f"item {i}")
        if op == 0x01:
            b, r, c = unpack_target(w2)
            dest = "special (map -1)" if p == 99 else f"map {p}"
            return f"teleport -> {dest} blk{b} ({c},{r}){TELEPORT_VARIANTS.get(w0, f' [w0={w0}]')}"
        if op == 0x02:
            dirs = "".join(str(d) for d in range(4) if (w2 >> (8 + d)) & 1)
            return f"spinner x{w2 & 0xFF} dist {p} dirs[{dirs}]{' cw' if w2 & 0x2000 else ''}"
        if op == 0x03:
            face = f" face {DIR_NAMES[(w2 >> 12) & 3]}" if w2 & 0x4000 else ""
            loot = n.treasure_text(p) if n else f"treasure #{p}"
            how = "container, loot via OPEN" if w2 & 0x100 else "loot on entry"
            return f"treasure #{p} ({how}): {loot}; msg {_msg(w0)}{face}"
        if op == 0x04:
            if w2 & 8:
                return f"fixed combat: encounter table {p}"
            return f"fixed combat: {n.monster(p) if n else f'monster {p}'} (#{p})"
        if op == 0x05:
            face = f" face {DIR_NAMES[w2 & 3]}" if w2 & 4 else ""
            return f"NPC {n.npc(p) if n else p} (#{p}){face}"
        if op == 0x06:
            return f"has {item(w0)}? found->flag {w1} else flag {p}"
        if op == 0x07:
            parts = []
            for d in range(4):
                lock = (w2 >> (2 * d)) & 3
                hide = (w2 >> (8 + 2 * d)) & 3
                if lock or hide:
                    s = DIR_NAMES[d] + ":"
                    s += {1: "locked", 2: "locked", 3: "walk-thru"}.get(lock, "")
                    s += " secret" if hide == 2 else (f" hide{hide}" if hide else "")
                    parts.append(s)
            key = f" key {item(w1)}" if w1 else ""
            return f"lock {' '.join(parts)} diff {p & 0x1F}{key}"
        if op == 0x08:
            what = _msg(w0) if w0 > 0 else "notice check"
            return f"search spot: {what}"
        if op == 0x09:
            t = (w2 >> 8) & 0xF
            kind = TRAP_TYPES.get(t) or (CONDITIONS[t - 6] if 6 <= t < 16 and t - 6 < len(CONDITIONS)
                                         else f"type {t}")
            extra = (" levitation protects" if w2 & 0x1000 else "") + (" no damage" if w2 & 0x8000 else "")
            return f"trap {kind} lvl {(w2 >> 4) & 0xF} dmg {w2 & 0xF}{extra}"
        if op == 0x0A:
            b, r, c = unpack_target(w2)
            vals = ",".join(WALL_NAMES[(p >> (2 * d)) & 3] for d in range(4))
            return f"set walls blk{b} ({c},{r}) = [{vals}]"
        if op == 0x0B:
            act = {0: "clear", 1: "set", 2: "toggle"}.get((w2 >> 12) & 3, "?")
            return (f"if f{w0}==f{w1}=={(w2 >> 15) & 1}: {act} map {(w2 >> 8) & 0xF}"
                    f" flag {w2 & 0xFF}{' (persist)' if w2 & 0x4000 else ''}")
        if op == 0x0C:
            return f"choice puzzle msgs {w0}+ choices {w2 & 0xF} rounds {(w2 >> 4) & 0xF}"
        if op == 0x0D:
            return f"typed answer msgs {w0}+{w2 & 0xFF} ok/fail flags {w1}/{p}"
        if op == 0x10:
            face = f" face {DIR_NAMES[(w2 >> 4) & 3]}" if w2 & 0x40 else ""
            return f"message {_msg(w0)}{face}"
        if op == 0x13:
            return f"use {item(w0)}: clear f{w2 & 0xFF} set f{w2 >> 8}"
        if op == 0x15:
            b, r, c = unpack_target(w2)
            act = "close" if w2 & 0x800 else "open"
            return f"gate {act} blk{b} ({c},{r}) edge {DIR_NAMES.get(w1 >> 8, w1 >> 8)}"
        if op == 0x16:
            return f"random {p}/{w2 & 0xFF}: flag {w0} else flag {w1}"
        if op == 0x17:
            b, r, c = unpack_target(w2)
            label = FEATURES.get(w0, ("", "none"))[1]
            return f"set feature blk{b} ({c},{r}) = {w0:X} {label} facing {DIR_NAMES.get(p, p)}"
        if op == 0x18:
            return f"global flag {w0}? -> flag {w1} else flag {p}"
        if op == 0x19:
            fx = ", ".join(v for k, v in STAT_EFFECT_BITS.items() if w2 >> k & 1) or "nothing"
            return f"drink: {fx}; dice {w1 >> 4}d{w1 & 0xF} face {DIR_NAMES.get(p, p)}"
        return f"w0={w0} w1=0x{w1:04X} w2=0x{w2:04X} p={p}"


@dataclass
class MapData:
    map_id: int
    base: int
    walls_a: list            # [768] plane A (+row edge)
    walls_b: list            # [768] plane B (+col edge)
    origins: list            # [(col_origin, row_origin)] x 12
    features: list           # [768]
    feature_facing: list     # [768]
    special_a: list          # [768]
    special_b: list          # [768]
    lair_seeds: list         # [12][5] (col, row)
    lair: list               # [768] flood-filled lair bitmap
    enc_tables: list         # [8][4][3] monster ids
    block_enc: list          # [12] (table_first, table_second, pct_first)
    events: list             # [Event]
    block_first_event: list  # [12]
    used_blocks: list = field(default_factory=list)

    # -- block resolution (WMAZE 0x79FA): hint block, then the rest in cycle --
    def resolve(self, wcol: int, wrow: int, hint: int = 0):
        for k in range(NUM_BLOCKS):
            b = (hint + k) % NUM_BLOCKS
            oc, orow = self.origins[b]
            if oc <= wcol <= oc + 7 and orow <= wrow <= orow + 7:
                return b, wrow - orow, wcol - oc
        return None

    def wall(self, block: int, row: int, col: int, d: int) -> int:
        """Edge value on side d of a cell, exactly as WMAZE 0x7A37 reads it."""
        if d == 0:
            return self.walls_a[cell_index(block, row, col)]
        if d == 1:
            return self.walls_b[cell_index(block, row, col)]
        oc, orow = self.origins[block]
        wc, wr = oc + col, orow + row
        res = self.resolve(wc, wr - 1, block) if d == 2 else self.resolve(wc - 1, wr, block)
        if res is None:
            return 0 if self.map_id in OOB_OPEN_MAPS else 2
        rb, rr, rc = res
        return self.walls_a[cell_index(rb, rr, rc)] if d == 2 else self.walls_b[cell_index(rb, rr, rc)]

    def events_at(self, block: int, row: int, col: int):
        return [e for e in self.events if e.block == block and e.row == row and e.col == col]


def block_has_data(A: bytes, B: bytes, block: int) -> bool:
    for i in range(64):
        idx = block * 64 + i
        if getbits(A, 0x60, idx, 2) or getbits(A, 0x120, idx, 2) or getbits(A, 0x1F8, idx, 4):
            return True
    return any(B[0x360 + e] and B[0x510 + e] == block for e in range(NUM_EVENTS))


def flood_lair(walls_a, walls_b, lair, block, col, row):
    """WMAZE 0x4651: mark cells reachable through value-0 edges, within one block."""
    stack = [(col, row)]
    while stack:
        c, r = stack.pop()
        i = cell_index(block, r, c)
        if lair[i]:
            continue
        lair[i] = 1
        if r < 7 and walls_a[i] == 0:
            stack.append((c, r + 1))
        if c < 7 and walls_b[i] == 0:
            stack.append((c + 1, r))
        if r > 0 and walls_a[cell_index(block, r - 1, c)] == 0:
            stack.append((c, r - 1))
        if c > 0 and walls_b[cell_index(block, r, c - 1)] == 0:
            stack.append((c - 1, r))


def decode_map(data: bytes, map_id: int) -> MapData:
    base = MAP_HEADER_SIZE + map_id * MAP_RECORD_SIZE
    if base + MAP_RECORD_SIZE > len(data):
        raise ValueError(f"map {map_id} base 0x{base:X} outside file")
    A = data[base: base + CHUNK_A_SIZE]
    B = data[base + CHUNK_A_SIZE: base + MAP_RECORD_SIZE]
    n = NUM_BLOCKS * 64

    walls_a = [getbits(A, 0x060, i, 2) for i in range(n)]
    walls_b = [getbits(A, 0x120, i, 2) for i in range(n)]
    origins = list(zip(A[0x1E0:0x1EC], A[0x1EC:0x1F8]))
    features = [getbits(A, 0x1F8, i, 4) for i in range(n)]
    facing = [getbits(A, 0x378, i, 2) for i in range(n)]
    spec_a = [getbits(A, 0x43A, i, 1) for i in range(n)]
    spec_b = [getbits(A, 0x49A, i, 1) for i in range(n)]
    seeds = [[(getbits(A, 0x4FA, b * 5 + k, 3), getbits(A, 0x512, b * 5 + k, 3)) for k in range(5)]
             for b in range(NUM_BLOCKS)]
    enc_tables = [[list(A[t * 12 + r * 3: t * 12 + r * 3 + 3]) for r in range(4)] for t in range(8)]
    block_enc = [(A[0x52A + b] & 0xF, A[0x52A + b] >> 4, A[0x536 + b]) for b in range(NUM_BLOCKS)]

    lair = [0] * n
    for b in range(NUM_BLOCKS):
        for c, r in seeds[b]:
            if (c, r) != (0, 0):
                flood_lair(walls_a, walls_b, lair, b, c, r)

    events = []
    for i in range(NUM_EVENTS):
        op = B[0x360 + i]
        if op:
            events.append(Event(idx=i, op=op, col=B[0x3F0 + i], row=B[0x480 + i], block=B[0x510 + i],
                                flag=B[0x5A0 + i], param=B[0x630 + i], w0=u16(B, i * 2),
                                w1=u16(B, 0x120 + i * 2), w2=u16(B, 0x240 + i * 2)))

    md = MapData(map_id, base, walls_a, walls_b, origins, features, facing, spec_a, spec_b,
                 seeds, lair, enc_tables, block_enc, events, list(B[0x6C0:0x6CC]))
    # The game has no "disabled block" rule; unused slots are just empty with
    # origin (0,0). Skip those when drawing so they don't pile up at (0,0).
    md.used_blocks = [b for b in range(NUM_BLOCKS)
                      if origins[b] != (0, 0) or block_has_data(A, B, b)]
    return md


def decode_party(data: bytes):
    """Trailing blob: (map, world col, world row, local col, local row, block, facing)."""
    off = MAP_HEADER_SIZE + NUM_MAPS * MAP_RECORD_SIZE
    if off + 14 > len(data):
        return None
    return tuple(u16(data, off + 2 * i) for i in range(7))


def map_flags(data: bytes, map_id: int):
    """Persistent per-map event flags from the header (80 bits per map)."""
    raw = data[map_id * 10: map_id * 10 + 10]
    return [i for i in range(80) if (raw[i // 8] >> (i % 8)) & 1]


# --------------------------------------------------------------------------
# Drawing
# --------------------------------------------------------------------------

class View:
    """Maps continuous world coordinates (col, row) to screen pixels."""

    def __init__(self, ox, oy, cell, min_c, min_r, max_c, max_r, flip_rows):
        self.ox, self.oy, self.cell = ox, oy, cell
        self.min_c, self.min_r, self.max_c, self.max_r = min_c, min_r, max_c, max_r
        self.flip = flip_rows

    def pt(self, c, r):
        x = self.ox + (c - self.min_c) * self.cell
        y = self.oy + ((self.max_r - r) if self.flip else (r - self.min_r)) * self.cell
        return int(x), int(y)

    def rect(self, c, r, inset=0):
        x0, y0 = self.pt(c, r)
        x1, y1 = self.pt(c + 1, r + 1)
        x, y = min(x0, x1), min(y0, y1)
        return (x + inset, y + inset, max(1, abs(x1 - x0) - 2 * inset), max(1, abs(y1 - y0) - 2 * inset))

    def cell_at(self, mx, my):
        c = self.min_c + (mx - self.ox) // self.cell
        k = (my - self.oy) // self.cell
        r = (self.max_r - 1 - k) if self.flip else (self.min_r + k)
        if self.min_c <= c < self.max_c and self.min_r <= r < self.max_r:
            return c, r
        return None

    def size(self):
        return (self.max_c - self.min_c) * self.cell, (self.max_r - self.min_r) * self.cell


def edge_line(view, c, r, d):
    """Screen endpoints of side d of cell (c, r) in the view's coordinates."""
    if d == 0:
        return view.pt(c, r + 1), view.pt(c + 1, r + 1)
    if d == 1:
        return view.pt(c + 1, r), view.pt(c + 1, r + 1)
    if d == 2:
        return view.pt(c, r), view.pt(c + 1, r)
    return view.pt(c, r), view.pt(c, r + 1)


def mid(p, q):
    return (p[0] + q[0]) // 2, (p[1] + q[1]) // 2


def draw_block(screen, font, view, md: MapData, block, coff, roff, opts):
    """Draw one block's cells. (coff, roff) shift local coords into view coords."""
    import pygame

    for row in range(8):
        for col in range(8):
            i = cell_index(block, row, col)
            c, r = col + coff, row + roff
            rect = view.rect(c, r)
            if opts["lairs"] and md.lair[i]:
                pygame.draw.rect(screen, (70, 25, 25), rect)
            f = md.features[i]
            if opts["features"] and f:
                pygame.draw.rect(screen, FEATURE_COLORS[f], view.rect(c, r, inset=max(1, view.cell // 5)))
                if FEATURES[f][0] == "wall":
                    p, q = edge_line(view, c, r, md.feature_facing[i])
                    pygame.draw.line(screen, FEATURE_COLORS[f], view_center(rect), mid(p, q), 2)
            if opts["specials"]:
                x, y, w, h = rect
                if md.special_a[i]:
                    pygame.draw.line(screen, (255, 60, 60), (x + 1, y + 1), (x + w - 2, y + h - 2), 1)
                    pygame.draw.line(screen, (255, 60, 60), (x + w - 2, y + 1), (x + 1, y + h - 2), 1)
                if md.special_b[i]:
                    pygame.draw.rect(screen, (90, 170, 255), rect, 1)

    # Walls: draw sides 0/1 of every cell, plus sides 2/3 on the block border
    # (those are read from the neighbouring block or the OOB rule, as in game).
    for row in range(8):
        for col in range(8):
            c, r = col + coff, row + roff
            sides = [0, 1] + ([2] if row == 0 else []) + ([3] if col == 0 else [])
            for d in sides:
                v = md.wall(block, row, col, d)
                if not v:
                    continue
                p, q = edge_line(view, c, r, d)
                pygame.draw.line(screen, (230, 235, 245), p, q, 2)
                if opts["markers"] and v in (1, 3):
                    m = mid(p, q)
                    if v == 3:
                        pygame.draw.circle(screen, (190, 130, 60), m, 3)
                    else:
                        pygame.draw.rect(screen, (80, 200, 240), (m[0] - 2, m[1] - 2, 5, 5))

    for e in md.events:
        if e.block != block:
            continue
        c, r = e.col + coff, e.row + roff
        if opts["markers"] and e.op == 0x07:
            for d in range(4):
                lock = (e.w2 >> (2 * d)) & 3
                hide = (e.w2 >> (8 + 2 * d)) & 3
                if hide:
                    color = (255, 0, 255)
                elif lock in (1, 2):
                    color = (255, 40, 40)
                elif lock == 3:
                    color = (255, 170, 0)
                else:
                    continue
                p, q = edge_line(view, c, r, d)
                pygame.draw.line(screen, color, p, q, 3)

    if opts["events"]:
        for row in range(8):
            for col in range(8):
                evs = [e for e in md.events_at(block, row, col) if e.op not in LOGIC_OPCODES]
                if not evs:
                    continue
                rect = view.rect(col + coff, row + roff)
                name, glyph, color = OPCODES.get(evs[0].op, ("?", "?", (255, 255, 255)))
                if view.cell >= 12 and font is not None:
                    t = font.render(glyph, True, color)
                    screen.blit(t, t.get_rect(center=view_center(rect)))
                else:
                    pygame.draw.circle(screen, color, view_center(rect), max(1, view.cell // 4))


def view_center(rect):
    x, y, w, h = rect
    return x + w // 2, y + h // 2


def draw_party(screen, view, col, row, facing):
    import pygame

    rect = view.rect(col, row)
    cx, cy = view_center(rect)
    p, q = edge_line(view, col, row, facing)
    tip = mid(p, q)
    pygame.draw.line(screen, (255, 255, 0), (cx, cy), tip, 3)
    pygame.draw.circle(screen, (255, 255, 0), (cx, cy), max(2, view.cell // 4))


def cell_info_lines(md: MapData, block, row, col):
    i = cell_index(block, row, col)
    oc, orow = md.origins[block]
    lines = [f"block {block}  local (col {col}, row {row})  world (col {oc + col}, row {orow + row})"]
    lines.append("walls: " + "  ".join(f"{DIR_NAMES[d]}={WALL_NAMES[md.wall(block, row, col, d)]}"
                                       for d in range(4)))
    f = md.features[i]
    if f:
        kind, label = FEATURES[f]
        face = f" facing {DIR_NAMES[md.feature_facing[i]]}" if kind == "wall" else ""
        lines.append(f"feature {f:X} {label} ({kind}){face}")
    if md.special_a[i]:
        lines.append(f"special A: {SPECIAL_A_EFFECT.get(md.map_id, 'no movement effect')}")
    if md.special_b[i]:
        lines.append("special B: " + SPECIAL_B_EFFECT.get(md.map_id, "ceiling marker (view only)"))
    if md.lair[i]:
        lines.append("lair area (fixed encounter on entry)")
    t0, t1, pct = md.block_enc[block]
    lines.append(f"block encounters: table {t0} ({pct}%) / table {t1}")
    for e in md.events_at(block, row, col):
        lines.append(f"#{e.idx} {e.name} flag {e.flag}: {e.describe()}")
    return lines


def map_summary_lines(md: MapData, data: bytes):
    lines = [f"Map {md.map_id}  record 0x{md.base:X}  blocks used: {len(md.used_blocks)}"
             f"  events: {len(md.events)}  saved flags set: {len(map_flags(data, md.map_id))}"]
    if md.map_id in SPECIAL_A_EFFECT:
        lines.append(f"special A on this map: {SPECIAL_A_EFFECT[md.map_id]}")
    used_tables = sorted({t for b in md.used_blocks for t in md.block_enc[b][:2]})
    n = _names()
    mon = (lambda i: n.monster(i)) if n else str
    lines.append("random encounters: 0.5% per step; row = rand%4, tier 0 <74%, 1 <92%, else 2")
    for t in used_tables:
        rows = " | ".join("/".join(dict.fromkeys(mon(m) for m in row)) for row in md.enc_tables[t])
        lines.append(f"enc table {t}: {rows}")
    return lines


def block_groups(md: MapData):
    """Group used blocks whose 8x8 squares touch or overlap (union-find)."""
    used = md.used_blocks
    parent = {b: b for b in used}

    def find(b):
        while parent[b] != b:
            parent[b] = parent[parent[b]]
            b = parent[b]
        return b

    for i, b1 in enumerate(used):
        for b2 in used[i + 1:]:
            (c1, r1), (c2, r2) = md.origins[b1], md.origins[b2]
            if abs(c1 - c2) <= 8 and abs(r1 - r2) <= 8:
                parent[find(b1)] = find(b2)
    groups = {}
    for b in used:
        groups.setdefault(find(b), []).append(b)
    out = []
    for blocks in groups.values():
        bounds = (min(md.origins[b][0] for b in blocks), min(md.origins[b][1] for b in blocks),
                  max(md.origins[b][0] for b in blocks) + 8, max(md.origins[b][1] for b in blocks) + 8)
        out.append((bounds, sorted(blocks)))
    return sorted(out, key=lambda g: -len(g[1]))


def layout_groups(groups, area_w, area_h, pad=28):
    """Place groups side by side or stacked, whichever allows the bigger cells."""
    if not groups:
        return []
    sizes = [(b[2] - b[0], b[3] - b[1]) for b, _ in groups]
    n = len(groups)
    row_cell = min((area_w - pad * (n - 1)) // max(1, sum(w for w, _ in sizes)),
                   area_h // max(h for _, h in sizes))
    col_cell = min(area_w // max(w for w, _ in sizes),
                   (area_h - pad * (n - 1)) // max(1, sum(h for _, h in sizes)))
    horizontal = row_cell >= col_cell
    cell = max(3, min(28, row_cell if horizontal else col_cell))
    out, x, y = [], 0, 0
    for (bounds, blocks), (w, h) in zip(groups, sizes):
        out.append((x, y, cell, bounds, blocks))
        if horizontal:
            x += w * cell + pad
        else:
            y += h * cell + pad
    return out


def render_frame(screen, fonts, md: MapData, data: bytes, party, opts, mouse):
    import pygame

    font, small = fonts
    screen.fill((20, 20, 24))
    panel_cell, gap, atlas_x, atlas_y = 14, 14, 24, 90
    p_w = 8 * panel_cell
    hover = None

    # 4x3 atlas, one panel per block in local coordinates.
    for b in range(NUM_BLOCKS):
        px = atlas_x + (b % 4) * (p_w + gap)
        py = atlas_y + (b // 4) * (p_w + gap + 4)
        view = View(px, py, panel_cell, 0, 0, 8, 8, opts["flip"])
        pygame.draw.rect(screen, (84, 84, 92), (px, py, p_w, p_w), 1)
        label = f"B{b} ({md.origins[b][0]},{md.origins[b][1]})"
        screen.blit(small.render(label, True, (180, 180, 190)), (px, py - 15))
        if b not in md.used_blocks:
            continue
        draw_block(screen, small, view, md, b, 0, 0, opts)
        if party and party[0] == md.map_id and party[5] == b:
            draw_party(screen, view, party[3], party[4], party[6])
        hit = view.cell_at(*mouse)
        if hit:
            hover = (b, hit[1], hit[0])

    # Stitched world views: one panel per group of touching blocks (a map can
    # hold areas far apart in world space, e.g. map 0's castle and roof).
    groups = block_groups(md)
    area_x = atlas_x + 4 * (p_w + gap) + 30
    area_w, area_h = screen.get_width() - area_x - 20, screen.get_height() - atlas_y - 20
    for (gx, gy, cell, bounds, blocks) in layout_groups(groups, area_w, area_h):
        min_c, min_r, max_c, max_r = bounds
        wview = View(area_x + gx, atlas_y + gy, cell, min_c, min_r, max_c, max_r, opts["flip"])
        w, h = wview.size()
        pygame.draw.rect(screen, (50, 50, 58), (wview.ox - 1, wview.oy - 1, w + 2, h + 2), 1)
        tag = f"world col {min_c}..{max_c - 1}, row {min_r}..{max_r - 1}"
        screen.blit(small.render(tag, True, (150, 150, 160)), (wview.ox, wview.oy + h + 2))
        for b in blocks:
            oc, orow = md.origins[b]
            draw_block(screen, small, wview, md, b, oc, orow, opts)
        if party and party[0] == md.map_id and min_c <= party[1] < max_c and min_r <= party[2] < max_r:
            draw_party(screen, wview, party[1], party[2], party[6])
        hit = wview.cell_at(*mouse)
        if hit:
            res = md.resolve(hit[0], hit[1])
            if res and res[0] in md.used_blocks:
                hover = res

    header = [
        f"Map {md.map_id}  ({'row axis flipped: +row up' if opts['flip'] else '+row down'})"
        "   Left/Right map  W markers  F features  S specials  L lairs  E events  Y flip  Esc quit",
        "white=wall  cyan sq=doorway(1)  brown dot=door(3)  magenta=secret  red=locked  orange=walk-thru"
        "  red X=special A  blue box=special B  dark red=lair  yellow=party start",
    ]
    for k, t in enumerate(header):
        screen.blit(small.render(t, True, (220, 220, 225)), (24, 18 + k * 18))

    info_y = atlas_y + 3 * (p_w + gap + 4) + 10
    lines = map_summary_lines(md, data)
    if hover:
        lines += [""] + cell_info_lines(md, *hover)
    draw_text_block(screen, small, lines, 24, info_y)


def wrap_lines(lines, width=66):
    out = []
    for t in lines:
        while len(t) > width:
            cut = t.rfind(" ", 0, width)
            cut = cut if cut > 20 else width
            out.append(t[:cut])
            t = "    " + t[cut:].lstrip()
        out.append(t)
    return out


def draw_text_block(screen, font, lines, x, y, max_lines=30):
    for k, t in enumerate(wrap_lines(lines)[:max_lines]):
        screen.blit(font.render(t, True, (210, 210, 215)), (x, y + k * 16))


def main():
    ap = argparse.ArgumentParser(description="Render Wizardry 6 map records with every decoded field")
    ap.add_argument("--map-id", type=lambda s: int(s, 0), default=0, help="Map id (default 0)")
    ap.add_argument("--dbs", type=Path, default=DBS_PATH, help="NEWGAME.DBS or SAVEGAME.DBS")
    ap.add_argument("--screenshot", type=Path, help="Render one frame to this PNG and exit")
    ap.add_argument("--no-flip", action="store_true", help="Draw +row downward")
    ap.add_argument("--hover", help="With --screenshot: 'block,row,col' cell to show details for")
    args = ap.parse_args()

    if args.screenshot:
        os.environ.setdefault("SDL_VIDEODRIVER", "dummy")
    import pygame

    data = args.dbs.read_bytes()
    max_maps = max(1, min(NUM_MAPS, (len(data) - MAP_HEADER_SIZE) // MAP_RECORD_SIZE))
    map_id = max(0, min(args.map_id, max_maps - 1))
    md = decode_map(data, map_id)
    party = decode_party(data)
    opts = dict(markers=True, features=True, specials=True, lairs=True, events=True, flip=not args.no_flip)

    pygame.display.init()
    pygame.font.init()
    screen = pygame.display.set_mode((1700, 1000))
    pygame.display.set_caption("Wizardry 6 map record viewer")
    fonts = (pygame.font.SysFont("consolas", 17), pygame.font.SysFont("consolas", 14))

    if args.screenshot:
        mouse = (-1, -1)
        render_frame(screen, fonts, md, data, party, opts, mouse)
        if args.hover:
            # Redraw the info panel as if the mouse were over the given cell.
            b, r, c = (int(x) for x in args.hover.split(","))
            info_y = 90 + 3 * (8 * 14 + 14 + 4) + 10
            pygame.draw.rect(screen, (20, 20, 24), (0, info_y, 540, screen.get_height() - info_y))
            draw_text_block(screen, fonts[1], map_summary_lines(md, data) + [""] + cell_info_lines(md, b, r, c),
                            24, info_y)
        pygame.image.save(screen, str(args.screenshot))
        pygame.quit()
        return

    toggles = {pygame.K_w: "markers", pygame.K_f: "features", pygame.K_s: "specials",
               pygame.K_l: "lairs", pygame.K_e: "events", pygame.K_y: "flip"}
    clock = pygame.time.Clock()
    running = True
    while running:
        for event in pygame.event.get():
            if event.type == pygame.QUIT:
                running = False
            elif event.type == pygame.KEYDOWN:
                if event.key == pygame.K_ESCAPE:
                    running = False
                elif event.key in (pygame.K_RIGHT, pygame.K_LEFT):
                    step = 1 if event.key == pygame.K_RIGHT else -1
                    map_id = (map_id + step) % max_maps
                    md = decode_map(data, map_id)
                elif event.key in toggles:
                    opts[toggles[event.key]] = not opts[toggles[event.key]]
        render_frame(screen, fonts, md, data, party, opts, pygame.mouse.get_pos())
        pygame.display.flip()
        clock.tick(30)
    pygame.quit()


if __name__ == "__main__":
    main()
