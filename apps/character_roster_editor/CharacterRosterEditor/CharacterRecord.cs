using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CharacterRosterEditor;

internal sealed class CharacterRecord
{
    public const int RecordSize = 0x01B0;
    public const int MaxNameLength = 8;
    public const int InventoryEntryCount = 20;
    public const int InventoryPageSize = 10;
    public const int PortraitCount = 42;

    private const int InventoryOffset = 0x040;
    private const int InventoryEntrySize = 8;
    private const int SkillBlockOffset = 0x134;
    private const int SkillBlockLength = 30;

    // Lossless byte <-> char mapping, so names with unusual bytes survive a load/save unchanged.
    private static readonly Encoding NameEncoding = Encoding.GetEncoding(28591);

    /// <summary>
    /// Record regions whose meaning is not yet decoded (see file_format_docs/PCFILE_DBS.md).
    /// They are exposed only as raw bytes.
    /// </summary>
    public static readonly IReadOnlyList<RecordRegion> UnknownRegions = new[]
    {
        new RecordRegion(0x00C, 12, "Early words 0x00C..0x017"),
        new RecordRegion(0x0E0, 0x04C, "Middle block 0x0E0..0x12B"),
        new RecordRegion(0x13E, 1, "Skill block hole (index 10)"),
        new RecordRegion(0x145, 5, "Skill block holes (indices 17..21)"),
        new RecordRegion(0x152, 0x036, "Pre-spell block 0x152..0x187"),
        new RecordRegion(0x194, 8, "Late block 0x194..0x19B"),
        new RecordRegion(0x1A0, 9, "Late block 0x1A0..0x1A8 (0x1A5 = cached viewer byte)"),
        new RecordRegion(0x1AB, 1, "Late byte 0x1AB"),
        new RecordRegion(0x1AE, 2, "Trailing bytes 0x1AE..0x1AF"),
    };

    // Name as decoded at load time; the name bytes are rewritten only when Name changes.
    private string _loadedName = string.Empty;

    // Validation problems already present in the file when the record was loaded.
    private HashSet<string> _baselineWarningCodes = new HashSet<string>(StringComparer.Ordinal);

    public int SlotIndex { get; internal set; }

    public string Name { get; set; } = string.Empty;

    public uint AgeDays { get; set; }

    public ushort HitPointsCurrent { get; set; }

    public ushort HitPointsMax { get; set; }

    public ushort StaminaCurrent { get; set; }

    public ushort StaminaMax { get; set; }

    public ushort LoadCurrentTenths { get; set; }

    public ushort LoadMaxTenths { get; set; }

    public ushort Rank { get; set; }

    public ushort Level { get; set; }

    public ushort[] SpellPointsCurrent { get; } = new ushort[6];

    public ushort[] SpellPointsMax { get; } = new ushort[6];

    public byte RaceId { get; set; }

    public byte GenderId { get; set; }

    public byte ClassId { get; set; }

    public byte[] Stats { get; } = new byte[8];

    public byte[] Skills { get; } = new byte[30];

    public byte[] KnownSpellsBitset { get; } = new byte[12];

    public InventoryEntry[] Inventory { get; } = Enumerable.Range(0, InventoryEntryCount).Select(_ => new InventoryEntry()).ToArray();

    public byte InventoryPage1Count { get; set; }

    public byte InventoryPage2Count { get; set; }

    public byte PortraitIndex { get; set; }

    public byte PortraitFileSelector { get; set; }

    public byte PortraitFrameSelector { get; set; }

    public byte[] RawRecordBytes { get; private set; } = new byte[RecordSize];

    public bool IsActive => !string.IsNullOrWhiteSpace(Name);

    public int AgeYears => (int)(AgeDays / 365u);

    public void Clear()
    {
        Name = string.Empty;
        AgeDays = 0;
        HitPointsCurrent = 0;
        HitPointsMax = 0;
        StaminaCurrent = 0;
        StaminaMax = 0;
        LoadCurrentTenths = 0;
        LoadMaxTenths = 0;
        Rank = 0;
        Level = 0;
        RaceId = 0;
        GenderId = 0;
        ClassId = 0;
        InventoryPage1Count = 0;
        InventoryPage2Count = 0;
        PortraitIndex = 0;
        PortraitFileSelector = 0;
        PortraitFrameSelector = 0;

        Array.Clear(SpellPointsCurrent, 0, SpellPointsCurrent.Length);
        Array.Clear(SpellPointsMax, 0, SpellPointsMax.Length);
        Array.Clear(Stats, 0, Stats.Length);
        Array.Clear(Skills, 0, Skills.Length);
        Array.Clear(KnownSpellsBitset, 0, KnownSpellsBitset.Length);

        foreach (var entry in Inventory)
        {
            entry.ItemId = 0;
            entry.LoadTenths = 0;
            entry.Byte4 = 0;
            entry.Byte5 = 0;
            entry.Byte6 = 0;
            entry.Byte7 = 0;
        }

        RawRecordBytes = new byte[RecordSize];
        _loadedName = string.Empty;
        _baselineWarningCodes.Clear();
    }

    public static CharacterRecord FromBytes(int slotIndex, byte[] data)
    {
        if (data.Length < RecordSize)
        {
            throw new InvalidDataException($"Character record must be {RecordSize} bytes.");
        }

        var name = ReadName(data, 0x000, MaxNameLength);
        var record = new CharacterRecord
        {
            SlotIndex = slotIndex,
            RawRecordBytes = data.ToArray(),
            _loadedName = name,
            Name = name,
            AgeDays = BitConverter.ToUInt32(data, 0x008),
            HitPointsCurrent = BitConverter.ToUInt16(data, 0x018),
            HitPointsMax = BitConverter.ToUInt16(data, 0x01A),
            StaminaCurrent = BitConverter.ToUInt16(data, 0x01C),
            StaminaMax = BitConverter.ToUInt16(data, 0x01E),
            LoadCurrentTenths = BitConverter.ToUInt16(data, 0x020),
            LoadMaxTenths = BitConverter.ToUInt16(data, 0x022),
            Rank = BitConverter.ToUInt16(data, 0x024),
            Level = BitConverter.ToUInt16(data, 0x026),
            RaceId = data[0x19D],
            GenderId = data[0x19E],
            ClassId = data[0x19F],
        };

        Buffer.BlockCopy(data, 0x12C, record.Stats, 0, 8);
        Buffer.BlockCopy(data, 0x134, record.Skills, 0, 30);
        Buffer.BlockCopy(data, 0x188, record.KnownSpellsBitset, 0, 12);
        record.PortraitIndex = data[0x19C];
        record.InventoryPage1Count = data[0x1AC];
        record.InventoryPage2Count = data[0x1AD];
        record.PortraitFileSelector = data[0x1A9];
        record.PortraitFrameSelector = data[0x1AA];

        for (var i = 0; i < 6; i++)
        {
            var schoolOffset = 0x028 + (i * 4);
            record.SpellPointsCurrent[i] = BitConverter.ToUInt16(data, schoolOffset);
            record.SpellPointsMax[i] = BitConverter.ToUInt16(data, schoolOffset + 2);
        }

        for (var i = 0; i < InventoryEntryCount; i++)
        {
            var offset = InventoryOffset + (i * InventoryEntrySize);
            var entry = record.Inventory[i];
            entry.ItemId = BitConverter.ToUInt16(data, offset);
            entry.LoadTenths = BitConverter.ToUInt16(data, offset + 2);
            entry.Byte4 = data[offset + 4];
            entry.Byte5 = data[offset + 5];
            entry.Byte6 = data[offset + 6];
            entry.Byte7 = data[offset + 7];
        }

        record._baselineWarningCodes = new HashSet<string>(record.CollectWarnings().Select(warning => warning.Code), StringComparer.Ordinal);
        return record;
    }

    public byte[] ToBytes(int targetRecordSize)
    {
        var result = RawRecordBytes.ToArray();
        if (result.Length < targetRecordSize)
        {
            Array.Resize(ref result, targetRecordSize);
        }

        if (!string.Equals(Name ?? string.Empty, _loadedName, StringComparison.Ordinal))
        {
            WriteName(result, 0x000, MaxNameLength, Name ?? string.Empty);
        }

        WriteUInt32(result, 0x008, AgeDays);
        WriteUInt16(result, 0x018, HitPointsCurrent);
        WriteUInt16(result, 0x01A, HitPointsMax);
        WriteUInt16(result, 0x01C, StaminaCurrent);
        WriteUInt16(result, 0x01E, StaminaMax);
        WriteUInt16(result, 0x020, LoadCurrentTenths);
        WriteUInt16(result, 0x022, LoadMaxTenths);
        WriteUInt16(result, 0x024, Rank);
        WriteUInt16(result, 0x026, Level);
        result[0x19C] = PortraitIndex;
        result[0x1AC] = InventoryPage1Count;
        result[0x1AD] = InventoryPage2Count;
        result[0x1A9] = PortraitFileSelector;
        result[0x1AA] = PortraitFrameSelector;

        result[0x19D] = RaceId;
        result[0x19E] = GenderId;
        result[0x19F] = ClassId;

        Buffer.BlockCopy(Stats, 0, result, 0x12C, 8);
        Buffer.BlockCopy(Skills, 0, result, 0x134, 30);
        Buffer.BlockCopy(KnownSpellsBitset, 0, result, 0x188, 12);

        for (var i = 0; i < 6; i++)
        {
            var schoolOffset = 0x028 + (i * 4);
            WriteUInt16(result, schoolOffset, SpellPointsCurrent[i]);
            WriteUInt16(result, schoolOffset + 2, SpellPointsMax[i]);
        }

        for (var i = 0; i < InventoryEntryCount; i++)
        {
            var offset = InventoryOffset + (i * InventoryEntrySize);
            var entry = Inventory[i];
            WriteUInt16(result, offset, entry.ItemId);
            WriteUInt16(result, offset + 2, entry.LoadTenths);
            result[offset + 4] = entry.Byte4;
            result[offset + 5] = entry.Byte5;
            result[offset + 6] = entry.Byte6;
            result[offset + 7] = entry.Byte7;
        }

        return result;
    }

    /// <summary>Creates an independent copy of this record (all known and unknown bytes) for another slot.</summary>
    public CharacterRecord CloneToSlot(int slotIndex)
    {
        return FromBytes(slotIndex, ToBytes(Math.Max(RawRecordBytes.Length, RecordSize)));
    }

    public bool IsSpellKnown(int spellId)
    {
        if (spellId < 0 || spellId >= KnownSpellsBitset.Length * 8)
        {
            return false;
        }

        return (KnownSpellsBitset[spellId >> 3] & (1 << (spellId & 7))) != 0;
    }

    public void SetSpellKnown(int spellId, bool known)
    {
        if (spellId < 0 || spellId >= KnownSpellsBitset.Length * 8)
        {
            throw new ArgumentOutOfRangeException(nameof(spellId));
        }

        var mask = (byte)(1 << (spellId & 7));
        if (known)
        {
            KnownSpellsBitset[spellId >> 3] |= mask;
        }
        else
        {
            KnownSpellsBitset[spellId >> 3] &= (byte)~mask;
        }
    }

    /// <summary>
    /// Sets each inventory page count to (index of last occupied slot on that page + 1), so every
    /// item on the page is visible to the game's viewer.
    /// </summary>
    public void RecalculateInventoryPageCounts()
    {
        InventoryPage1Count = (byte)CountVisibleSlots(0);
        InventoryPage2Count = (byte)CountVisibleSlots(InventoryPageSize);
    }

    /// <summary>
    /// Sum of the per-entry load contributions in tenths. Stack quantities are not applied because
    /// the game's stackable-type table is not decoded yet.
    /// </summary>
    public int ComputeInventoryLoadTenths()
    {
        return Inventory.Where(entry => entry.ItemId != 0).Sum(entry => (int)entry.LoadTenths);
    }

    public byte[] ReadBytes(int offset, int length)
    {
        var current = ToBytes(Math.Max(RawRecordBytes.Length, RecordSize));
        var result = new byte[length];
        Buffer.BlockCopy(current, offset, result, 0, length);
        return result;
    }

    /// <summary>Writes bytes into one of the <see cref="UnknownRegions"/>. Mapped fields cannot be written this way.</summary>
    public void WriteUnknownBytes(int offset, byte[] bytes)
    {
        if (bytes == null)
        {
            throw new ArgumentNullException(nameof(bytes));
        }

        var inside = UnknownRegions.Any(region => offset >= region.Offset && offset + bytes.Length <= region.Offset + region.Length);
        if (!inside)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), $"Range 0x{offset:X3}+{bytes.Length} is not inside an unknown region.");
        }

        if (offset >= SkillBlockOffset && offset + bytes.Length <= SkillBlockOffset + SkillBlockLength)
        {
            Buffer.BlockCopy(bytes, 0, Skills, offset - SkillBlockOffset, bytes.Length);
        }
        else
        {
            Buffer.BlockCopy(bytes, 0, RawRecordBytes, offset, bytes.Length);
        }
    }

    /// <summary>Plausibility checks for an active character. Returns human-readable warnings.</summary>
    public IReadOnlyList<string> GetValidationWarnings()
    {
        return CollectWarnings().Select(warning => warning.Message).ToList();
    }

    /// <summary>
    /// Warnings for problems that were not already present when the record was loaded. Values the
    /// game itself wrote (for example an over-encumbered character) are not reported on every save.
    /// </summary>
    public IReadOnlyList<string> GetNewValidationWarnings()
    {
        return CollectWarnings()
            .Where(warning => !_baselineWarningCodes.Contains(warning.Code))
            .Select(warning => warning.Message)
            .ToList();
    }

    private List<(string Code, string Message)> CollectWarnings()
    {
        var warnings = new List<(string Code, string Message)>();
        if (!IsActive)
        {
            return warnings;
        }

        var name = Name ?? string.Empty;
        if (name.Length > MaxNameLength)
        {
            warnings.Add(("name-length", $"Name is longer than {MaxNameLength} characters and will be truncated."));
        }

        if (name.Any(c => !IsValidNameCharacter(c)))
        {
            warnings.Add(("name-chars", "Name contains characters outside printable ASCII."));
        }

        if (HitPointsCurrent > HitPointsMax)
        {
            warnings.Add(("hp", $"HP current ({HitPointsCurrent}) is above HP max ({HitPointsMax})."));
        }

        if (StaminaCurrent > StaminaMax)
        {
            warnings.Add(("stamina", $"Stamina current ({StaminaCurrent}) is above stamina max ({StaminaMax})."));
        }

        if (LoadCurrentTenths > LoadMaxTenths)
        {
            warnings.Add(("load", $"Current load ({LoadCurrentTenths / 10.0:0.0}) is above max load ({LoadMaxTenths / 10.0:0.0})."));
        }

        for (var i = 0; i < SpellPointsCurrent.Length; i++)
        {
            if (SpellPointsCurrent[i] > SpellPointsMax[i])
            {
                warnings.Add(("sp-" + i, $"{SpellCatalog.SchoolNames[i]} spell points current ({SpellPointsCurrent[i]}) is above max ({SpellPointsMax[i]})."));
            }
        }

        if (!LookupTables.Races.ContainsKey(RaceId))
        {
            warnings.Add(("race", $"Race id {RaceId} is not a known race."));
        }

        if (!LookupTables.Genders.ContainsKey(GenderId))
        {
            warnings.Add(("gender", $"Gender id {GenderId} is not 0 (male) or 1 (female)."));
        }

        if (!LookupTables.Classes.ContainsKey(ClassId))
        {
            warnings.Add(("class", $"Class id {ClassId} is not a known class."));
        }

        if (InventoryPage1Count > InventoryPageSize || InventoryPage2Count > InventoryPageSize)
        {
            warnings.Add(("page-overflow", $"Inventory page counts ({InventoryPage1Count}, {InventoryPage2Count}) exceed {InventoryPageSize} slots per page."));
        }

        if (InventoryPage1Count < CountVisibleSlots(0) || InventoryPage2Count < CountVisibleSlots(InventoryPageSize))
        {
            warnings.Add(("page-hidden", "Some inventory items are beyond the page counts and may be hidden in the game."));
        }

        for (var spellId = SpellCatalog.SpellCount; spellId < KnownSpellsBitset.Length * 8; spellId++)
        {
            if (IsSpellKnown(spellId))
            {
                warnings.Add(("spell-bits", $"Known-spell bit {spellId} is set, but spell ids only run 0..{SpellCatalog.SpellCount - 1}."));
                break;
            }
        }

        return warnings;
    }

    private int CountVisibleSlots(int pageStart)
    {
        for (var i = InventoryPageSize - 1; i >= 0; i--)
        {
            if (Inventory[pageStart + i].ItemId != 0)
            {
                return i + 1;
            }
        }

        return 0;
    }

    public string GetRaceDisplayName() => LookupTables.Races.TryGetValue(RaceId, out var value) ? value : $"Unknown ({RaceId})";

    public string GetGenderDisplayName() => LookupTables.Genders.TryGetValue(GenderId, out var value) ? value : $"Unknown ({GenderId})";

    public string GetClassDisplayName() => LookupTables.Classes.TryGetValue(ClassId, out var value) ? value : $"Unknown ({ClassId})";

    public static bool IsValidNameCharacter(char c) => c >= 0x20 && c <= 0x7E;

    private static string ReadName(byte[] data, int offset, int length)
    {
        var end = 0;
        while (end < length && data[offset + end] != 0)
        {
            end++;
        }

        return NameEncoding.GetString(data, offset, end).TrimEnd(' ');
    }

    private static void WriteName(byte[] data, int offset, int length, string text)
    {
        var buffer = new byte[length];
        var chars = text.Length > length ? text.Substring(0, length) : text;
        for (var i = 0; i < chars.Length; i++)
        {
            buffer[i] = chars[i] <= 0xFF ? (byte)chars[i] : (byte)'?';
        }

        Buffer.BlockCopy(buffer, 0, data, offset, length);
    }

    private static void WriteUInt16(byte[] data, int offset, ushort value)
    {
        var bytes = BitConverter.GetBytes(value);
        Buffer.BlockCopy(bytes, 0, data, offset, 2);
    }

    private static void WriteUInt32(byte[] data, int offset, uint value)
    {
        var bytes = BitConverter.GetBytes(value);
        Buffer.BlockCopy(bytes, 0, data, offset, 4);
    }
}

internal sealed class InventoryEntry
{
    public ushort ItemId { get; set; }

    public ushort LoadTenths { get; set; }

    public byte Byte4 { get; set; }

    public byte Byte5 { get; set; }

    public byte Byte6 { get; set; }

    public byte Byte7 { get; set; }
}

internal sealed class RecordRegion
{
    public RecordRegion(int offset, int length, string label)
    {
        Offset = offset;
        Length = length;
        Label = label;
    }

    public int Offset { get; }

    public int Length { get; }

    public string Label { get; }
}

internal static class LookupTables
{
    public static readonly IReadOnlyDictionary<byte, string> Genders = new Dictionary<byte, string>
    {
        [0] = "Male",
        [1] = "Female",
    };

    public static readonly IReadOnlyDictionary<byte, string> Races = new Dictionary<byte, string>
    {
        [0] = "Human",
        [1] = "Elf",
        [2] = "Dwarf",
        [3] = "Gnome",
        [4] = "Hobbit",
        [5] = "Faerie",
        [6] = "Lizardman",
        [7] = "Dracon",
        [8] = "Felpurr",
        [9] = "Rawulf",
        [10] = "Mook",
    };

    public static readonly IReadOnlyDictionary<byte, string> Classes = new Dictionary<byte, string>
    {
        [0] = "Fighter",
        [1] = "Mage",
        [2] = "Priest",
        [3] = "Thief",
        [4] = "Ranger",
        [5] = "Alchemist",
        [6] = "Bard",
        [7] = "Psionic",
        [8] = "Valkyrie",
        [9] = "Bishop",
        [10] = "Lord",
        [11] = "Samurai",
        [12] = "Monk",
        [13] = "Ninja",
    };
}
