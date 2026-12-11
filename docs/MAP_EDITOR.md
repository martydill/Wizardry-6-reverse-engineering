# Map Editor

Path: `apps/map_editor/MapEditor.sln`

A WinForms editor for the Wizardry 6 world maps. It loads the 16 map records
from `NEWGAME.DBS`, `SAVEGAME.DBS` or `SCENARIO.DBS`, edits every decoded field,
and writes them back in the game's own layout. The format it implements is
documented in
[file_format_docs/MAP_NEWGAME_DBS.md](../file_format_docs/MAP_NEWGAME_DBS.md);
the code addresses behind each field are in
[MAP_DECODING_2026-12.md](MAP_DECODING_2026-12.md).

## Supported files

| File | Detected by | What is editable |
|---|---|---|
| `NEWGAME.DBS` | size 0xC2C0 | header (flags, NPC states, paths, config), 16 maps, party blob |
| `SAVEGAME.DBS` | 0xC2C0 + n × 0x1B0 | same; the trailing character records are kept unchanged |
| `SCENARIO.DBS` | name, or size ≥ 0x154E8 | the scenario's pristine copy of the 16 maps: chunk A records (DISK.HDR type 2, 0x542 bytes each) at 0x9408 and chunk B records (type 3, 0x6CC each) at 0xE828 |

Name lookups are optional. When the opened file's folder (or one chosen with
*File > Load Names From Game Folder*) holds `SCENARIO.DBS`, `MASTER.HDR` and
`DISK.HDR`, item, monster, NPC and treasure IDs are shown by name. With
`MSG.DBS`, `MSG.HDR` and `MISC.HDR` message IDs are shown as text (one record per
ID, like WROOT 0x677). The `...` buttons next to those fields open a searchable
picker.

## Fields covered

Every field of the map record is editable:

- **Walls**: plane A (+row edge) and plane B (+col edge), values 0 open,
  1 doorway, 2 wall, 3 door. The -row and -col sides of a cell are written to
  the world neighbour that stores them, in this or another block, as the game
  reads them (WMAZE 0x7A37). Sides with no neighbouring block show the value the
  game assumes (solid, or open on maps 10 and 12).
- **Blocks**: world origin (col,row), per-block encounter table selection (two
  4-bit table indices and the % chance of the first), five 3-bit lair seeds.
- **Features** (4-bit) and **feature facing** (2-bit) per cell, with the
  wall-mounted/floor/ceiling distinction drawn on the map.
- **Special bits A and B**, labelled with their per-map meaning (pit, chute,
  water, rock, ceiling marker).
- **Random encounter tables**: 8 tables × 4 rows × 3 tiers of monster IDs.
- **Event table**: all 144 entries (cell, opcode, run-once flag, w0, w1, w2,
  param). The 20 decoded opcodes each get a form with one control per known
  bit field (targets, completion modes, lock and secret states per direction,
  trap types, fountain effect bits, and so on). Unlisted bits stay editable
  through named "w2 bits n-m" fields and the raw words.
- **Header** (NEWGAME/SAVEGAME): the 80 persistent event flags of each map
  (annotated with the events that use each flag), the 64 global flags, the
  32 NPC state words, the install and runtime paths, the start-up config and
  the config bytes.
- **Party blob** (NEWGAME/SAVEGAME): position and facing, previous position,
  game clock, last-rest clock, awake time and the six party spell effects. The
  party size is shown read-only because it must match the character records in
  the file.

Derived data is shown but not stored: the lair area the game floods from the
seeds at map entry (WMAZE 0x4651), and the party start arrow.

## Using it

- Tools: Select `S`, Wall `W`, Feature `F`, Special A `A`, Special B `B`,
  Lair seed `L`, Event `E`, Party `P`. Keys `0`–`3` choose a wall value.
- Left-drag paints, right-drag erases. With the Wall and Feature tools, the side
  nearest the mouse is the one edited, and a wall-mounted feature faces that side.
- Blocks that lie close together in the world are drawn as one group with their
  true relative positions. Groups that are far apart (map 0 has the castle near
  world column 120 and a second area near column 10) are packed side by side,
  each captioned with its world origin. *View > True World Positions* draws every
  block at its real world position instead.
- Middle-drag pans, `Ctrl`+wheel zooms, `Ctrl+0` fits the map, arrow keys move the
  selected cell (crossing into neighbouring blocks).
- +row is drawn upward (row 0 of a block at the bottom), so direction 0 (+row)
  points up and is labelled "N", and direction 1 (+col) points right ("E"). This
  is the game's own geometry: the game turns right from +row to +col, and the
  3D view (below) shows the same layout as the map. *View > Row 0 at Top
  (Mirrored)* restores the older layout, which is a mirror image of what the
  party sees. The game itself never names the directions.
- *Edit*: undo/redo (whole-document snapshots, 200 deep), copy and paste the
  cells of a block, clear a map.
- *File*: import or export a single map record (`.w6map`, 0xC0E bytes, or a
  map taken from another DBS file), and copy the current map into the same slot
  of another file, for example from `NEWGAME.DBS` into `SCENARIO.DBS`.
- *Tools > Validate* (`F7`) lists overlapping live blocks, events in unplaced
  blocks or invalid cells, unknown opcodes, secret doors not on solid walls,
  a party position that does not match its block, and similar problems.

## 3D view

*View > 3D View* (`F3`) opens a first-person view of the current map, drawn the
way the game draws it: a port of the game's own view routine (WMAZE 0x903B) using
the real wall pieces from `MAZEDATA.EGA` and the sconce, fountain and portcullis
pictures from `MON01.PIC` and `MON02.PIC`. The graphics are loaded from the folder
of the open file, or from the folder of *Load Names From Game Folder*; if neither
has `MAZEDATA.EGA` the editor asks for the game folder.

- It starts at the selected cell, otherwise at the party if it is on this map.
- Arrow keys or `W` `A` `S` `D` walk and turn, `Q` and `E` step sideways. Walls
  (value 2) block; `G` toggles walking through walls. `P` pauses the two-frame
  animation (water floors, sconces).
- A magenta arrow on the map shows where the view is.
  *View > Move 3D View to Selected Cell* (`Shift+F3`) jumps there.
- Edits on the map show up in the view at once.

How the renderer works, and how it was checked against the running game (the same
draw calls for every cell and facing of every map, and identical pixels in DOSBox
screenshots), is in `docs/MAZE_RENDERER.md`.

## Save behaviour

- The whole file is kept in memory and only the map records, the header and the
  party blob are written back at their offsets. Every other byte, such as the
  character records in a save or the rest of `SCENARIO.DBS`, is preserved.
- The event table is kept in the layout the game expects: used entries grouped by
  block (order inside a block is preserved, because the game runs entries for a
  cell in table order) and the per-block first-entry index at chunk B +0x6C0
  matching. A table that already satisfies this is left byte-for-byte unchanged
  (empty slots between entries are tolerated, and an empty map keeps a first
  index of 0), so an unmodified file saves identically. Only when an edit breaks
  the grouping are the entries regrouped, with empty slots zeroed and moved to
  the end. Every shipped table is already grouped.
- The first save over an existing file keeps the original as `<name>.bak`. The
  file is written to a temporary file first and then moved into place.
- Saving warns when live blocks overlap.

## Build and test

From `apps/map_editor/`:

- `dotnet build MapEditor.sln`
- `dotnet test MapEditor.sln`

The projects target .NET Framework 4.8 with WinForms, like the other apps, so
they build on Windows. On Linux, `scratch/map_editor_check/` holds two harness
projects: `MapEditorCheck.csproj` compiles the format code and the NUnit tests
for net8.0 (`dotnet test`), and `winforms/MapEditorMono.csproj` builds the full
app against the net48 reference assemblies so it can run under Mono (with Xvfb
for screenshots). `scratch/make_synthetic_newgame.py` writes an invented
`NEWGAME.DBS` (plus, with `--names`, small name files) for smoke tests without
game data.

## Tested against the shipped game files

`scratch/map_editor_check/realdata/` is a console harness that runs the format
code over a game folder (`dotnet run -- <gamefolder> <outfolder>`). On the
shipped files:

- `NEWGAME.DBS` and `SCENARIO.DBS` both load and save back byte-identical.
- The 16 maps in `SCENARIO.DBS` equal the 16 maps in `NEWGAME.DBS`.
- Every event table already has the grouped layout; Validate reports nothing.
- The decoded events (1491 in all; maps 14 and 15 are empty) and each cell's
  walls, features and specials match `scratch/dump_map_record.py`.
- Live block counts match the format doc (map 10 has 4, maps 11 and 13 have 6).
  Unused blocks in maps 11 and 13 have stray special A/B bits, so specials do
  not make a block live.

Also there: `--view-oracle FILE` compares the 3D view's draw lists with ones
recorded from the game's own code (`scratch/render_ref/gen_oracle.py`), and
`--render OUT.ppm MAP BLOCK ROW COL FACING [ANIM]` writes one view as an image.
All 43,008 views (maps 0–13, every cell, four facings) match.

## Limits

- Edited maps have not been tried in the running game yet. The layout follows
  the format doc and keeps shipped data byte-identical on a no-op save, but
  edited maps should be tried in DOSBox. (The 3D view was checked against the
  game; see `docs/MAZE_RENDERER.md`.)
- The 3D view does not run events (spinners, teleports, stairs) and draws the
  spell status icons above the window in their "off" state; it only draws the
  176x112 maze window.
- The order in which the game walks a block's event group was inferred from the
  first-entry index and the shipped data, not traced instruction by instruction.
  The editor always keeps groups contiguous for that reason.
- Labels for features 8, 0xC and 0xD, lock states 1 vs 2, and a few event bits
  are unconfirmed (see "Remaining unknowns" in the format doc). The editor shows
  them as raw fields where their meaning is unknown.
- The header's map-flag bit order (LSB-first within each 10-byte group) follows
  the WROOT getbits convention used for every other packed field.
