# Status review and next steps (December 2026)

Review of the repo as of commit `eabc8ac`, checked against the shipped game data
(162 files). Tests: 100 passed, 2 skipped.

## Where things stand

| Area | Files | State |
|---|---|---|
| Full-screen images | TITLEPAG/GRAVEYRD/DRAGONSC `.EGA` | Solved, documented (`file_format_docs/FULLSCREEN_EGA.md`) |
| Portraits | `WPORT*.EGA` | Solved, editor exists |
| Monster sprites | `MON*.PIC` | Solved, editor exists |
| Fonts | `WFONT*.EGA` | Solved |
| Sounds | `SOUND*.SND` (+ opcode-9 params) | Solved, playback params partly labelled |
| Messages | `MSG.DBS` / `MSG.HDR` / `MISC.HDR` | Huffman + index solved; control/token expansion stage not replicated |
| Roster | `PCFILE.DBS` | Mostly mapped, editor exists; about 15 unknown ranges remain (`0x0E0` +0x4C, `0x152` +0x36, ...) |
| Map geometry | `NEWGAME.DBS` | Walls, origins and features decoded; most of chunk B and three chunk A gaps unknown |
| Wall textures | `MAZEDATA.EGA` | Atlas decoded |
| 3D view rendering | `WMAZE.OVR` + `EGA.DRV` | Long-running and not finished: staged emulation, blocked on shadow/present (`0x36A0`) |
| Items / monsters | `SCENARIO.DBS` | Names and some fields; sections found by **heuristic scans** |
| Game logic | `WMELE`, `WMEXE`, `WMNPC`, `WTREA`, `WPOPS`, `WDOPT` overlays | Essentially untouched |
| `bane/game/*` | combat, magic, character | Written from general Wizardry knowledge, not from disassembly |

Most effort since March has gone into the 3D renderer: `docs/mazedata_3d_mapping.md`
is 3,900 lines, plus `render_pipeline_stage_map.md` and `render_call_graph.md`.

## Key finding: SCENARIO.DBS has a known record layout

The renderer work already found that `WROOT:0x0882` is a generic "read record N of type T"
accessor, with record sizes from `MASTER.HDR` and base offsets from `DISK.HDR` (see
`mazedata_3d_mapping.md`, section "WINIT Bootstrap"). That finding was never applied to
SCENARIO.DBS as a whole. Every region divides into whole records:

| Type | Size | Base | Count | Content |
|---:|---:|---|---:|---|
| 0 | 64 | `0x00000` | 14 | XP tables, one per class (16 × u32: 1000, 2000, 4000…) |
| 1 | 74 | `0x00380` | 500 | Items |
| 2 | 1346 | `0x09408` | 16 | Map chunk A (**byte-identical to NEWGAME.DBS**) |
| 3 | 1740 | `0x0E828` | 16 | Map chunk B (**byte-identical to NEWGAME.DBS**) |
| 4 | 222 | `0x154E8` | 250 | Monsters |
| 5 | 142 | `0x22DB4` | 32 | Named NPCs/special entities ("CAPTAIN MATEY", "QUEEQUEG", "COSMIC FORGE") |
| 6 | 32 | `0x23F74` | 400 | Not identified. Values like `0x2E22` fall in the MSG.DBS message ID range, so maybe events or scripts |
| 7 | 40 | `0x27174` | 200 | Not identified. Repeating (item ID u16, 1, 0, 2, `0x64`) groups look like loot/treasure tables |
| 8 | 314 | `0x290B4` | 64 | Per-type graphic metadata (already used by the renderer) |
| 9 | 12 | `0x2DF34` | 64 | Sound playback params (already used by the sound player) |

`MASTER.HDR` lists 10 more sizes (14, 500, 16, 16, 250, 32, 400, 200, 64, 64) that have no
SCENARIO.DBS base. They probably describe save or roster structures.

Also: `SCENARIO.HDR` (414 bytes = `0x19E`) matches the NEWGAME header except for 9 bytes.

Check it yourself with `scratch/verify_scenario_dbs_record_layout.py <gamedata>`.

### Consequence: some scenario docs are wrong

`0x9408`–`0x154E8` is map data, not a "graphic section", so these docs draw conclusions
from map bytes:

- `SPELL_SYSTEM_DECODED.md` and `SCENARIO_DBS_CLASS_CORRELATION.md`: the "class ability
  flags table" at `0xA0B3` is map 2, chunk A offset `+0x227`. The row-to-class fit
  was a coincidence. Game rules disagree with it too: Monks learn Psionic spells, and
  Rangers learn Alchemist spells.
- `SCENARIO_DBS_FINDINGS.md`, `SCENARIO_DBS_GRAPHIC_SECTION.md`, `RACE_DATA_ANALYSIS.md`:
  their race/class tables at `0x9409`/`0x9508` are also map bytes.
- `loaders/scenario_viewer.py` labels `0x9409` as a graphics section.

Mark these docs as superseded, or delete them.

## Suggested next areas, in priority order

### 1. Replace heuristic SCENARIO.DBS parsing with the record directory (small, high value)
- Read `MASTER.HDR` and `DISK.HDR` in `bane/data/scenario_parser.py`. Drop
  `_detect_item_section`, `_detect_monster_section` and the "offset not found" stubs.
- Add `file_format_docs/SCENARIO_DBS.md`, `MASTER_HDR.md` and `DISK_HDR.md`.
- The roster editor's "open scenario.dbs" button was removed because it didn't work. It
  should work once records are addressed directly.

### 2. Decode record types 5, 6 and 7 (NPCs, events, loot)
- These are small, fixed-size and full of readable values, so they are easy to crack.
- Find the overlay that reads each type: search the overlays for `0x0882` calls with
  opcode 5, 6 or 7, the same way `WINIT:0x47F5` was found for opcode 9. Expect
  `WMNPC` for type 5 and `WTREA` for type 7.
- Type 6 may be the event/script layer, the biggest missing piece for understanding
  game logic. Cross-check against map chunk B.

### 3. Finish the item (74 B) and monster (222 B) record fields
- Diff records of known items and monsters against published stats (manual and
  community spoiler sites).
- Then confirm field use from the code: equip checks in `WPCVW`, combat use in `WMELE`
  and `WMEXE`.
- The real class/race restriction bitmasks are probably in the item records, not
  at `0xA0B3`.

### 4. Map chunk B and the chunk A gaps
- Chunk B is now known to be per-map static data shared by SCENARIO and NEWGAME. Make
  a saved game, then diff SAVEGAME against NEWGAME to separate runtime state (doors
  opened, items taken, encounters cleared) from static data.
- Link chunk B fields to type 6/7 indices: per-square events and treasure.

### 5. Stop and re-scope the 3D renderer
- It has had the most effort for the least progress. Direct `36AC` output still lands
  outside the viewport.
- Option A: time-box one more push on `0x36A0`/`EGA.DRV:0x08B3`.
- Option B: capture reference frames from DOSBox (debugger build: memory dump of the
  shadow buffer at `0x36A0` entry/exit) and match against them, instead of reasoning
  statically.
- A good-enough tile renderer (walls + features from the decoded map) would unblock
  gameplay work without full parity.

### 6. Load overlays as proper binaries
- All overlays share a header (`F2 00 72 45 …`; base `0x4572` is noted in
  `mazedata_3d_mapping.md`). Write a loader for Ghidra or another disassembler that
  applies that base and resolves calls into WROOT. Then name the shared WROOT services
  (`0x0882` DB read, `0x075B` message, file I/O) once.
- Analysis gets much faster after that, especially for the game-logic overlays nobody
  has opened yet.

### 7. Smaller items
- `MSG.DBS` control/token expansion: substitution of names, numbers and items.
- `PCFILE.DBS` unknown ranges: diff the same character before and after a level-up,
  buying an item, getting a status condition, and so on.
- Rebuild `bane/game/combat.py` and `bane/game/magic.py` from `WMELE`/`WMEXE` once item
  and monster fields are known. Until then, label them non-authoritative.
- Housekeeping: `docs/` has 8 overlapping wall-encoding docs (`WALL_ENCODING_*`,
  `WALL_SYSTEM_COMPLETE`). Keep `file_format_docs/MAP_NEWGAME_DBS.md` as the canonical
  doc and archive the rest.

## Method note

The rejected docs all came from statistical pattern matching ("11 unique values = 11
races"). Results traced through code, such as the WINIT/WROOT table loads, held up. Before
calling a data finding decoded, require one of these:
- a code reference that reads the field, or
- a round-trip edit tested in-game.
