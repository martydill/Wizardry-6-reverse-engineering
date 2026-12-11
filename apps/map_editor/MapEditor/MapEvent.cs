using System;

namespace MapEditor;

/// <summary>
/// A view of one of the 144 event entries in chunk B. Chunk B is a structure of arrays, so the
/// fields of one entry are spread over nine arrays; this class reads and writes them in place.
/// </summary>
internal sealed class MapEvent
{
    private readonly MapRecord _record;

    public MapEvent(MapRecord record, int index)
    {
        _record = record;
        Index = index;
    }

    public int Index { get; }

    public bool IsEmpty => Opcode == 0;

    /// <summary>Usually a message ID or item.</summary>
    public ushort W0
    {
        get => _record.ReadUInt16(MapRecord.EventW0Offset + (Index * 2));
        set => _record.WriteUInt16(MapRecord.EventW0Offset + (Index * 2), value);
    }

    public ushort W1
    {
        get => _record.ReadUInt16(MapRecord.EventW1Offset + (Index * 2));
        set => _record.WriteUInt16(MapRecord.EventW1Offset + (Index * 2), value);
    }

    /// <summary>Packed parameters.</summary>
    public ushort W2
    {
        get => _record.ReadUInt16(MapRecord.EventW2Offset + (Index * 2));
        set => _record.WriteUInt16(MapRecord.EventW2Offset + (Index * 2), value);
    }

    public byte Opcode
    {
        get => _record.Data[MapRecord.EventOpcodeOffset + Index];
        set => _record.Data[MapRecord.EventOpcodeOffset + Index] = value;
    }

    public byte Column
    {
        get => _record.Data[MapRecord.EventColumnOffset + Index];
        set => _record.Data[MapRecord.EventColumnOffset + Index] = value;
    }

    public byte Row
    {
        get => _record.Data[MapRecord.EventRowOffset + Index];
        set => _record.Data[MapRecord.EventRowOffset + Index] = value;
    }

    public byte Block
    {
        get => _record.Data[MapRecord.EventBlockOffset + Index];
        set => _record.Data[MapRecord.EventBlockOffset + Index] = value;
    }

    /// <summary>Bit in the map's 80-bit flag set. Flag 0 is never set, so such entries always run.</summary>
    public byte Flag
    {
        get => _record.Data[MapRecord.EventFlagOffset + Index];
        set => _record.Data[MapRecord.EventFlagOffset + Index] = value;
    }

    public byte Param
    {
        get => _record.Data[MapRecord.EventParamOffset + Index];
        set => _record.Data[MapRecord.EventParamOffset + Index] = value;
    }

    public int GetSlot(EventSlot slot)
    {
        switch (slot)
        {
            case EventSlot.W0: return W0;
            case EventSlot.W1: return W1;
            case EventSlot.W2: return W2;
            case EventSlot.Param: return Param;
            default: throw new ArgumentOutOfRangeException(nameof(slot));
        }
    }

    public void SetSlot(EventSlot slot, int value)
    {
        switch (slot)
        {
            case EventSlot.W0: W0 = (ushort)value; break;
            case EventSlot.W1: W1 = (ushort)value; break;
            case EventSlot.W2: W2 = (ushort)value; break;
            case EventSlot.Param: Param = (byte)value; break;
            default: throw new ArgumentOutOfRangeException(nameof(slot));
        }
    }

    public EventData Read()
    {
        return new EventData(W0, W1, W2, Opcode, Column, Row, Block, Flag, Param);
    }

    public void Write(EventData data)
    {
        W0 = data.W0;
        W1 = data.W1;
        W2 = data.W2;
        Opcode = data.Opcode;
        Column = data.Column;
        Row = data.Row;
        Block = data.Block;
        Flag = data.Flag;
        Param = data.Param;
    }
}

internal enum EventSlot
{
    W0,
    W1,
    W2,
    Param,
}

/// <summary>A detached copy of one event entry.</summary>
internal readonly struct EventData : IEquatable<EventData>
{
    public static readonly EventData Empty = default;

    public EventData(ushort w0, ushort w1, ushort w2, byte opcode, byte column, byte row, byte block, byte flag, byte param)
    {
        W0 = w0;
        W1 = w1;
        W2 = w2;
        Opcode = opcode;
        Column = column;
        Row = row;
        Block = block;
        Flag = flag;
        Param = param;
    }

    public ushort W0 { get; }

    public ushort W1 { get; }

    public ushort W2 { get; }

    public byte Opcode { get; }

    public byte Column { get; }

    public byte Row { get; }

    public byte Block { get; }

    public byte Flag { get; }

    public byte Param { get; }

    public EventData WithCell(int block, int row, int col)
    {
        return new EventData(W0, W1, W2, Opcode, (byte)col, (byte)row, (byte)block, Flag, Param);
    }

    public bool Equals(EventData other)
    {
        return W0 == other.W0 && W1 == other.W1 && W2 == other.W2 && Opcode == other.Opcode && Column == other.Column
            && Row == other.Row && Block == other.Block && Flag == other.Flag && Param == other.Param;
    }

    public override bool Equals(object? obj) => obj is EventData other && Equals(other);

    public override int GetHashCode() => (W0 * 397) ^ (W1 * 31) ^ W2 ^ (Opcode << 16) ^ (Block << 24) ^ (Row << 20) ^ (Column << 12);
}
