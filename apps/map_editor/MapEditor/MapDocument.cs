using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapEditor;

internal enum MapFileKind
{
    /// <summary>NEWGAME.DBS or SAVEGAME.DBS: header, 16 maps, party blob, then character records.</summary>
    World,

    /// <summary>
    /// SCENARIO.DBS: the scenario's pristine copy of the 16 maps, stored as two record types
    /// (DISK.HDR type 2 = chunk A, 0x542 bytes each, at 0x9408; type 3 = chunk B, 0x6CC bytes each, at 0xE828).
    /// </summary>
    Scenario,
}

/// <summary>
/// A file holding the 16 map records. The whole file is kept in memory; on save only the map
/// records (and, for NEWGAME/SAVEGAME, the header and party blob) are written back over the
/// original bytes, so everything else in the file is preserved exactly.
/// </summary>
internal sealed class MapDocument
{
    public const int MapCount = 16;
    public const int WorldMapsOffset = GameHeader.Size;
    public const int PartyStateOffset = WorldMapsOffset + (MapCount * MapRecord.Size);
    public const int WorldFileSize = PartyStateOffset + PartyState.Size;
    public const int CharacterRecordSize = 0x1B0;
    public const int ScenarioChunkAOffset = 0x9408;
    public const int ScenarioChunkBOffset = ScenarioChunkAOffset + (MapCount * MapRecord.ChunkASize);
    public const int ScenarioMinimumSize = ScenarioChunkBOffset + (MapCount * MapRecord.ChunkBSize);

    private readonly byte[] _bytes;
    private readonly MapRecord[] _maps;

    private MapDocument(byte[] bytes, MapFileKind kind, string? path)
    {
        _bytes = bytes;
        Kind = kind;
        FilePath = path;
        _maps = new MapRecord[MapCount];
        for (var i = 0; i < MapCount; i++)
        {
            var record = new byte[MapRecord.Size];
            CopyRecord(bytes, i, record, toRecord: true);
            _maps[i] = new MapRecord(i, record);
        }

        if (kind == MapFileKind.World)
        {
            Header = new GameHeader(_bytes, 0);
            Party = new PartyState(_bytes, PartyStateOffset);
        }
    }

    public MapFileKind Kind { get; }

    public string? FilePath { get; private set; }

    public GameHeader? Header { get; }

    public PartyState? Party { get; }

    public IReadOnlyList<MapRecord> Maps => _maps;

    public int Length => _bytes.Length;

    /// <summary>File offset of a map's chunk A (the first 0x542 bytes of the record).</summary>
    public int ChunkAOffset(int map) => Kind == MapFileKind.World
        ? WorldMapsOffset + (map * MapRecord.Size)
        : ScenarioChunkAOffset + (map * MapRecord.ChunkASize);

    /// <summary>File offset of a map's chunk B (the event table). In NEWGAME/SAVEGAME it follows chunk A.</summary>
    public int ChunkBOffset(int map) => Kind == MapFileKind.World
        ? WorldMapsOffset + (map * MapRecord.Size) + MapRecord.ChunkASize
        : ScenarioChunkBOffset + (map * MapRecord.ChunkBSize);

    private void CopyRecord(byte[] file, int map, byte[] record, bool toRecord)
    {
        if (toRecord)
        {
            Array.Copy(file, ChunkAOffset(map), record, 0, MapRecord.ChunkASize);
            Array.Copy(file, ChunkBOffset(map), record, MapRecord.ChunkASize, MapRecord.ChunkBSize);
        }
        else
        {
            Array.Copy(record, 0, file, ChunkAOffset(map), MapRecord.ChunkASize);
            Array.Copy(record, MapRecord.ChunkASize, file, ChunkBOffset(map), MapRecord.ChunkBSize);
        }
    }

    /// <summary>Number of character records stored after the party blob (SAVEGAME.DBS).</summary>
    public int TrailingCharacterRecords => Kind == MapFileKind.World ? (_bytes.Length - WorldFileSize) / CharacterRecordSize : 0;

    public static MapDocument Load(string path, MapFileKind? kind = null)
    {
        var document = FromBytes(File.ReadAllBytes(path), kind ?? DetectKind(path, new FileInfo(path).Length));
        document.FilePath = path;
        return document;
    }

    public static MapDocument FromBytes(byte[] bytes, MapFileKind kind)
    {
        if (kind == MapFileKind.World && bytes.Length < WorldFileSize)
        {
            throw new InvalidDataException($"The file is 0x{bytes.Length:X} bytes; NEWGAME.DBS / SAVEGAME.DBS is at least 0x{WorldFileSize:X} bytes.");
        }

        if (kind == MapFileKind.Scenario && bytes.Length < ScenarioMinimumSize)
        {
            throw new InvalidDataException($"The file is 0x{bytes.Length:X} bytes; SCENARIO.DBS is at least 0x{ScenarioMinimumSize:X} bytes.");
        }

        return new MapDocument((byte[])bytes.Clone(), kind, null);
    }

    /// <summary>A NEWGAME.DBS-shaped document with every byte zero.</summary>
    public static MapDocument CreateBlankWorld() => new MapDocument(new byte[WorldFileSize], MapFileKind.World, null);

    public static MapFileKind DetectKind(string path, long length)
    {
        var name = Path.GetFileName(path).ToUpperInvariant();
        if (name.StartsWith("SCENARIO", StringComparison.Ordinal) && length >= ScenarioMinimumSize)
        {
            return MapFileKind.Scenario;
        }

        if (length == WorldFileSize || (length > WorldFileSize && (length - WorldFileSize) % CharacterRecordSize == 0))
        {
            return MapFileKind.World;
        }

        if (length >= ScenarioMinimumSize)
        {
            return MapFileKind.Scenario;
        }

        throw new InvalidDataException(
            $"Unrecognised file size 0x{length:X}. Expected NEWGAME.DBS (0x{WorldFileSize:X}), SAVEGAME.DBS (0x{WorldFileSize:X} + n x 0x{CharacterRecordSize:X}) or SCENARIO.DBS.");
    }

    /// <summary>The file as it would be saved, with the event tables of every map normalised.</summary>
    public byte[] ToBytes()
    {
        foreach (var map in _maps)
        {
            map.NormalizeEvents();
        }

        return CurrentBytes();
    }

    /// <summary>The current bytes without any normalisation (used for undo snapshots).</summary>
    public byte[] CurrentBytes()
    {
        var output = (byte[])_bytes.Clone();
        for (var i = 0; i < MapCount; i++)
        {
            CopyRecord(output, i, _maps[i].Data, toRecord: false);
        }

        return output;
    }

    /// <summary>Puts a snapshot from <see cref="CurrentBytes"/> back, keeping every view object valid.</summary>
    public void Restore(byte[] snapshot)
    {
        if (snapshot.Length != _bytes.Length)
        {
            throw new ArgumentException("The snapshot does not match this document.", nameof(snapshot));
        }

        Array.Copy(snapshot, _bytes, _bytes.Length);
        for (var i = 0; i < MapCount; i++)
        {
            CopyRecord(snapshot, i, _maps[i].Data, toRecord: true);
        }
    }

    /// <summary>
    /// Writes the file. The first time an existing file is overwritten, a copy of it is kept as
    /// <c>&lt;name&gt;.bak</c>.
    /// </summary>
    public void Save(string path, bool keepBackup = true)
    {
        var bytes = ToBytes();
        if (keepBackup && File.Exists(path))
        {
            var backup = path + ".bak";
            if (!File.Exists(backup))
            {
                File.Copy(path, backup);
            }
        }

        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        File.Move(temporary, path);
        Array.Copy(bytes, _bytes, bytes.Length);
        FilePath = path;
    }

    /// <summary>Copies one map record (0xC0E bytes) into a map slot.</summary>
    public void ImportMap(int mapIndex, byte[] record)
    {
        if (record.Length != MapRecord.Size)
        {
            throw new InvalidDataException($"A map record must be exactly 0x{MapRecord.Size:X} bytes (got 0x{record.Length:X}).");
        }

        Array.Copy(record, _maps[mapIndex].Data, MapRecord.Size);
    }

    public byte[] ExportMap(int mapIndex) => (byte[])_maps[mapIndex].Data.Clone();

    public IEnumerable<string> Validate()
    {
        foreach (var map in _maps)
        {
            if (map.IsAllZero)
            {
                continue;
            }

            foreach (var problem in map.Validate())
            {
                yield return $"Map {map.MapIndex}: {problem}";
            }
        }

        if (Party != null)
        {
            if (Party.CurrentMap < MapCount)
            {
                var map = _maps[Party.CurrentMap];
                if (Party.Block >= MapRecord.BlockCount || Party.LocalColumn >= 8 || Party.LocalRow >= 8)
                {
                    yield return "Party: the stored block or local position is out of range.";
                }
                else if (map.GetOriginColumn(Party.Block) + Party.LocalColumn != Party.WorldColumn
                    || map.GetOriginRow(Party.Block) + Party.LocalRow != Party.WorldRow)
                {
                    yield return "Party: world position does not match block origin + local position.";
                }
            }
            else
            {
                yield return $"Party: current map {Party.CurrentMap} does not exist.";
            }

            if (Party.PartySize != TrailingCharacterRecords)
            {
                yield return $"Party: party size is {Party.PartySize} but the file holds {TrailingCharacterRecords} character records.";
            }
        }
    }

    public bool ContentEquals(byte[] other) => CurrentBytes().SequenceEqual(other);
}
