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

SCENARIO.DBS holds maps 0–15 again as the scenario's pristine copy, with the
same bytes as the NEWGAME records but split into two record types (DISK.HDR
bases, MASTER.HDR sizes): type 2 is chunk A (0x542 bytes, 16 records from
0x9408) and type 3 is chunk B (0x6CC bytes, 16 records from 0xE828), ending at
0x154E7. Map m's chunk A is at 0x9408 + m × 0x542 and its chunk B at
0xE828 + m × 0x6CC; the whole 0xC0E record is not stored contiguously there.

---

## Header (0x19E bytes)

WBASE reads the header with one 0x19E-byte read straight into DS:0x33F8, and
saves it the same way.

| Offset | Size | DS addr | Contents |
|---|---|---|---|
| 0x000 | 16×10 | 0x33F8 | Persistent per-map event flags, 80 bits per map. At map entry they are copied to the live set at `0x4EEC + map*10`. |
| 0x0A0 | 8 | 0x3498 | Global flag bitmap (event opcode 0x18 tests it). |
| 0x0A8 | 64 | 0x34A0 | 32 × u16 NPC state words, `0x34A0 + npc*2` (WMNPC). |
| 0x0E8 | 0x60 | 0x34E0 | Never addressed directly by any overlay (spare); all zero in both NEWGAME and SCENARIO.HDR. |
| 0x148 | 0x28 | 0x3540 | Install path string (`C:\BANE\` in SCENARIO.HDR, empty in NEWGAME). |
| 0x170 | 3 | 0x3568 | Start-up config read by WINIT 0x4A9A: a flag, then a 16-bit value (0x3569 high, 0x356A low), passed to WROOT 0x3519. Zero in shipped files. |
| 0x173 | 0x11 | 0x356B | Never addressed directly; zero. |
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
| 0x43A | 0x60 | 1-bit × 768 | Special A: pit, chute or water, depending on the map (see below). |
| 0x49A | 0x60 | 1-bit × 768 | Special B: ceiling marker; solid rock on map 2 (see below). |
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
and the high-nibble index otherwise (0x4604: `getbits4(0x52A, block*2 + sel)`).

**Encounter rate.** After each step that triggers nothing else, WMAZE 0x7187
starts a random encounter when `random(1000) >= 995`: 0.5% per step. Resting
(0x6310) can also be interrupted by an encounter from the block's tables.

#### Lairs (fixed-encounter areas)

At map entry, WMAZE 0x4651 flood-fills from each lair seed `(col,row)` of each
block. The fill spreads through edges whose wall value is 0 and builds a
768-bit bitmap at DS:0x4E08. The fill stays inside the block (coordinates wrap
mod 8). Map entry (0x4963) skips a seed whose `col + row` is 0, so (0,0) means
"no seed". Entering a marked cell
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

| ID | Kind (from code) | View code / flag | Count (maps 0–13) | Name | Evidence |
|---|---|---|---|---|---|
| 0 | none | — | — | — | — |
| 1 | wall-mounted | 5 | 102 | stairs up | Always on an open edge; the cell beyond it holds a teleport in 101 of 102 cases |
| 2 | wall-mounted | 6 | 103 | stairs down | Same pattern: 102 of 103. ID 1 leads to a lower map number more often, ID 2 to a higher one |
| 3 | wall-mounted | 8 | 192 | sconce | Always on a solid wall; no events of its own |
| 4 | wall-mounted | 9 | 15 | fountain | 11 of 15 carry the drink/stat event (op 0x19) |
| 5 | wall-mounted | 0xE | 61 | button / switch | Search (39) and set-feature (24) events; sits with teleports 15 times |
| 6 | floor | flag array 0x50B8 | 8 | pressure plate | Flag-op (7) and set-feature (7) events |
| 7 | wall-mounted | 4 | 143 | portcullis / gate | Gate events (op 0x15) 68 times, item use 60 times |
| 8 | wall-mounted | 7 | 20 | shackles | Unverified (old label) |
| 9 | wall-mounted | 0xA | 86 | niche (empty) | Op 0x17 sets a looted box niche back to 9 |
| A | wall-mounted | 0xB | 7 | niche with box (blue) | Treasure (7) and set-feature (7) events |
| B | wall-mounted | 0xC | 32 | niche with box (red) | Treasure (34) and set-feature (35) events |
| C | wall-mounted | 0xD | 139 | niche (bones) | Unverified (old label) |
| D | floor | flag array 0x5050 | 15 | water | Unverified (old label); no events |
| E | floor | flag array 0x50AB | 46 | pit (floor hole) | Trap (25) and teleport (7) events |
| F | ceiling | flag array 0x5043 | 12 | ceiling hole | Trap events (7) |

Features only decide graphics. Behaviour comes from event entries and the
special bits. Movement code at 0x5610 also checks features 1 and 2: stepping
through the edge a stair faces suppresses the normal redraw (`[0x5032] = 0`),
because the stair cell's teleport redraws the view. Event opcode 0x17 can
rewrite a cell's feature and feature facing at runtime.

#### Special bits

- **+0x43A (A)**: the view code sets per-map floor-flag arrays. What happens on
  entering a marked cell depends on the map (WMAZE 0x56D1, per-map jump table
  at true 0x58E7):
  - **Pit** (maps 0, 2, 3, 4, 6, 11): death fall, message 10000 "you fell to
    your death".
  - **Chute** (map 1): only in block 10. The party plays sound 8 and drops to
    block 4 (local col+4, row+3) if col < 4, otherwise to block 5 (col−4,
    row+3). A special-A cell in any other block of map 1 is a death fall.
  - **Water** (maps 8, 10, 12): the party is pushed back (0x55C5) with message
    2053 "not on water", unless the on-water flag `[0x4ECA]` is set. On map 12,
    blocks 9–11 never push back.
  - Maps 5, 7, 9: no effect.

  `[0x4ECA]` is set only by using an item whose use code is 5 while on map 8
  (WDOPT 0x7DBE); on any other map the item fizzles (message 2055). It is
  cleared when the party steps onto a cell without bit A, or enters any map
  other than 8. Map 8's view code also checks it (0x7234), so this is the raft
  or boat for crossing the river.
- **+0x49A (B)**: in the view code it sets the ceiling flag array 0x5043 on
  maps 0, 1, 3, 4, 6, 8 and 10–13. In movement (0x582A), only on **map 2** does
  it block the step, with message 2022 "you are in rock". On other maps it only
  affects drawing.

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
| 1 | Teleport / map change | w2: target cell, bits 10–11 completion. param = target map; 99 becomes map −1, which leaves the maze without redrawing (special exit). w0 = variant (jump table at true 0xA365): 0/1 plain; 2 = chute (message 2052 "a chute", sound 8, delay, fall flag `[0x503E]`); 3 = does nothing; 4–6 = sound 8 then teleport (stairs; w0 6 is used 11 times). |
| 2 | Spinner / forced move | w2: 0–7 repeat count, 8–11 allowed-direction mask, 12 animate, 13 clockwise, 14 random distance. param = distance; w1 = delay; w0 = message. |
| 3 | Treasure | param = SCENARIO type-7 treasure record (see below) → `[0x43C4]`, state 0x15 (WTREA). w0 = message shown on entry; w1 = message shown when opened (map 0: 10070 "OPEN ME FIRST" → 10080 "INSIDE THE CHEST…"). w2 bit 8: 0 = loot is given on entry; 1 = container, so entry shows only the message and the OPEN command (0xD9B2) gives the loot. Bit 14 = directional, with bits 12–13 the facing (checked by both paths). |
| 4 | Fixed combat | param = monster ID, or, if w2 bit 3 is set, an encounter table. w2 bits 4–5 = completion. Sets `[0x4354]=1` → combat. |
| 5 | NPC | param = NPC id (SCENARIO type 5) → state 0x12 (WMNPC). w2 bit 2 = directional, with bits 0–1 the facing. |
| 6 | Item check | Checks whether the party holds item w0 (inventory slot flag bit 0), then BRANCH(w1, param, !found). w2 bits 0–1 = completion when the item is found. |
| 7 | Door lock / secret | Per direction d: w2 bits 2d..2d+1 = lock state, copied into `[0x4EE0+2d]` each time the cell is entered (0 none; 1 or 2 = locked: moving into a door (wall 3) in that direction shows message 2021 "locked"; movement treats 1 and 2 the same, and no difference between them has been found; 3 = can walk through the solid wall). w2 bits 8+2d..9+2d = hidden; 2 = secret, which the Search command (0xC98E) reveals by setting the wall to 1. w1 = key item (WDOPT item use). param bits 0–4 = lock difficulty, bits 5–6 = completion. w0 = message. |
| 8 | Search spot | If w0 > 0, show message w0; otherwise run a notice check (success shows 2040 "detects something unusual"). The Search command (0xCB2C) uses w2 bit 14 plus bits 12–13 (directional), bits 0–7 (flag to set), bit 10, and bits 8–9 (completion). |
| 9 | Trap (0xAD65) | w2 bits 8–11 = type T. **T = 4**: message 10000 "you fell to your death" and stop. Otherwise, for each character who fails the avoid check (`random(54) > DEX(+0x130) − level`): damage `0xAB3C(char, level, dmg)` unless bit 15 is set. When w1 ≠ 0, the character resists if `random(100) <= char[+0x152+w1] − 3*level`. Then T 1–5 inflicts 5261+T (1 unconscious, 2 stone, 3 dies, 5 lost), and T ≥ 6 inflicts condition T−6 (message 5244+T: silenced, frightened, asleep, paralyzed, …) via 0xAC34. w2 bits 0–3 = damage, 4–7 = level, 13–14 = completion. Bit 12: if Levitate (`[0x4EDC]`) is active, show 2056 "protected by levitation" and take no damage. param = sound (≥ 0xE is music). w0 = message. In the data, T is 0 (damage only, 37), 4 (death fall, 26), 6, 7, 11 or 14. |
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
| 0x19 | Fountain / drink (0xC393) | param = required facing. w0 = message. The player picks who drinks (2047 "who drinks"); dead characters (status ≥ 3) get nothing. w1 = dice: high nibble = count, low nibble = sides. For each set bit of w2 (jump table at true 0xC894): 0 +stamina (`+0x1C`, capped at `+0x1E`); 1 +SP in all 6 realms (`+0x28+4k`, cap `+0x2A+4k`); 2 +HP (`+0x18`, cap `+0x1A`); 3 cure poison (clear `+0x1A4`, `+0x127`); 4 cure paralysis (`+0x125`); 5 status 2 → 0; 6 clear conditions `+0x123/+0x124/+0x126/+0x12A/+0x12B`; 7 unused; 8 −stamina (at ≤ 0, `+0x124` asleep += 6+rand(6)); 9 −SP; 10 −HP (at ≤ 0 the character dies: status 3, death sound); 11 poison (`+0x1A4` = max(count), `+0x127` = max(roll)); 12 paralyze (`+0x125`); 13 status ≥ 2; 14 sleep (`+0x124`). Afterwards message 2048 + good + 2·bad is shown: 2048 "no effect", 2049 "refreshing", 2050 "poison", 2051 "unusual". Good = any bit 0–6; bad = any bit 8–14. |

Opcodes 0xE, 0xF, 0x11, 0x12 and 0x14 are no-ops in the dispatcher and never
appear in the data.

Opcode counts across maps 0–13: 1:262, 2:27, 3:92, 4:70, 5:40, 6:4, 7:64,
8:86, 9:69, 0xA:12, 0xB:145, 0xC:29, 0xD:3, 0x10:265, 0x13:98, 0x15:74,
0x16:20, 0x17:102, 0x18:18, 0x19:11.

**All** message IDs, including the system strings below 10000, come from
MSG.DBS. WROOT 0x677 `get_string(id)` binary-searches the MSG.HDR ranges
`(first_id, offset, count, bank)` and steps `id − first_id` length-prefixed
records inside a 1 KB bank. `bane.data.message_parser.load_messages()` joins a
whole range into one text, which hides short strings. Use
`load_message_records()` (one record per ID, 5161 IDs) for those. Map-related
system strings:

| ID | Text | Used by |
|---|---|---|
| 2020 (0x7E4) | "ouch" | bumping into a wall |
| 2021 (0x7E5) | "locked" | locked door (op 7) |
| 2022 (0x7E6) | "you are in rock" | special B on map 2 |
| 2025 | "an encounter" | random encounter |
| 2040 | "detects something unusual" | notice check |
| 2047 | "who drinks" | op 0x19 |
| 2048–2051 | "no effect" / "refreshing" / "poison" / "unusual" | op 0x19 result |
| 2052 (0x804) | "a chute" | op 1 variant 2 |
| 2053 (0x805) | "not on water" | special A water push-back |
| 2055 | "fizzle" | raft item used off map 8 |
| 2056 | "protected by levitation" | trap bit 12 |
| 5250+k | condition names (silenced, frightened, asleep, paralyzed, blinded, poisoned, diseased, …) | condition k at character `+0x122+k` |
| 5300–5315 | trap names (NO TRAP, VORPAL BLADES, …, KISS OF DEATH) | treasure trap mask |
| 10000 | "you fell to your death" | pits, trap type 4 |

### Treasure records (SCENARIO.DBS type 7, 40 bytes)

These are read by WTREA 0x951D, which uses opcode 3's param as the record
index.

| Offset | Format | Contents |
|---|---|---|
| +0x00 | 6 × (u16 a, u16 b, u8 kind, u8 chance) | Loot entries. Each is rolled on its own: it happens if `random(100) < chance`. |
| +0x24 | u16 | Trap mask: bit k = trap name 5300+k may be chosen (bit 0 = "NO TRAP"). 0x65CD picks a set bit at random. |
| +0x26 | u8 | Zero in all records. |
| +0x27 | u8 | Trap mode: 0 = no trap step; 1 and 2 set `[0x5024]` to 0 and 1 before the trap screen (0x9021). |

Kinds:
- **1 = gold**: `random(a − b) + b`. The total is divided among the living
  party members and added to character `+0x14` (u32).
- **2 = item**: item `a + random(b)`.
- **4 = experience**: `a × b`, added to every living character's `+0x0C` (u32).

Treasure #1 (the "OPEN ME FIRST" chest on map 0) is LT. HEAL, CURE LT. CND,
CURE POISON and AMULET=LIFE, as its scroll says ("a cure but twice, and
healing thrice, one life…"). `loaders/scenario_names.py` decodes these records
and links monster, NPC and item IDs to their names.

---

## Party-state blob (0x42 bytes = 33 words)

| Word | Global | Meaning |
|---|---|---|
| w0 | 0x363C | Current map |
| w1–w6 | 0x4FA4, 0x4FA2, 0x4FA0, 0x4F9E, 0x4F9C, 0x4F9A | World column, world row, local column, local row, block, facing |
| w7 | 0x4F98 | Previous map |
| w8–w13 | 0x4F96..0x4F8C | Previous position, in the same order |
| w14–15 | 0x4F80 | Game clock in turns: +1 per turn (0x7030), +60 per hour of rest. Every 10 turns (clock % 10 == 5) one living character loses stamina. |
| w16–17 | 0x4F7C | Clock value at the last rest/fatigue update (0x6310). |
| w18–19 | 0x4F78 | Accumulated awake time, in turns. Rest converts it in 240-turn (4-hour) units. |
| w20–31 | 0x4EC8..0x4EDF | Party spell effects, 6 × (duration, power). They count down in 0x54D3; when a duration reaches 0 its power is cleared, except slot 0. Slot 0 `0x4EC8` = Direction (compass, +100×level), and `0x4ECA` is the on-water (raft) flag. Slot 1 `0x4ECC/CE` = Armorplate. Slot 2 `0x4ED0/D2` = Detect Secret. Slot 3 `0x4ED4/D6` = Enchanted Blade. Slot 4 `0x4ED8/DA` = Magic Screen. Slot 5 `0x4EDC` = Levitate (+5×level; protects from bit-12 traps). The spell-id switch is in WMEXE at 0x9374, and the names are messages 4000+spell id. |
| w32 | 0x43CE | Party size; that many 0x1B0-byte character records follow the blob |

NEWGAME start position: map 0, world (127,117), local (7,1), block 0, facing 0.

---

## Remaining unknowns

- Lock states 1 and 2 (op 7) behave the same in movement. Any difference is in
  the unlock paths (WDOPT 0x4F6D, WMAZE 0xCDA7), which haven't been traced.
- Treasure trap mode values 1 and 2 (`[0x5024]`), and the trap screen 0x9021.
- Op 8 w2 bit 10, op 0xC/0xD sound and `$`-answer handling, op 0x15 animation
  parameters, and op 2 random distance. All are minor.
- Labels for features 8, 0xC and 0xD come only from the old renderer.
- Header 0x0E8–0x147 and 0x173–0x183 are never addressed directly; they could
  still be reached through an index.
- Character status value 2 (set by op 0x19 bit 13, cured by bit 5) isn't named.
- No SAVEGAME.DBS was available, so the blob and the character records after it
  haven't been checked against a real save. Nothing here has been checked in a
  running game.
