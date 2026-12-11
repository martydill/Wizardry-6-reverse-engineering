using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MapEditor;

/// <summary>Resolves IDs used by map events to names. All lookups fall back to plain numbers.</summary>
internal interface INameLookup
{
    string Message(int id);

    string Item(int id);

    string Monster(int id);

    string Npc(int id);

    string Treasure(int id);
}

internal sealed class NullNameLookup : INameLookup
{
    public static readonly NullNameLookup Instance = new NullNameLookup();

    public string Message(int id) => $"msg {id}";

    public string Item(int id) => $"item #{id}";

    public string Monster(int id) => $"monster #{id}";

    public string Npc(int id) => $"NPC #{id}";

    public string Treasure(int id) => $"treasure #{id}";
}

/// <summary>
/// Optional name data from a game folder: SCENARIO.DBS addressed through MASTER.HDR (record sizes)
/// and DISK.HDR (type base offsets), and MSG.DBS/MSG.HDR Huffman-coded with the tree in MISC.HDR.
/// Mirrors loaders/scenario_names.py and bane/data/message_parser.py.
/// </summary>
internal sealed class GameText : INameLookup
{
    public const int ItemType = 1;
    public const int MonsterType = 4;
    public const int NpcType = 5;
    public const int TreasureType = 7;
    public const int TrapNameBase = 5300;

    private readonly byte[]? _scenario;
    private readonly ushort[] _sizes = new ushort[20];
    private readonly uint[] _bases = new uint[10];
    private readonly Dictionary<int, string> _messages;

    private GameText(byte[]? scenario, ushort[]? sizes, uint[]? bases, Dictionary<int, string> messages, string folder)
    {
        _scenario = scenario;
        if (sizes != null)
        {
            Array.Copy(sizes, _sizes, Math.Min(sizes.Length, _sizes.Length));
        }

        if (bases != null)
        {
            Array.Copy(bases, _bases, Math.Min(bases.Length, _bases.Length));
        }

        _messages = messages;
        Folder = folder;
    }

    public string Folder { get; }

    public bool HasScenario => _scenario != null;

    public int MessageCount => _messages.Count;

    public IReadOnlyDictionary<int, string> Messages => _messages;

    /// <summary>Loads whatever name data exists in <paramref name="folder"/>. Missing files are skipped.</summary>
    public static GameText Load(string folder)
    {
        byte[]? scenario = null;
        ushort[]? sizes = null;
        uint[]? bases = null;

        var scenarioPath = FindFile(folder, "SCENARIO.DBS");
        var masterPath = FindFile(folder, "MASTER.HDR");
        var diskPath = FindFile(folder, "DISK.HDR");
        if (scenarioPath != null && masterPath != null && diskPath != null)
        {
            var master = File.ReadAllBytes(masterPath);
            var disk = File.ReadAllBytes(diskPath);
            if (master.Length >= 40 && disk.Length >= 44)
            {
                scenario = File.ReadAllBytes(scenarioPath);
                sizes = Enumerable.Range(0, 20).Select(i => BitConverter.ToUInt16(master, i * 2)).ToArray();
                bases = Enumerable.Range(0, 10).Select(i => BitConverter.ToUInt32(disk, 4 + (i * 4))).ToArray();
            }
        }

        var messages = new Dictionary<int, string>();
        var msgDbs = FindFile(folder, "MSG.DBS");
        var msgHdr = FindFile(folder, "MSG.HDR");
        var tree = FindFile(folder, "MISC.HDR");
        if (msgDbs != null && msgHdr != null && tree != null)
        {
            messages = LoadMessageRecords(File.ReadAllBytes(msgDbs), File.ReadAllBytes(msgHdr), File.ReadAllBytes(tree));
        }

        return new GameText(scenario, sizes, bases, messages, folder);
    }

    internal static GameText FromParts(byte[]? scenario, ushort[]? sizes, uint[]? bases, Dictionary<int, string> messages)
    {
        return new GameText(scenario, sizes, bases, messages, string.Empty);
    }

    public static string? FindFile(string folder, string name)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        return Directory.GetFiles(folder).FirstOrDefault(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ scenario records

    public byte[]? Record(int type, int index)
    {
        if (_scenario == null || type < 0 || type >= _bases.Length)
        {
            return null;
        }

        int size = _sizes[type];
        if (size == 0 || index < 0)
        {
            return null;
        }

        var start = (long)_bases[type];
        var end = type + 1 < _bases.Length && _bases[type + 1] > start ? (long)_bases[type + 1] : _scenario.Length;
        var offset = start + ((long)index * size);
        if (offset + size > end || offset + size > _scenario.Length)
        {
            return null;
        }

        var record = new byte[size];
        Array.Copy(_scenario, offset, record, 0, size);
        return record;
    }

    public int RecordCount(int type)
    {
        if (_scenario == null || type < 0 || type >= _bases.Length || _sizes[type] == 0)
        {
            return 0;
        }

        var start = (long)_bases[type];
        var end = type + 1 < _bases.Length && _bases[type + 1] > start ? (long)_bases[type + 1] : _scenario.Length;
        return (int)Math.Max(0, (Math.Min(end, _scenario.Length) - start) / _sizes[type]);
    }

    public string Item(int id) => RecordName(ItemType, id) ?? $"item #{id}";

    public string Monster(int id) => RecordName(MonsterType, id) ?? $"monster #{id}";

    public string Npc(int id) => RecordName(NpcType, id) ?? $"NPC #{id}";

    private string? RecordName(int type, int id)
    {
        var record = Record(type, id);
        if (record == null)
        {
            return null;
        }

        var name = CString(record, 0, Math.Min(16, record.Length)).Trim();
        return name.Length == 0 ? null : name;
    }

    public string Treasure(int id)
    {
        var record = Record(TreasureType, id);
        if (record == null || record.Length < 0x28)
        {
            return $"treasure #{id}";
        }

        var parts = new List<string>();
        for (var k = 0; k < 6; k++)
        {
            var a = BitConverter.ToUInt16(record, k * 6);
            var b = BitConverter.ToUInt16(record, (k * 6) + 2);
            var kind = record[(k * 6) + 4];
            var chance = record[(k * 6) + 5];
            if (kind == 0 && a == 0 && b == 0)
            {
                continue;
            }

            var suffix = chance >= 100 ? string.Empty : $" ({chance}%)";
            switch (kind)
            {
                case 1:
                    parts.Add((a <= b ? a.ToString() : $"{b}-{a - 1}") + " gold" + suffix);
                    break;
                case 2:
                    parts.Add((b <= 1 ? Item(a) : $"{Item(a)}..+{b - 1}") + suffix);
                    break;
                case 4:
                    parts.Add($"{a * b} exp" + suffix);
                    break;
                default:
                    parts.Add($"kind {kind}({a},{b})" + suffix);
                    break;
            }
        }

        var trapMask = BitConverter.ToUInt16(record, 0x24);
        if (record[0x27] != 0 && trapMask > 1)
        {
            var traps = Enumerable.Range(0, 16).Where(k => ((trapMask >> k) & 1) != 0).Select(k => Message(TrapNameBase + k));
            parts.Add("trap: " + string.Join("/", traps));
        }

        return parts.Count == 0 ? "empty" : string.Join(", ", parts);
    }

    // ------------------------------------------------------------------ messages

    public string Message(int id)
    {
        return _messages.TryGetValue(id, out var text) ? text : $"msg {id}";
    }

    /// <summary>
    /// One record per message ID, as WROOT 0x677 reads it. MSG.HDR: u16 count, then (first_id, offset,
    /// span | bank &lt;&lt; 8) triples. Each MSG.DBS record is [u8 length][u8 decoded length][Huffman bits].
    /// </summary>
    internal static Dictionary<int, string> LoadMessageRecords(byte[] dbs, byte[] hdr, byte[] tree)
    {
        var result = new Dictionary<int, string>();
        if (hdr.Length < 2)
        {
            return result;
        }

        var decoder = new HuffmanDecoder(tree);
        var words = Enumerable.Range(0, hdr.Length / 2).Select(i => BitConverter.ToUInt16(hdr, i * 2)).ToArray();
        var count = words[0];
        for (var r = 0; r < count; r++)
        {
            var w = 1 + (r * 3);
            if (w + 2 >= words.Length)
            {
                break;
            }

            int firstId = words[w];
            int offset = words[w + 1];
            var span = words[w + 2] & 0xFF;
            var bank = words[w + 2] >> 8;
            var position = (bank * 1024) + offset;
            for (var delta = 0; delta <= span; delta++)
            {
                if (position >= dbs.Length)
                {
                    break;
                }

                result[firstId + delta] = Clean(DecodeRecord(dbs, position, decoder));
                position = Math.Min(dbs.Length, position + 1 + dbs[position]);
            }
        }

        return result;
    }

    private static string DecodeRecord(byte[] dbs, int position, HuffmanDecoder decoder)
    {
        int length = dbs[position];
        if (length < 1 || position + 1 + length > dbs.Length)
        {
            return string.Empty;
        }

        var decodedLength = dbs[position + 1];
        var bits = new byte[length - 1];
        Array.Copy(dbs, position + 2, bits, 0, bits.Length);
        return Encoding.ASCII.GetString(decoder.Decode(bits, decodedLength));
    }

    /// <summary>Turns renderer control characters into spaces and collapses whitespace for one-line display.</summary>
    internal static string Clean(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            builder.Append(ch < 32 || ch == '^' || ch == '_' || ch == '$' || ch > 126 ? ' ' : ch);
        }

        return string.Join(" ", builder.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string CString(byte[] data, int offset, int maxLength)
    {
        var length = 0;
        while (length < maxLength && offset + length < data.Length && data[offset + length] != 0)
        {
            length++;
        }

        return Encoding.GetEncoding(28591).GetString(data, offset, length);
    }
}

/// <summary>Huffman tree from MISC.HDR: 4-byte nodes of (left, right) int16; negative = node index, else a leaf byte. Bits are MSB-first.</summary>
internal sealed class HuffmanDecoder
{
    private readonly short[] _left;
    private readonly short[] _right;

    public HuffmanDecoder(byte[] tree)
    {
        var count = tree.Length / 4;
        _left = new short[count];
        _right = new short[count];
        for (var i = 0; i < count; i++)
        {
            _left[i] = BitConverter.ToInt16(tree, i * 4);
            _right[i] = BitConverter.ToInt16(tree, (i * 4) + 2);
        }
    }

    public byte[] Decode(byte[] data, int length)
    {
        var output = new List<byte>(length);
        var node = 0;
        var bit = 0;
        while (output.Count < length && (bit >> 3) < data.Length && node < _left.Length)
        {
            var value = (data[bit >> 3] >> (7 - (bit & 7))) & 1;
            bit++;
            var next = value == 0 ? _left[node] : _right[node];
            if (next >= 0)
            {
                output.Add((byte)(next & 0xFF));
                node = 0;
            }
            else
            {
                node = -next;
            }
        }

        return output.ToArray();
    }
}
