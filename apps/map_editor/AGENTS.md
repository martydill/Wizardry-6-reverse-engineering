# Repository Guidelines

## App Overview
This app is a Windows Forms map editor for `Wizardry 6`. It opens `NEWGAME.DBS`, `SAVEGAME.DBS` or `SCENARIO.DBS`, draws the 16 world maps block by block, edits every decoded map field (walls, features, special bits, block origins, encounter tables, lair seeds, the 144-entry event table, the header flags and the party state) and saves them back in place. Optional name data (`SCENARIO.DBS`, `MASTER.HDR`, `DISK.HDR`, `MSG.DBS`, `MSG.HDR`, `MISC.HDR`) is used to show item, monster, NPC, treasure and message names. User documentation is in `docs/MAP_EDITOR.md`; the file format is in `file_format_docs/MAP_NEWGAME_DBS.md`.

## Project Structure & Module Organization
`MapEditor.sln` contains two projects. `MapEditor/` is the WinForms application targeting `.NET Framework 4.8`. Format code has no UI dependencies: `BitPacking.cs` (LSB-first getbits/setbits), `MapRecord.cs` (one 0xC0E-byte record, edited in place), `MapEvent.cs` (structure-of-arrays event view), `EventSchema.cs` (opcode bit-field definitions and descriptions), `GameHeader.cs`, `PartyState.cs`, `MapDocument.cs` (file detection, load, save) and `GameText.cs` (names and Huffman-coded messages). UI code is `MainForm.cs`, `MainForm.Panels.cs`, `MapCanvas.cs`, `EventEditorPanel.cs` and `UiHelpers.cs`. `MapEditor.Tests/` holds NUnit coverage. Place documentation in `docs/` and ad hoc scripts in `scratch/`.

## Build, Test, and Development Commands
- `dotnet build MapEditor.sln` builds the app and tests.
- `dotnet test MapEditor.sln` runs the NUnit suite.
- `dotnet run --project MapEditor\MapEditor.csproj [path\to\NEWGAME.DBS]` launches the editor.

On Linux, `scratch/map_editor_check/` has net8.0 (tests) and Mono (full app) harness projects; see `docs/MAP_EDITOR.md`.

## Coding Style & Naming Conventions
4-space indentation, file-scoped namespaces, nullable reference types enabled, PascalCase for types and members, `_camelCase` for private fields. Keep file-format logic out of the UI classes. Every map field accessor reads and writes the record bytes directly so unknown bytes survive a save; keep it that way.

## Testing Guidelines
Use NUnit `[TestFixture]`/`[Test]` with `Method_ExpectedBehavior_WhenCondition` names. Cover offsets against the format doc, save round trips, and event-table normalisation whenever the format code changes.

## Configuration & Safety Notes
Do not commit game data files. Test with `scratch/make_synthetic_newgame.py`, which writes invented data.
