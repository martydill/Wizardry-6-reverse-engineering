using System;

namespace MapEditor;

/// <summary>
/// The 0x42-byte party-state blob (33 words) after the map records. Edits are made in place.
/// </summary>
internal sealed class PartyState
{
    public const int Size = 0x42;
    public const int WordCount = 33;
    public const int EffectCount = 6;

    public static readonly string[] EffectNames =
    {
        "Direction (power word = raft flag)",
        "Armorplate",
        "Detect Secret",
        "Enchanted Blade",
        "Magic Screen",
        "Levitate",
    };

    private readonly byte[] _data;
    private readonly int _offset;

    public PartyState(byte[] data, int offset)
    {
        if (offset + Size > data.Length)
        {
            throw new ArgumentException("The buffer is too small for the party state.", nameof(data));
        }

        _data = data;
        _offset = offset;
    }

    public ushort GetWord(int index)
    {
        CheckWord(index);
        return BitConverter.ToUInt16(_data, _offset + (index * 2));
    }

    public void SetWord(int index, ushort value)
    {
        CheckWord(index);
        _data[_offset + (index * 2)] = (byte)(value & 0xFF);
        _data[_offset + (index * 2) + 1] = (byte)(value >> 8);
    }

    public ushort CurrentMap { get => GetWord(0); set => SetWord(0, value); }

    public ushort WorldColumn { get => GetWord(1); set => SetWord(1, value); }

    public ushort WorldRow { get => GetWord(2); set => SetWord(2, value); }

    public ushort LocalColumn { get => GetWord(3); set => SetWord(3, value); }

    public ushort LocalRow { get => GetWord(4); set => SetWord(4, value); }

    public ushort Block { get => GetWord(5); set => SetWord(5, value); }

    public ushort Facing { get => GetWord(6); set => SetWord(6, value); }

    public ushort PreviousMap { get => GetWord(7); set => SetWord(7, value); }

    public ushort PreviousWorldColumn { get => GetWord(8); set => SetWord(8, value); }

    public ushort PreviousWorldRow { get => GetWord(9); set => SetWord(9, value); }

    public ushort PreviousLocalColumn { get => GetWord(10); set => SetWord(10, value); }

    public ushort PreviousLocalRow { get => GetWord(11); set => SetWord(11, value); }

    public ushort PreviousBlock { get => GetWord(12); set => SetWord(12, value); }

    public ushort PreviousFacing { get => GetWord(13); set => SetWord(13, value); }

    /// <summary>Game clock in turns (w14-15).</summary>
    public uint GameClock { get => GetUInt32(14); set => SetUInt32(14, value); }

    /// <summary>Clock value at the last rest/fatigue update (w16-17).</summary>
    public uint LastRestClock { get => GetUInt32(16); set => SetUInt32(16, value); }

    /// <summary>Accumulated awake time in turns (w18-19).</summary>
    public uint AwakeTime { get => GetUInt32(18); set => SetUInt32(18, value); }

    public ushort GetEffectDuration(int slot) => GetWord(20 + (CheckEffect(slot) * 2));

    public void SetEffectDuration(int slot, ushort value) => SetWord(20 + (CheckEffect(slot) * 2), value);

    public ushort GetEffectPower(int slot) => GetWord(21 + (CheckEffect(slot) * 2));

    public void SetEffectPower(int slot, ushort value) => SetWord(21 + (CheckEffect(slot) * 2), value);

    /// <summary>Number of 0x1B0-byte character records after the blob (SAVEGAME only).</summary>
    public ushort PartySize { get => GetWord(32); set => SetWord(32, value); }

    /// <summary>Places the party in a cell of a map, updating world and local coordinates together.</summary>
    public void PlaceParty(MapRecord map, CellLocation cell, int facing)
    {
        CurrentMap = (ushort)map.MapIndex;
        Block = (ushort)cell.Block;
        LocalColumn = (ushort)cell.Col;
        LocalRow = (ushort)cell.Row;
        WorldColumn = (ushort)(map.GetOriginColumn(cell.Block) + cell.Col);
        WorldRow = (ushort)(map.GetOriginRow(cell.Block) + cell.Row);
        Facing = (ushort)(facing & 3);
    }

    private uint GetUInt32(int word) => BitConverter.ToUInt32(_data, _offset + (word * 2));

    private void SetUInt32(int word, uint value)
    {
        SetWord(word, (ushort)(value & 0xFFFF));
        SetWord(word + 1, (ushort)(value >> 16));
    }

    private static void CheckWord(int index)
    {
        if (index < 0 || index >= WordCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private static int CheckEffect(int slot)
    {
        if (slot < 0 || slot >= EffectCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }

        return slot;
    }
}
