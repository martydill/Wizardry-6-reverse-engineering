# The maze view renderer (WMAZE 0x903B)

How Wizardry 6 draws its first-person view, worked out by disassembling the
WMAZE overlay and EGA.DRV and checked against the running game. The map editor's
3D view (`apps/map_editor/MapEditor/MazeView.cs`, `MazeAssets.cs`) is a direct
port of what is described here.

## Verification

* **Draw lists.** `scratch/render_ref/gen_oracle.py` runs the game's own routine
  (WMAZE 0x903B with WROOT, from a memory snapshot of the running game) in the
  Unicorn emulator for every cell of every block of maps 0–13 and all four
  facings: 43,008 views. The C# port produces the same sequence of driver calls
  with the same arguments for **all 43,008**
  (`RealDataCheck <game> --view-oracle oracle.txt`).
* **Pixels.** The C# rasterizer (`RealDataCheck <game> --render ...`) was compared
  with nine screenshots of the real game in DOSBox (`scratch/render_ref/capture_view.py`)
  on maps 0, 2, 5, 8, 9, 10, 12 and 13, covering doors, a portcullis, sconces, stairs,
  the animated water floor and the outdoor map. Eight match with **0 differing pixels**
  of 19,712. The ninth differs in 6 pixels of one row, where the game was redrawing
  the animated floor while the screenshot was taken; that row matches the other
  animation frame.

## Addresses

Runtime segments in the snapshot used: WROOT code CS = 0x01A2, with overlays loaded
at CS:0x4572. DGROUP is DS = SS = 0x117A. Overlay call targets are WROOT CS offsets:
WROOT file offset − 0x200.

| Address | Meaning |
|---|---|
| DS:0x4F9A | facing (0 = +row, 1 = +col, 2 = −row, 3 = −col; +1 = turn right) |
| DS:0x4F9C / 0x4F9E / 0x4FA0 | party block / local row / local col |
| DS:0x4FA2 / 0x4FA4 | party world row / world col |
| DS:0x4FA6 | last block found by the block search (reset to 0 at the start of a view) |
| DS:0x4FAA | pointer to the current map's chunk A (walls, features, special bits) |
| DS:0x363C | current map number. Maps 10 and 12 are outdoors: off-map cells are open sky, not walls |
| DS:0x3646 | two-step animation counter (0/1), toggled by the idle loop |
| DS:0x363E | extra state used with wall type 3 at depth 0 (0 in normal play) |
| DS:0x5040 | current depth d (0 = the party's own cell … 3) |
| DS:0x521A / 0x521C | square parity: (wcol + wrow + facing) mod 2, and the same + d |
| DS:0x521E | depth limit (4, lowered when something blocks the view) |
| DS:0x50D0 | queue of 30 deferred draws, 11 bytes each |

Driver thunks in WROOT: **0x36AC** draws a MAZEDATA display record (EGA.DRV 0x0B93),
**0x3670** draws a picture (EGA.DRV 0x1D94), **0x3694** clears the shadow buffer,
**0x36A0** copies it to the screen.

## Algorithm

`0x98CB` = `0x903B` (build) + `0x36A0` (present).

1. Clear the view. If the party's cell has special bit A set on maps 0, 4 or 5, draw
   only the status icons and stop (a dark cell).
2. Set the per-depth "draw this" flags for the centre cell, the left and right cells
   (near and far parts) and the left/right openings (seven 4-byte arrays at 0x5072…0x50A2).
   Clear the per-cell modifier arrays (0x5042, 0x504E, 0x5066, 0x50AA, 0x50B6) and the queue.
3. Step one cell back (0x7D0B with forward −1).
4. For d = 0 while d < limit (4): step one cell forward, then classify:
   * centre (`0x7D8C`, side 0): what is on the far edge of the cell ahead.
   * left and right side walls of that cell (`0x8175`, `0x8332`).
   * the cells to the left and right (`0x7D8C`, side −1 and +1).

   Off-map cells read as wall type 2, or as open (0) on the outdoor maps.
   Then draw, in this order: centre cell (`0x85D0`), left wall (`0x8B18`), right wall
   (`0x8B18`), left opening (`0x8D07`), left cell near/far parts (`0x85D0` ×2), right
   cell near/far (`0x85D0` ×2), right opening (`0x8D07`). Small helpers
   (`0x8DF6`, `0x8E59`, `0x8E8A`, `0x8EBB`, `0x8EE8`, `0x8F1A`, `0x8F4C`) switch off
   the flags for parts hidden behind a wall. A blocked centre lowers the limit to d + 3.
5. Replay the queue from the deepest depth to depth 0. At each depth it draws the
   queued wall decorations first, then the queued pictures.
6. Draw the six status icons (`0x8F79`, records 0x15A–0x169).

### Cell classification (0x7D8C, 0x8175, 0x8332)

The wall value comes from the edge in the facing direction (or to the left/right for
the side walls). +row and +col edges are stored in the cell (planes A at 0x060 and B
at 0x120). −row and −col edges are read from the neighbour (`0x7C41`, `0x7CA6`).
Neighbours are found with the block search `0x7B1B`: the hint block, then the last
found block, then the other blocks in a cycle.

A feature (4 bits at 0x1F8) replaces the wall type when it faces the party (feature
facing at 0x378). For the side walls the facing is rotated by ±1.

| feature | type | | feature | type |
|---|---|---|---|---|
| 1 stairs up | 5 | | 8 shackles | 7 |
| 2 stairs down | 6 | | 9–12 niches | 0xA–0xD |
| 3 sconce | 8 (picture, slot 1) | | 5 button | 0xE (centre only) |
| 4 fountain | 9 (picture, slot 2) | | 6 pressure plate | flag 0x50B6: record 0x159 on the floor one cell ahead |
| 7 portcullis | 4 | | 13 water / 14 pit / 15 ceiling hole | flags: animated floor (0x504E) / no floor (0x50AA) / no ceiling (0x5042) |

Wall types 0–3 come from the wall planes (0 open, 1 doorway, 2 wall, 3 door). Special
bits A (0x43A) and B (0x49A) act per map: dark cells, open sky, hidden floors and
ceilings. Map 12's outdoor blocks 0–8 are special too. See `MazeViewBuilder.Front`.

### Display record lists

Each draw helper takes a list of display record numbers for depth 0 and adds d.
For example, the centre cell at depth d uses records `0x7A+d` (ceiling), `0+d` (far wall),
`0x5B+d` (doorway), and so on. On odd squares the record is drawn mirrored into the
position of its partner (the second number of each pair). The full argument lists are in
`MazeView.cs` (`CentreCell`, `LeftWall`, `RightWall`, `LeftCellNear` …).

### Pictures

The maze uses fixed picture slots loaded once by WINIT: slot 0 = MON03, 1 = MON01
(sconce), 2 = MON02 (fountain, portcullis, doors), 3 = MON07, 7 = MON04, 8 = MON05,
9 = MON06. The view itself uses only slots 1 (MON01: sconces) and 2 (MON02: fountains,
portcullises and doorway frames). Each slot also holds SCENARIO.DBS type-8 record *n* (314 bytes) for MON*n*.PIC.
Its byte at offset `6 + 2·frame` is added to the picture's x and its byte at
`0x39 + frame` to its y when the picture is queued. Frames are 1-based. Pictures are
clipped to the column range given with them (0x48–0xF8 for the centre, the per-depth
tables at DS:0x42 / DS:0x4A for the sides). Colour 15 is transparent.

Per-depth constants (WROOT DGROUP): left clip DS:0x42 = {0, 104, 128, 144}, right clip
DS:0x4A = {0, 216, 192, 176}, picture x per depth and side DS:0x52 =
{0,0,0}, {−64,0,64}, {−32,0,32}, {−16,0,16}.

### Drawing

EGA.DRV keeps a 320×200 shadow buffer in four planes of 0x2000 bytes (40 bytes a row).
See `file_format_docs/MAZEDATA_EGA.md` for the display record draw (copy or OR,
plain or mirrored). The colours are the game's EGA palette (`MazeAssets.Palette`).

## Tools (scratch/render_ref)

| Script | Purpose |
|---|---|
| `disasm_overlay.py`, `disasm_rd.py`, `fold_push.py` | Disassemble an overlay. `disasm_rd.py` follows branches and decodes switch tables; `fold_push.py` folds `mov ax,X; push ax` into `pushv X`. |
| `emu_view.py` | Run 0x903B in Unicorn from a DOSBox memory snapshot and log the driver calls. |
| `gen_oracle.py` | Draw lists for every cell and facing of every map (input to `--view-oracle`). |
| `shadow_render.py` | Python version of the EGA.DRV draws and PIC decoding. |
| `capture_view.py`, `make_savegame.py` | Screenshot the real game at chosen positions in DOSBox. It writes a save game, resumes it and presses Enter at the manual-word prompt. |
| `mazedata_sheet.py` | Contact sheet of the MAZEDATA tiles. |

A snapshot is taken with `dosbox-debug`: break into the debugger while the maze is
shown and run `MEMDUMPBIN 0:0 100000`.
