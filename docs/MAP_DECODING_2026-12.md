# Map record decoding: findings and corrections (2026-12)

This is a companion to `file_format_docs/MAP_NEWGAME_DBS.md`, which has been
rewritten. This file records **what was wrong** in the earlier map docs and
tools, and **where in the code** each new finding comes from.

Method: linear disassembly of every overlay (`scratch/disasm_all_overlays.py`).
Every reference to the map buffers `[0x4FAA]` (chunk A) and `[0x4FA8]`
(chunk B) was listed (`scratch/map_buffer_xrefs.py`, 229 distinct sites), and
each site was traced. The results were checked against the shipped data with
`scratch/dump_map_record.py --checks`.

## Address-frame gotcha (affects all overlay work)

The repo disassembles overlays with code at file offset 0xF2 loaded at
CS:0x4572. The real overlay code starts at file offset **0x0E**, so true CS
addresses are **0xE4 higher** than repo addresses. Relative jumps and calls
come out right either way. Absolute targets, such as jump tables and
`cs:`-relative data, are only right in the true frame.
`scratch/ovr_jumptable.py` prints both frames. In the same way, overlay
calls into WROOT land at image offset = repo-frame target + 0xE4
(`scratch/wroot_dis.py`).

## Bugs found in the previous map documentation and tools

| # | Old claim | Correct | Evidence |
|---|---|---|---|
| 1 | 2-bit fields are packed "most-significant pair first". | LSB-first; element 0 = bits 0–1. The formula in the old doc was already right; only the prose was wrong. | WROOT getbits (repo 0x2841) |
| 2 | Chunks A and B form one contiguous buffer `[0x4FAA]`. | They are separate buffers: A at `[0x4FAA]`, B at `[0x4FA8]`. | WBASE load path; every xref |
| 3 | A block whose origin is (0,0) is disabled. | The game has no such rule. Block lookup (0x79FA) tries the hint block, then the last-found block `[0x4FA6]`, then cycles. Unused slots are simply all-zero with origin (0,0). | WMAZE 0x79FA/0x7A37; data check |
| 4 | Plane A = "south", plane B = "east". | Plane A is the +row edge and plane B the +col edge. Facing 0 = +row, 1 = +col. Compass names only hold if row 0 is drawn at the top. | 0x7CA8 step code (lateral −1/0/+1 argument) |
| 5 | +0x000–0x05F unknown. | 8 random-encounter tables (4×3 monster IDs). | WMAZE 0x4597 |
| 6 | +0x180–0x1DF is unknown space between the planes and the origins. | Part of plane B (0x120–0x1DF, 0xC0 bytes). | — |
| 7 | Feature grid = 3 banks of 2×2 quadrants. | A plain linear 4-bit stream indexed by block*64+row*8+col. It decodes the same bytes the same way, but the quadrants have no spatial meaning. | getbits(…, 4) calls |
| 8 | +0x378–0x541 is unknown. | Feature facing (2-bit), special bits A and B (1-bit), lair seeds (3-bit col and row), and per-block encounter selection. | see the format doc |
| 9 | The 1-bit and 3-bit arrays at 0x43A/0x49A/0x4FA/0x512 are in chunk B. | They are in chunk A (offsets relative to `[0x4FAA]`). | xrefs |
| 10 | Chunk B is "mostly undecoded". | It is a 144-entry event table (structure of arrays) plus a per-block first-entry index. 20 opcodes were decoded. | WMAZE 0xC807, dispatch at true 0xC9CE |
| 11 | Wall 1 = "special passage", 3 = "door". | 1 = passable doorway (what revealed secret doors and opened gates become). 2 = solid; it also carries secret doors (event opcode 7). 3 = door that opens with an animation when faced. | Search 0xC98E; gate op 0x15; movement |
| 12 | Feature IDs are behavioural (stairs, pits, …). | Features only choose graphics. Wall-mounted ones need `facing == feature_facing`; 6/D/E/F are direction-independent floor and ceiling flags. Behaviour comes from events. IDs 1/2 never share a cell with a teleport, which makes the "stairs" labels doubtful. | view builders; data check |
| 13 | Blob w01..w13 = "world anchor / origin state". | Current position (w1–w6), previous map (w7) and previous position (w8–w13). | WBASE save/load |
| 14 | Blob w20..w25 = 32-bit pairs at 0x4F80/7C/78. | Those are w14–w19. w20–w31 are six (timer, flag) party-effect pairs at 0x4EC8. | WBASE save/load |
| 15 | Blob w32 = count of trailing 0x1B0-byte "block records". | Party size; the 0x1B0 records are **character records** (SAVEGAME). | record size = PCFILE character record |
| 16 | The header is an "index / global data". | It is a raw dump of DS:0x33F8–0x3595: 16×80-bit persistent event flags, global flags, NPC state words, and paths and config. | WBASE single 0x19E read/write |

Other tools to watch for (not changed here):
- `loaders/scenario_viewer.py` uses `MONSTER_TABLE_OFFSET = 0x154E6`. The
  SCENARIO.DBS monster records start at 0x154E8, and the names are at record
  +0x00 (4 × 16-byte name forms).
- The docs flagged in `docs/STATUS_REVIEW_2026-12.md` misread
  SCENARIO.DBS 0x9408–0x154E7 as spell, class or race tables. That range is
  the 16 map records, identical to NEWGAME.DBS.

## Data sanity checks (`scratch/dump_map_record.py --checks`)

- Every block with origin (0,0) on maps 0–13 is empty and has no events
  (map 10 blocks 0–7, map 11 blocks 0–1 and 8–11, map 13 blocks 2–7). Maps 14
  and 15 are all zero.
- No two live blocks overlap.
- Every opcode-7 "hidden" direction sits on a value-2 wall. The one
  exception, map 1 event 44 (direction 2 at row 0), looks across a block
  boundary, and the checker does not resolve cross-block edges.
- The +0x6C0 per-block first-entry index matches the event table on every map.
- Event messages read sensibly. On map 0, the treasure events carry "OPEN ME
  FIRST" in w0 and "INSIDE THE CHEST ARE…" in w1, and events 21/22 are the
  teleports out of the entry area.

## Game state machine (`[0x363A]` → overlay)

This came out of the work and helps when tracing events: 0–2 WINIT, 4 WBASE,
5/6/0x17/0x19 WMAZE, 7/0x18 WBASE, 8 WINIT, 0xA/0xB/0xE WMELE (combat),
0xC WPOPS, 0xD WMEXE, 0xF/0x15 WTREA, 0x10 WPCMK, 0x11/0x16 WPCVW, 0x12 WMNPC,
0x13/0x14 WDOPT. The table is at WROOT image 0x1417.

## Suggested next steps

1. Name feature IDs 1, 2 and 5 by matching view codes 5/6/0xE against the
   MAZEDATA graphic indices.
2. Finish opcode 0x19 (stat effects) and identify the six party-effect slots at
   0x4EC8 (light, levitate, …). Then the blob is fully named.
3. Find where system message IDs < 10000 (0x7E5 locked, 0x7E6, 0x805
   push-back) are stored.
4. Extend the renderer to overlay events, lairs and the special bits. The
   dump script already decodes them all.
