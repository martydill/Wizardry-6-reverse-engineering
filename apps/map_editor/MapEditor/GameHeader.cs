using System;
using System.Text;

namespace MapEditor;

/// <summary>
/// The 0x19E-byte header of NEWGAME.DBS / SAVEGAME.DBS: a raw copy of DS:0x33F8..0x3595.
/// Edits are made in place on the document's bytes.
/// </summary>
internal sealed class GameHeader
{
    public const int Size = 0x19E;
    public const int MapFlagsOffset = 0x000;
    public const int MapFlagBytes = 10;
    public const int MapFlagCount = 80;
    public const int GlobalFlagsOffset = 0x0A0;
    public const int GlobalFlagCount = 64;
    public const int NpcStateOffset = 0x0A8;
    public const int NpcStateCount = 32;
    public const int SpareOffset = 0x0E8;
    public const int SpareSize = 0x60;
    public const int InstallPathOffset = 0x148;
    public const int InstallPathSize = 0x28;
    public const int StartupConfigOffset = 0x170;
    public const int Spare2Offset = 0x173;
    public const int Spare2Size = 0x11;
    public const int RuntimePathOffset = 0x184;
    public const int RuntimePathSize = 0x14;
    public const int ConfigBytesOffset = 0x198;
    public const int ConfigBytesSize = 6;

    private readonly byte[] _data;
    private readonly int _offset;

    public GameHeader(byte[] data, int offset)
    {
        if (offset + Size > data.Length)
        {
            throw new ArgumentException("The buffer is too small for the header.", nameof(data));
        }

        _data = data;
        _offset = offset;
    }

    public byte this[int index]
    {
        get => _data[_offset + CheckIndex(index)];
        set => _data[_offset + CheckIndex(index)] = value;
    }

    /// <summary>Persistent per-map event flag (80 bits per map), stored LSB-first.</summary>
    public bool GetMapFlag(int map, int flag)
    {
        CheckMapFlag(map, flag);
        return BitPacking.Get(_data, _offset + MapFlagsOffset + (map * MapFlagBytes), flag, 1) != 0;
    }

    public void SetMapFlag(int map, int flag, bool value)
    {
        CheckMapFlag(map, flag);
        BitPacking.Set(_data, _offset + MapFlagsOffset + (map * MapFlagBytes), flag, 1, value ? 1 : 0);
    }

    /// <summary>Global flag bitmap tested by event opcode 0x18.</summary>
    public bool GetGlobalFlag(int flag)
    {
        CheckGlobal(flag);
        return BitPacking.Get(_data, _offset + GlobalFlagsOffset, flag, 1) != 0;
    }

    public void SetGlobalFlag(int flag, bool value)
    {
        CheckGlobal(flag);
        BitPacking.Set(_data, _offset + GlobalFlagsOffset, flag, 1, value ? 1 : 0);
    }

    public ushort GetNpcState(int npc)
    {
        CheckNpc(npc);
        return BitConverter.ToUInt16(_data, _offset + NpcStateOffset + (npc * 2));
    }

    public void SetNpcState(int npc, ushort value)
    {
        CheckNpc(npc);
        _data[_offset + NpcStateOffset + (npc * 2)] = (byte)(value & 0xFF);
        _data[_offset + NpcStateOffset + (npc * 2) + 1] = (byte)(value >> 8);
    }

    public string InstallPath
    {
        get => ReadString(InstallPathOffset, InstallPathSize);
        set => WriteString(InstallPathOffset, InstallPathSize, value);
    }

    public string RuntimePath
    {
        get => ReadString(RuntimePathOffset, RuntimePathSize);
        set => WriteString(RuntimePathOffset, RuntimePathSize, value);
    }

    /// <summary>WINIT 0x4A9A start-up flag.</summary>
    public byte StartupFlag
    {
        get => this[StartupConfigOffset];
        set => this[StartupConfigOffset] = value;
    }

    /// <summary>WINIT 0x4A9A 16-bit value: 0x3569 is the high byte, 0x356A the low byte.</summary>
    public ushort StartupValue
    {
        get => (ushort)((this[StartupConfigOffset + 1] << 8) | this[StartupConfigOffset + 2]);
        set
        {
            this[StartupConfigOffset + 1] = (byte)(value >> 8);
            this[StartupConfigOffset + 2] = (byte)(value & 0xFF);
        }
    }

    public byte GetConfigByte(int index)
    {
        if (index < 0 || index >= ConfigBytesSize)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return this[ConfigBytesOffset + index];
    }

    public void SetConfigByte(int index, byte value)
    {
        if (index < 0 || index >= ConfigBytesSize)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        this[ConfigBytesOffset + index] = value;
    }

    private string ReadString(int offset, int size)
    {
        var length = 0;
        while (length < size && _data[_offset + offset + length] != 0)
        {
            length++;
        }

        return Encoding.ASCII.GetString(_data, _offset + offset, length);
    }

    private void WriteString(int offset, int size, string value)
    {
        var bytes = Encoding.ASCII.GetBytes(value ?? string.Empty);
        if (bytes.Length >= size)
        {
            throw new ArgumentException($"The text must be shorter than {size} characters.", nameof(value));
        }

        for (var i = 0; i < size; i++)
        {
            _data[_offset + offset + i] = i < bytes.Length ? bytes[i] : (byte)0;
        }
    }

    private static int CheckIndex(int index)
    {
        if (index < 0 || index >= Size)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return index;
    }

    private static void CheckMapFlag(int map, int flag)
    {
        if (map < 0 || map >= 16)
        {
            throw new ArgumentOutOfRangeException(nameof(map));
        }

        if (flag < 0 || flag >= MapFlagCount)
        {
            throw new ArgumentOutOfRangeException(nameof(flag));
        }
    }

    private static void CheckGlobal(int flag)
    {
        if (flag < 0 || flag >= GlobalFlagCount)
        {
            throw new ArgumentOutOfRangeException(nameof(flag));
        }
    }

    private static void CheckNpc(int npc)
    {
        if (npc < 0 || npc >= NpcStateCount)
        {
            throw new ArgumentOutOfRangeException(nameof(npc));
        }
    }
}
