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
  the 16 maps, with the same bytes as NEWGAME.DBS but stored as 16 chunk A
  records (0x542 bytes from 0x9408) followed by 16 chunk B records (0x6CC
  bytes from 0xE828); see `file_format_docs/MAP_NEWGAME_DBS.md`.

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

## Second pass: resolving the remaining gaps

These findings are written into `file_format_docs/MAP_NEWGAME_DBS.md`. This is a
summary of what was resolved and how.

### Message parser bug: system strings were "missing"

MSG.HDR entries are ranges `(first_id, offset, count, bank)`.
`load_messages()` joins each range into a single text keyed by its first ID,
so IDs inside a range looked absent. 2021 "locked" and 2022 "you are in rock",
for example, seemed to be missing, and the trap names 5300–5315 came out as
one long string. WROOT 0x677 reads exactly one record per ID. The new
`bane.data.message_parser.load_message_records()` does the same and returns
5161 IDs instead of 718. `load_messages()` is unchanged.

### Linking IDs to SCENARIO.DBS

`loaders/scenario_names.py` reads records through MASTER.HDR and DISK.HDR. It
names items (type 1), monsters (type 4) and NPCs (type 5), and decodes
treasure records (type 7, WTREA 0x951D). The renderer and the dump script now
print names and message text.

Treasure records aren't read through the usual `0x79E` call sites in a linear
listing. WTREA lies above 64 KB in the repo frame, so its calls show up as
`call 0x1079e`. Search for both forms when looking for record readers.

### Resolved items

| Gap | Result | Code |
|---|---|---|
| Feature 1/2 "stairs?" | Confirmed stairs. They face an open edge into the cell holding the teleport (203 of 205). Labels for 4, 5, 7, A, B and E are confirmed by the events placed with them. | data correlation; WMAZE 0x5610 |
| Special A, maps 8/10/12 | Water, with 2053 "not on water". `[0x4ECA]` is the raft flag, set by an item with use code 5 on map 8. Map 12 blocks 9–11 never push back. | 0x56D1, 0x57E3, WDOPT 0x7DBE |
| Special A, map 1 | Chute in block 10 only, to block 4 or 5; death fall elsewhere. | 0x5745 |
| Special B, map 2 | Solid rock, 2022 "you are in rock". | 0x582A |
| Encounter rate | `random(1000) >= 995` per step (0.5%). | 0x7187 |
| Lair seed (0,0) | Skipped at map entry (`col+row <= 0`). | 0x4963 |
| Op 1 variants | w0 2 = chute, 3 = no-op, 4–6 = stair sound; map 99 = −1. | 0xA22D, 0xA148 |
| Op 3 bit 8 | Container: loot only via OPEN (0xD9B2). | 0xA2A2 |
| Op 9 trap types | T = 4 death fall; 1–5 unconscious/stone/dies/–/lost; ≥ 6 condition T−6. Bit 12 = Levitate protects. Avoid check corrected (`random(54) > DEX − level` means hit). | 0xAD65 |
| Op 0x19 | Fountain: 15 effect bits on HP, stamina, SP and conditions, plus a result message. | 0xC393, table at true 0xC894 |
| Party effect slots | Direction, Armorplate, Detect Secret, Enchanted Blade, Magic Screen, Levitate; the slot-0 power word is the raft flag. | WMEXE 0x9374 spell switch |
| Blob u32s | Game clock in turns; clock at the last rest check; accumulated awake time. | 0x6310, 0x7030 |
| Character conditions | Byte k at `+0x122+k`, named by messages 5250+k. Poison strength at `+0x1A4`, status at `+0x1A1`. | trap and fountain code |
| Header 0x170 | 3 start-up config bytes (WINIT 0x4A9A). 0xE8–0x147 is never addressed. | grep over all overlays |

## Suggested next steps

1. Trace the unlock paths (WDOPT 0x4F6D, WMAZE 0xCDA7) to separate lock
   states 1 and 2, and the treasure trap screen (WTREA 0x9021).
2. Name character status value 2 and the other condition bytes against the
   character viewer.
3. Check the blob and character records against a real SAVEGAME.DBS, and spot-check
   a few events (fountain, trap, chute) in DOSBox.
