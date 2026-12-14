# PIC/WPORT Pixel Editor

Path: `apps/pic_editor/PicEditor.sln`

Standalone WinForms pixel-art editor for Wizardry 6 portrait and monster art files.

## Supported inputs

- `WPORT0.EGA`, `WPORT1.EGA` (portrait sets, 14 frames each)
- Monster `*.PIC` files (animation frame decoding via `bane.data.pic_decoder`)

## Features

- Frame list/navigation
- Monster animation frame editing tools (copy/paste, duplicate, insert blank, delete)
- Pixel painting with palette indices (16-color palette)
- Zoom controls
- Undo / redo
- Keyboard shortcuts:
  - `Ctrl+O` open
  - `Ctrl+S` save
  - `Ctrl+Shift+S` save as
  - `Ctrl+Z` undo
  - `Ctrl+Y` redo
  - Left/Right arrows for frame stepping
  - `Ctrl+C` copy frame
  - `Ctrl+V` paste frame

## Save behavior

- **WPORT**: saves back to binary WPORT format (tile-planar 24×24 frames, padded to 4096 bytes).
- **PIC frame numbering**: frames are numbered from 1 as the game numbers them (frame N =
  frame record N-1). Empty records between frames load as `(empty)` placeholder slots so later
  frames keep their numbers; they are saved back as empty records. Painting one makes it a
  real frame, pasting any frame into one gives it that frame's size, and pasting an empty slot
  onto a frame empties it. Undo restores the frame's size and empty state as well as its pixels. A PIC holds at most 25 frames, and a frame at most 160 8×8 tiles.
- **PIC**: saves back to `.PIC`: a 600-byte (25-record) frame table, every tile of each
  frame marked present, RLE-encoded as literal runs in 0x1000-byte chunks. The file is larger
  than the original but decodes the same way. (`ImageFormats.SavePicEditProject` can also write
  a `<file>.picedit.json` sidecar, but the editor does not call it.)

## Run

Open in Visual Studio and run:

```powershell
msbuild apps\pic_editor\PicEditor.sln /p:Configuration=Release
```
