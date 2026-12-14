# Character Roster Editor (WinForms, .NET Framework 4.8)

A WinForms editor for `PCFILE.DBS` character rosters.

- Solution path: `apps/character_roster_editor/CharacterRosterEditor.sln`
- Target framework: `.NET Framework 4.8`
- UI: light theme, roster grid + tabbed detail editor

## Features

### Roster

- Open and save Wizardry 6 `PCFILE.DBS` files.
- Lists every slot declared in the file header.
- **Delete** clears the selected slot to an all-zero empty record.
- **Duplicate** copies the selected character (every byte, known and unknown) into the first empty slot.
- **Move Up / Move Down** swap the selected character with its neighbour. The editor warns once per
  session, because saved games may refer to party members by slot number.
- **Import... / Export...** read and write a single character as a raw record file (`*.w6char`,
  `0x1B0` bytes). Import replaces the selected slot.
- Empty slots (blank name) are read-only; fill them with Duplicate or Import, since an all-zero record is
  probably not a valid character.

### Detail tabs

- **Core**: name (max 8 printable ASCII characters), age in years (stored as days; existing day
  counts are kept unless the years value changes), level, rank, HP / stamina current and max,
  load current and max (tenths), race / gender / class, inventory page counts, the 8 primary stats, and a
  portrait preview with `<` / `>` to cycle the portrait index (`0x19C`, 0..41).
- **Spell Points**: current / max for Fire, Water, Air, Earth, Mental, Magic.
- **Skills**: the 24 confirmed skills from the 30-byte skill block.
- **Inventory**: 20 entries (`item id`, `load`, bytes `+0x04..+0x07`). When `SCENARIO.DBS` is found
  next to the roster (or in `gamedata/`, the parent folder, or the parent's `gamedata/`), item names
  and stats are shown, **Pick Item...** chooses an item by name, and changing an item id fills in its
  load from the item's weight. If the weight is unknown (item not in `SCENARIO.DBS`, or no
  `SCENARIO.DBS` loaded), the load is left as it was and its cell is highlighted for review. **Recalculate Load & Page Counts** sets each page count to
  the index of the last occupied slot on that page + 1, and sets current load to the sum of the entries'
  load. Stack quantities are not applied, because the game's stackable-type table is not decoded.
- **Known Spells**: a checklist of spells 0..81 with names, kept in sync with the raw 12-byte hex
  bitset. Invalid hex is highlighted and never partially applied.
- **Raw Bytes**: hex editor for every undecoded record region (`0x00C`, `0x0E0`, the six skill-block
  holes, `0x152`, `0x194`, `0x1A0`, `0x1AB`, `0x1AE`), for reverse-engineering experiments.

### Data safety

- Unknown bytes are preserved: each record keeps its raw bytes and only mapped fields are written back.
- The name field is rewritten only when the name is actually changed, so unusual bytes in the name area
  (bytes after the terminator, non-ASCII bytes) survive a save.
- The header slot count, any trailing bytes after the last record, and a partial record in a truncated
  file are written back unchanged. Opening a truncated file shows a warning.
- Files whose header record size is smaller than `0x1B0`, or whose first-record offset lies outside the
  file, are rejected with an error message instead of crashing.
- Grid cells reject out-of-range or non-numeric values (for example `300` in a byte column) instead of
  silently storing 0.
- Saving writes to a uniquely named hidden temporary file in the same folder and then replaces the
  target, keeping the previous version as `PCFILE.DBS.bak`. The folder must allow creating files. A failed save leaves the original file untouched and reports the error.
- Before saving, active characters are checked for implausible values (current above max for
  HP / stamina / load / spell points, unknown race / gender / class ids, items hidden beyond the page
  counts, known-spell bits above 81, invalid names). Only problems that were not already in the file
  when it was opened are reported, so values the game wrote itself (for example an over-encumbered
  character) do not trigger the prompt on every save. A problem that was present at load stays
  unreported even if the value is edited further. The user can save anyway.
- Unknown race / gender / class ids are shown as `Unknown (id)` for that character only.

## File Format Coverage

Offsets follow `file_format_docs/PCFILE_DBS.md`:

- Header fields at `0x00`, `0x02`, `0x04`
- Record size `0x01B0`
- Name at `0x000`, age days at `0x008`
- HP / stamina at `0x018..0x01F`, load at `0x020..0x023`, rank / level at `0x024..0x027`
- Spell points at `0x028..0x03F`
- Inventory at `0x040..0x0DF`
- Stats at `0x12C..0x133`, skills block at `0x134..0x151`
- Known spell bitset at `0x188..0x193`
- Portrait index at `0x19C`, race / gender / class at `0x19D..0x19F`
- Late bytes `0x1A9`, `0x1AA` (used as portrait fallbacks), inventory page counts at `0x1AC`, `0x1AD`

Race and class ids use the tables in `PCFILE_DBS.md` (for example 6 = Bard, 9 = Bishop, 10 = Lord,
11 = Samurai). Race ids 11..13 are unused and display as `Unknown`.

### Portrait preview

The preview decodes `WPORT1.EGA`, `WPORT2.EGA` and `WPORT3.EGA` (14 frames each) and maps the
portrait index as `file = index / 14`, `frame = index % 14`. If `0x19C` is out of range, `0x1A9` /
`0x1AA` are tried as fallbacks.

Open question: `PCFILE_DBS.md` says the game's portrait loader opens only `WPORT1.*` and divides the
index by 14 to choose a "file/page". It is still unconfirmed whether that page means separate
`WPORT2/3` files, as the editor assumes.

## Build and Test (Windows)

Open `apps/character_roster_editor/CharacterRosterEditor.sln` in Visual Studio 2019/2022 with the
.NET Framework 4.8 targeting pack installed, then build and run. From the command line:

```powershell
dotnet build apps\character_roster_editor\CharacterRosterEditor.sln
dotnet test apps\character_roster_editor\CharacterRosterEditor.sln --no-restore
```
