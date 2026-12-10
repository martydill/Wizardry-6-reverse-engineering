# NEWGAME.DBS — World Map File Format

Applies to `NEWGAME.DBS` and `SAVEGAME.DBS`. Both use the same layout. A save
also has character records after the trailing blob.

Status (2026-12): every byte of the map record now has a known purpose. This
revision corrects several errors in the earlier version. They are listed in
[docs/MAP_DECODING_2026-12.md](../docs/MAP_DECODING_2026-12.md), with the code
addresses each finding comes from.

Reference tools:
- `scratch/dump_map_record.py`: decodes every field, lists events
  (`--map N --events`) and runs data sanity checks (`--checks`).
- `loaders/render_map_walls_reconstructed.py`: interactive renderer built on
  the same decoding. It draws walls (values 1 and 3 marked), features with their
  facing, special bits A and B, flood-filled lair areas, event glyphs,
  secret/locked edges from opcode 7, and the party start. Hover a cell for its
  full decode, including event descriptions. `--screenshot out.png [--hover
  block,row,col]` renders headless.

Conventions:
- All integers are little-endian.
- **Packed arrays** are LSB-first bitstreams, read by WROOT
  `getbits(base, idx, width)`: `bitpos = idx*width`, and the value is read from
  that bit position upward. For 2-bit fields, element 0 is bits 0–1 of byte 0;
  it is *not* the most-significant pair.
- Code addresses are overlay addresses in the repo's disassembly frame
  (header 0xF2, base 0x4572). Absolute jump-table targets are 0xE4 higher; see
  `scratch/ovr_jumptable.py`.

---

## Top-level layout

```
Offset   Size          Contents
0x0000   0x019E        Header: raw copy of DS:0x33F8..0x3595 (game flags)
0x019E   16 × 0x0C0E   Map records 0..15 (14 and 15 are all zero / unused)
0xC27E   0x0042        Party-state blob (33 words)
0xC2C0   n × 0x01B0    Character records (SAVEGAME only; n = blob w32)
```

`record_base(map) = 0x019E + map × 0x0C0E`. NEWGAME.DBS is 0xC2C0 bytes (n = 0).

SCENARIO.DBS 0x9408–0x154E7 holds maps 0–15 again, byte-identical to these
records: it is the scenario's pristine copy.

---

## Header (0x19E bytes)

WBASE reads the header with one 0x19E-byte read straight into DS:0x33F8, and
saves it the same way.

| Offset | Size | DS addr | Contents |
|---|---|---|---|
| 0x000 | 16×10 | 0x33F8 | Persistent per-map event flags, 80 bits per map. At map entry they are copied to the live set at `0x4EEC + map*10`. |
| 0x0A0 | 8 | 0x3498 | Global flag bitmap (event opcode 0x18 tests it). |
| 0x0A8 | 64 | 0x34A0 | 32 × u16 NPC state words, `0x34A0 + npc*2` (WMNPC). |
| 0x0E8 | 0x60 | 0x34E0 | Unknown; all zero in both NEWGAME and SCENARIO.HDR. |
| 0x148 | 0x28 | 0x3540 | Install path string (`C:\BANE\` in SCENARIO.HDR, empty in NEWGAME). |
| 0x170 | 0x14 | 0x3568 | Unknown, zero. |
| 0x184 | 0x14 | 0x357C | Runtime path buffer. |
| 0x198 | 6 | 0x3590 | Config bytes. 0x3592 is compared against 5. |

---

## Map record

The record is read as two chunks, into two **separate** buffers. They are not
one contiguous buffer.

| Chunk | Record offset | Size | Runtime pointer |
|---|---|---|---|
| A | +0x000 | 0x542 | `[0x4FAA]` |
| B | +0x542 | 0x6CC | `[0x4FA8]` |

Offsets in the tables below are relative to the start of their chunk.

### Cell indexing

A map has 12 blocks of 8×8 cells. Every per-cell array uses:

```
idx = block*64 + row*8 + col          (768 entries)
world_col = col_origin[block] + col
world_row = row_origin[block] + row
```

**Directions and facing** (`[0x4F9A]`): 0 = +row, 1 = +col, 2 = −row,
3 = −col. Turning right from facing 0 gives facing 1. The game never names
these directions. An earlier version of this doc called +row "south", which
holds only if row 0 is drawn at the top.

### Chunk A (0x542 bytes)

| Offset | Size | Format | Contents |
|---|---|---|---|
| 0x000 | 0x60 | 8×4×3 bytes | Random encounter tables: 8 tables × 4 rows × 3 tiers of monster IDs (SCENARIO type 4). |
| 0x060 | 0xC0 | 2-bit × 768 | Wall plane A: the edge between (row) and (row+1). |
| 0x120 | 0xC0 | 2-bit × 768 | Wall plane B: the edge between (col) and (col+1). |
| 0x1E0 | 12 | u8 | Block world-column origin. |
| 0x1EC | 12 | u8 | Block world-row origin. |
| 0x1F8 | 0x180 | 4-bit × 768 | Feature ID per cell. |
| 0x378 | 0xC0 | 2-bit × 768 | Feature facing per cell (the direction a wall-mounted feature faces). |
| 0x438 | 2 | — | Padding (zero in every map). |
| 0x43A | 0x60 | 1-bit × 768 | Special floor A: pit, chasm or water (see below). |
| 0x49A | 0x60 | 1-bit × 768 | Special B: overhead/ceiling marker; blocks movement on map 2 (see below). |
| 0x4FA | 0x18 | 3-bit × 60 | Lair seed local column, 5 per block (`block*5+i`). |
| 0x512 | 0x18 | 3-bit × 60 | Lair seed local row, 5 per block. |
| 0x52A | 12 | 2 × 4-bit | Per-block encounter table indices: low nibble = first, high nibble = second. |
| 0x536 | 12 | u8 | Per-block % chance of using the first table. |

#### Random encounters

WMAZE 0x4597(table) builds a group as follows:

- `row = random(100) % 4`.
- `r = random(100)`. The tier is 0 if r < 74, 1 if r is 74–91, and 2 if
  r ≥ 92.
- Monster = `table[row][tier]`.

The table for a block is the low-nibble index with probability `+0x536[block]`%,
and the high-nibble index otherwise.

#### Lairs (fixed-encounter areas)

At map entry, WMAZE 0x4651 flood-fills from each lair seed `(col,row)` of each
block. The fill spreads through edges whose wall value is 0 and builds a
768-bit bitmap at DS:0x4E08. Seeds at (0,0) are unused. Entering a marked cell
calls 0x4604(block), which starts an encounter from that block's tables
(state 0xA). Winning the fight erases the matching seed, so the lair stays
cleared.

#### Walls

| Value | Meaning |
|---|---|
| 0 | Open |
| 1 | Passable doorway. A revealed secret door or an opened gate becomes 1. |
| 2 | Solid wall. Secret doors (event opcode 7) sit on value-2 edges; this was checked for every one in the data. |
| 3 | Door. Moving into it while facing it plays the door-open animation and lets the party through. |

These are the rules for the four sides of cell `(block,row,col)`, as used by
the movement and view code at 0x7A37:

| Facing | Wall read |
|---|---|
| 0 (+row) | plane A of the cell |
| 1 (+col) | plane B of the cell |
| 2 (−row) | plane A of world cell (row−1) |
| 3 (−col) | plane B of world cell (col−1) |

A neighbour cell is found by world coordinates, so it can be in another block.
If no block contains it, the edge reads 0 (open) on maps 10 and 12 and
2 (solid) on every other map.

**Block resolution** (0x79FA): to find the block that holds a world cell, the
game tries the hint block first, then the last block it found (`[0x4FA6]`),
then blocks `hint+1, hint+2, …` in a cycle. There is **no** "origin (0,0)
means disabled" rule. Unused blocks just have origin (0,0) and all-zero
contents; in the shipped data they are map 10 blocks 0–7, map 11 blocks 0–1
and 8–11, and map 13 blocks 2–7. Live blocks never overlap.

#### Features (+0x1F8) and feature facing (+0x378)

The 4-bit array is a plain linear stream. Byte offset =
`0x1F8 + block*32 + (row*8+col)//2`, with even indices in the low nibble. The
old "three 128-byte banks of 2×2 quadrants" description decodes the same bytes
the same way, but the quadrants do not mean the blocks are spatially adjacent.

View code (WMAZE 0x7A37 and the view builders) turns a feature into a view code:

- **Wall-mounted features** are drawn only on the edge the party is looking at
  when `facing == feature_facing[cell]`.
- **Floor and ceiling features** do not depend on direction. They set flag
  arrays instead.

| ID | Kind (from code) | View code / flag | Count (maps 0–13) | Old renderer label (unverified) |
|---|---|---|---|---|
| 0 | none | — | — | — |
| 1 | wall-mounted | 5 | 102 | "stairs up" (doubtful) |
| 2 | wall-mounted | 6 | 103 | "stairs down" (doubtful) |
| 3 | wall-mounted | 8 | 192 | sconce |
| 4 | wall-mounted | 9 | 15 | fountain |
| 5 | wall-mounted | 0xE | 61 | secret button |
| 6 | floor | flag array 0x50B8 | 8 | pressure plate |
| 7 | wall-mounted | 4 | 143 | portcullis |
| 8 | wall-mounted | 7 | 20 | shackles |
| 9 | wall-mounted | 0xA | 86 | niche |
| A | wall-mounted | 0xB | 7 | niche (blue box) |
| B | wall-mounted | 0xC | 32 | niche (red box) |
| C | wall-mounted | 0xD | 139 | niche (bones) |
| D | floor | flag array 0x5050 | 15 | water |
| E | floor | flag array 0x50AB | 46 | pit (floor hole) |
| F | ceiling | flag array 0x5043 | 12 | ceiling hole |

Features are drawn only. Behaviour (falling, teleporting, buttons) comes from
event entries and the special bits. IDs 1 and 2 never share a cell with a
teleport (opcode 1) event, so "stairs" is unlikely; ID 5 shares a cell with a
teleport 15 times and ID 0xE 7 times. Event opcode 0x17 can rewrite a cell's
feature and feature facing at runtime.

#### Special bits

- **+0x43A (A)**: the view code sets per-map floor-flag arrays. What happens on
  entering a marked cell depends on the map (WMAZE 0x56D1, per-map jump table):
  - Maps 0, 2, 3, 4, 6, 11: death fall (message 10000, "you fell to your death").
  - Map 1: block 10 is a chute. The party is moved to block 4/5.
  - Maps 8, 10, 12: the party is pushed back (0x55C5, system message 0x805),
    unless party effect `[0x4ECA]` (probably levitation) is active.
  - Maps 5, 7, 9: no effect.
- **+0x49A (B)**: in the view code it sets the ceiling flag array 0x5043 on
  maps 0, 1, 3, 4, 6, 8 and 10–13. In movement (0x582A), only on **map 2** does
  it block the step, with system message 0x7E6. On other maps it only affects
  drawing.

### Chunk B (0x6CC bytes): event table

Chunk B holds 144 event entries, stored as a structure of arrays:

| Offset | Format | Field |
|---|---|---|
| 0x000 | u16 × 144 | w0 (usually a message ID or item) |
| 0x120 | u16 × 144 | w1 |
| 0x240 | u16 × 144 | w2 (packed parameters) |
| 0x360 | u8 × 144 | opcode (0 = empty slot) |
| 0x3F0 | u8 × 144 | local column |
| 0x480 | u8 × 144 | local row |
| 0x510 | u8 × 144 | block |
| 0x5A0 | u8 × 144 | flag number (bit in the map's 80-bit flag set) |
| 0x630 | u8 × 144 | param |
| 0x6C0 | u8 × 12 | first entry index for each block (0xFF = none) |

Entries are grouped by block, and `+0x6C0` gives the first entry of each block.
`--checks` confirms this on every map.

When the party enters a cell (WMAZE 0xC807, dispatch table at true address
0xC9CE), every entry at that `(block,col,row)` runs in table order. An entry is
skipped if its flag bit is already set in the live per-map flags
(`0x4EEC + map*10`). Flag 0 is never set, so entries with flag 0 always run.

The shared helpers are:

- **COMPLETE(mode)** (0xA0D8): mode ≥ 1 sets the entry's flag in the live flags.
  Mode ≥ 2 also sets it in the header copy, so it survives save and reload. Most
  opcodes take a 2-bit "completion" field that becomes this mode.
- **BRANCH(a, b, cond)** (0xBB03): if cond is 0, clear flag a and set flag b;
  otherwise clear b and set a. Branching opcodes use this to enable one set of
  follow-up entries or another.
- **notice(char)** (0xA411): succeeds if `random(map*10+110) < char[+0x13F]`.

Cell targets in w2 (opcodes 1, 0xA, 0x15, 0x17) use the packing bits 0–2 = col,
bits 3–5 = row, bits 6–9 = block.

| Op | Name | Fields |
|---|---|---|
| 1 | Teleport / map change | w2: target cell, bits 10–11 completion. param = target map (99 = special). w0 = variant: 0/1 plain; 2 = sound 8 plus fall damage. |
| 2 | Spinner / forced move | w2: 0–7 repeat count, 8–11 allowed-direction mask, 12 animate, 13 clockwise, 14 random distance. param = distance; w1 = delay; w0 = message. |
| 3 | Treasure | w0 = message shown on approach; w1 = message shown when opened (on map 0, 10070 "OPEN ME FIRST" → 10080 "INSIDE THE CHEST…"). w2: bit 8 = message only; bit 14 = directional, with bits 12–13 the facing. param = SCENARIO type-7 treasure index → state 0x15 (WTREA). Opened with the Open command. |
| 4 | Fixed combat | param = monster ID, or, if w2 bit 3 is set, an encounter table. w2 bits 4–5 = completion. Sets `[0x4354]=1` → combat. |
| 5 | NPC | param = NPC id (SCENARIO type 5) → state 0x12 (WMNPC). w2 bit 2 = directional, with bits 0–1 the facing. |
| 6 | Item check | Checks whether the party holds item w0 (inventory slot flag bit 0), then BRANCH(w1, param, !found). w2 bits 0–1 = completion when the item is found. |
| 7 | Door lock / secret | Per direction d: w2 bits 2d..2d+1 = lock (0 none; 1/2 locked → message 0x7E5; 3 = can walk through the solid wall). w2 bits 8+2d..9+2d = hidden; 2 = secret, which the Search command (0xC98E) reveals by setting the wall to 1. w1 = key item (WDOPT item use). param bits 0–4 = lock difficulty, bits 5–6 = completion. w0 = message. |
| 8 | Search spot | If w0 > 0, show message w0; otherwise run a notice check. The Search command (0xCB2C) uses w2 bit 14 plus bits 12–13 (directional), bits 0–7 (flag to set), bit 10, and bits 8–9 (completion). |
| 9 | Trap | w2: 0–3 damage, 4–7 level, 8–11 effect type (1–5 via 0xAA88, ≥ 6 via 0xAC34, 4 special), 12 announce, 15 no saving throw, 13–14 completion. w1 = resistance index (`char+0x152+w1`). param = sound (≥ 0xE is music). w0 = message. Avoid check: `random(54) < DEX(+0x130) − level`. |
| 0xA | Set walls | w2: target cell, bit 10 = redraw, 11–12 = completion. param = four 2-bit wall values for directions 0..3. w0 = sound. |
| 0xB | Flag op | Runs if `flag[w0] == flag[w1] == w2 bit 15`. It then applies op w2 bits 12–13 (0 clear, 1 set, 2 toggle) to flag w2 bits 0–7 of map w2 bits 8–11. Bit 14 makes it persist. param = sound. |
| 0xC | Choice / sequence puzzle | w2: 0–3 choice count, 4–7 rounds, 8–11 sound, 12–15 options. The option texts are messages from w0; each starts with 2 ASCII digits that give its flag. w1 low/high byte = fail/success flag. param = offset of the intro message. |
| 0xD | Typed answer | Accepted answers are messages `w0 + (w2 & 0xFF)`. A `$` prefix is special. Then BRANCH(w1, param, failed). w2 bit 11 = directional (bits 9–10); bit 8 + 1 = completion. |
| 0x10 | Message | w0 = message. w2: bit 6 = directional (bits 4–5), bit 2 = style, bits 0–1 = completion. |
| 0x13 | Item use | Handled in WDOPT: using item w0 here clears flag w2 bits 0–7 and sets flag w2 bits 8–15. param = sound or music. |
| 0x15 | Gate / portcullis | w2: target cell, bit 10 = animate, bit 11 = close (wall becomes 2) instead of open (wall becomes 1). The high byte of w1 = edge direction. w0 = animation parameters. param = sound. |
| 0x16 | Random branch | N = w2 bits 0–7. With probability param/N, enable flag w0; otherwise flag w1. Bit 8 = persist; 9–10 = completion. Hard-coded: map 7 flag 0x18 also sets flag 0x12. |
| 0x17 | Set feature | w2: target cell, bit 10 = redraw, 11–12 = completion. w0 = feature ID; param = feature facing; w1 = sound. |
| 0x18 | Global flag test | BRANCH(w1, param, global_flag[w0]). w2 bits 0–1 = completion. |
| 0x19 | Stat effect (fountain-like) | param = required facing. w0 = message. The player chooses a character. w1 = dice (high nibble = count, low nibble = sides). w2 bits select what changes: max HP, max stamina, SP, and so on. Not fully decoded. |

Opcodes 0xE, 0xF, 0x11, 0x12 and 0x14 are no-ops in the dispatcher and never
appear in the data.

Opcode counts across maps 0–13: 1:262, 2:27, 3:92, 4:70, 5:40, 6:4, 7:64,
8:86, 9:69, 0xA:12, 0xB:145, 0xC:29, 0xD:3, 0x10:265, 0x13:98, 0x15:74,
0x16:20, 0x17:102, 0x18:18, 0x19:11.

Message IDs ≥ 10000 come from MSG.DBS (`python -m loaders.message_parser ID`).
The text matches the events: on map 0, for example, the chests' "OPEN ME
FIRST" text sits on treasure events. Small IDs (0x7E5, 0x7E6, 0x805, …) are
system strings that are not in MSG.DBS.

---

## Party-state blob (0x42 bytes = 33 words)

| Word | Global | Meaning |
|---|---|---|
| w0 | 0x363C | Current map |
| w1–w6 | 0x4FA4, 0x4FA2, 0x4FA0, 0x4F9E, 0x4F9C, 0x4F9A | World column, world row, local column, local row, block, facing |
| w7 | 0x4F98 | Previous map |
| w8–w13 | 0x4F96..0x4F8C | Previous position, in the same order |
| w14–15 | 0x4F80 | u32 counter (probably the game clock) |
| w16–17 | 0x4F7C | u32 (unknown) |
| w18–19 | 0x4F78 | u32 (unknown) |
| w20–31 | 0x4EC8+4i / 0x4ECA+4i | 6 × (timer, flag) party effects. `0x4ECA` suppresses the push-back on maps 8/10/12 (levitate?). |
| w32 | 0x43CE | Party size; that many 0x1B0-byte character records follow the blob |

NEWGAME start position: map 0, world (127,117), local (7,1), block 0, facing 0.

---

## Remaining unknowns

- Header 0x0E8–0x147 and 0x170–0x183. Both are zero in shipped data, and no
  code use was found yet.
- Blob u32s at 0x4F7C and 0x4F78; which party effect each 0x4EC8 slot is.
- The exact stat bits of opcode 0x19.
- Text for system message IDs below 10000.
- True names for feature IDs 1, 2 and 5 (check against the MAZEDATA wall
  graphics).
