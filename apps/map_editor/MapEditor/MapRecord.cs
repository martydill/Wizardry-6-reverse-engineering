using System;
using System.Collections.Generic;
using System.Linq;

namespace MapEditor;

/// <summary>
/// One 0xC0E-byte map record (file_format_docs/MAP_NEWGAME_DBS.md).
/// The record is kept as raw bytes and every field is read and written in place,
/// so any byte the editor does not touch is saved back unchanged.
/// </summary>
internal sealed class MapRecord
{
    public const int Size = 0x0C0E;
    public const int ChunkASize = 0x0542;
    public const int ChunkBSize = 0x06CC;
    public const int BlockCount = 12;
    public const int BlockSize = 8;
    public const int CellsPerBlock = 64;
    public const int CellCount = BlockCount * CellsPerBlock;
    public const int EventCount = 144;
    public const int EncounterTableCount = 8;
    public const int EncounterRows = 4;
    public const int EncounterTiers = 3;
    public const int LairSeedsPerBlock = 5;
    public const byte NoFirstEvent = 0xFF;

    // Chunk A offsets (record-relative; chunk A starts at record +0).
    public const int EncounterTablesOffset = 0x000;
    public const int WallsAOffset = 0x060;
    public const int WallsBOffset = 0x120;
    public const int OriginColumnOffset = 0x1E0;
    public const int OriginRowOffset = 0x1EC;
    public const int FeaturesOffset = 0x1F8;
    public const int FeatureFacingOffset = 0x378;
    public const int PaddingOffset = 0x438;
    public const int SpecialAOffset = 0x43A;
    public const int SpecialBOffset = 0x49A;
    public const int LairColumnOffset = 0x4FA;
    public const int LairRowOffset = 0x512;
    public const int BlockTablesOffset = 0x52A;
    public const int BlockChanceOffset = 0x536;

    // Chunk B offsets (record-relative = 0x542 + chunk offset).
    public const int EventW0Offset = ChunkASize + 0x000;
    public const int EventW1Offset = ChunkASize + 0x120;
    public const int EventW2Offset = ChunkASize + 0x240;
    public const int EventOpcodeOffset = ChunkASize + 0x360;
    public const int EventColumnOffset = ChunkASize + 0x3F0;
    public const int EventRowOffset = ChunkASize + 0x480;
    public const int EventBlockOffset = ChunkASize + 0x510;
    public const int EventFlagOffset = ChunkASize + 0x5A0;
    public const int EventParamOffset = ChunkASize + 0x630;
    public const int FirstEventOffset = ChunkASize + 0x6C0;

    /// <summary>Maps whose out-of-bounds edges read as open (0) instead of solid (2).</summary>
    private static readonly HashSet<int> OutOfBoundsOpenMaps = new HashSet<int> { 10, 12 };

    private readonly byte[] _data;

    public MapRecord(int mapIndex, byte[] data)
    {
        if (data.Length != Size)
        {
            throw new ArgumentException($"A map record must be exactly 0x{Size:X} bytes.", nameof(data));
        }

        MapIndex = mapIndex;
        _data = data;
    }

    public int MapIndex { get; }

    /// <summary>The live backing bytes. Edits through this record write into this array.</summary>
    public byte[] Data => _data;

    public bool IsAllZero => _data.All(b => b == 0);

    public static int CellIndex(int block, int row, int col)
    {
        return (block * CellsPerBlock) + (row * BlockSize) + col;
    }

    // ---------------------------------------------------------------- encounters

    public byte GetEncounterMonster(int table, int row, int tier)
    {
        return _data[EncounterIndex(table, row, tier)];
    }

    public void SetEncounterMonster(int table, int row, int tier, byte monster)
    {
        _data[EncounterIndex(table, row, tier)] = monster;
    }

    private static int EncounterIndex(int table, int row, int tier)
    {
        CheckRange(table, EncounterTableCount, nameof(table));
        CheckRange(row, EncounterRows, nameof(row));
        CheckRange(tier, EncounterTiers, nameof(tier));
        return EncounterTablesOffset + (table * 12) + (row * 3) + tier;
    }

    // ---------------------------------------------------------------- walls

    /// <summary>Plane A: the edge between (row) and (row+1) of the cell.</summary>
    public int GetWallA(int block, int row, int col) => GetCell(WallsAOffset, 2, block, row, col);

    public void SetWallA(int block, int row, int col, int value) => SetCell(WallsAOffset, 2, block, row, col, value);

    /// <summary>Plane B: the edge between (col) and (col+1) of the cell.</summary>
    public int GetWallB(int block, int row, int col) => GetCell(WallsBOffset, 2, block, row, col);

    public void SetWallB(int block, int row, int col, int value) => SetCell(WallsBOffset, 2, block, row, col, value);

    /// <summary>The wall value the game reads for side <paramref name="direction"/> of a cell (WMAZE 0x7A37).</summary>
    public int GetWall(int block, int row, int col, int direction)
    {
        var edge = ResolveEdge(block, row, col, direction);
        if (edge == null)
        {
            return OutOfBoundsWallValue;
        }

        return edge.Value.PlaneA
            ? GetWallA(edge.Value.Block, edge.Value.Row, edge.Value.Col)
            : GetWallB(edge.Value.Block, edge.Value.Row, edge.Value.Col);
    }

    /// <summary>Writes the edge on side <paramref name="direction"/> of a cell. Returns false if no block stores that edge.</summary>
    public bool SetWall(int block, int row, int col, int direction, int value)
    {
        var edge = ResolveEdge(block, row, col, direction);
        if (edge == null)
        {
            return false;
        }

        if (edge.Value.PlaneA)
        {
            SetWallA(edge.Value.Block, edge.Value.Row, edge.Value.Col, value);
        }
        else
        {
            SetWallB(edge.Value.Block, edge.Value.Row, edge.Value.Col, value);
        }

        return true;
    }

    /// <summary>Wall value read when a neighbour cell is in no block.</summary>
    public int OutOfBoundsWallValue => OutOfBoundsOpenMaps.Contains(MapIndex) ? 0 : 2;

    /// <summary>Finds the stored edge for a side of a cell: sides 0/1 live in the cell itself, 2/3 in the world neighbour.</summary>
    public EdgeLocation? ResolveEdge(int block, int row, int col, int direction)
    {
        switch (direction & 3)
        {
            case 0:
                return new EdgeLocation(block, row, col, true);
            case 1:
                return new EdgeLocation(block, row, col, false);
            case 2:
            {
                var neighbour = ResolveWorld(GetOriginColumn(block) + col, GetOriginRow(block) + row - 1, block);
                return neighbour == null ? (EdgeLocation?)null : new EdgeLocation(neighbour.Value.Block, neighbour.Value.Row, neighbour.Value.Col, true);
            }

            default:
            {
                var neighbour = ResolveWorld(GetOriginColumn(block) + col - 1, GetOriginRow(block) + row, block);
                return neighbour == null ? (EdgeLocation?)null : new EdgeLocation(neighbour.Value.Block, neighbour.Value.Row, neighbour.Value.Col, false);
            }
        }
    }

    // ---------------------------------------------------------------- blocks

    public byte GetOriginColumn(int block) => _data[OriginColumnOffset + CheckBlock(block)];

    public void SetOriginColumn(int block, byte value) => _data[OriginColumnOffset + CheckBlock(block)] = value;

    public byte GetOriginRow(int block) => _data[OriginRowOffset + CheckBlock(block)];

    public void SetOriginRow(int block, byte value) => _data[OriginRowOffset + CheckBlock(block)] = value;

    /// <summary>
    /// Block lookup (WMAZE 0x79FA): the hint block first, then the following blocks in a cycle.
    /// Returns null when no block holds the world cell.
    /// </summary>
    public CellLocation? ResolveWorld(int worldCol, int worldRow, int hintBlock = 0, bool liveBlocksOnly = false)
    {
        for (var k = 0; k < BlockCount; k++)
        {
            var block = (((hintBlock + k) % BlockCount) + BlockCount) % BlockCount;
            if (liveBlocksOnly && !IsBlockLive(block))
            {
                continue;
            }

            var col = worldCol - GetOriginColumn(block);
            var row = worldRow - GetOriginRow(block);
            if (col >= 0 && col < BlockSize && row >= 0 && row < BlockSize)
            {
                return new CellLocation(block, row, col);
            }
        }

        return null;
    }

    /// <summary>The cell one step from a cell in a direction (0 = +row, 1 = +col, 2 = -row, 3 = -col).</summary>
    public CellLocation? Step(CellLocation cell, int direction)
    {
        var worldCol = GetOriginColumn(cell.Block) + cell.Col;
        var worldRow = GetOriginRow(cell.Block) + cell.Row;
        switch (direction & 3)
        {
            case 0: worldRow++; break;
            case 1: worldCol++; break;
            case 2: worldRow--; break;
            default: worldCol--; break;
        }

        return ResolveWorld(worldCol, worldRow, cell.Block);
    }

    /// <summary>True when the block has walls, features, events or a non-zero origin.</summary>
    public bool IsBlockLive(int block)
    {
        if (GetOriginColumn(block) != 0 || GetOriginRow(block) != 0)
        {
            return true;
        }

        return BlockHasContent(block);
    }

    public bool BlockHasContent(int block)
    {
        for (var row = 0; row < BlockSize; row++)
        {
            for (var col = 0; col < BlockSize; col++)
            {
                // Special bits alone do not count: the shipped unused blocks of maps 11 and 13 hold stray ones.
                if (GetWallA(block, row, col) != 0 || GetWallB(block, row, col) != 0 || GetFeature(block, row, col) != 0)
                {
                    return true;
                }
            }
        }

        for (var i = 0; i < EventCount; i++)
        {
            if (_data[EventOpcodeOffset + i] != 0 && _data[EventBlockOffset + i] == block)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Pairs of live blocks whose 8x8 areas overlap.</summary>
    public IEnumerable<(int First, int Second)> FindOverlappingBlocks()
    {
        for (var a = 0; a < BlockCount; a++)
        {
            if (!IsBlockLive(a))
            {
                continue;
            }

            for (var b = a + 1; b < BlockCount; b++)
            {
                if (!IsBlockLive(b))
                {
                    continue;
                }

                if (Math.Abs(GetOriginColumn(a) - GetOriginColumn(b)) < BlockSize
                    && Math.Abs(GetOriginRow(a) - GetOriginRow(b)) < BlockSize)
                {
                    yield return (a, b);
                }
            }
        }
    }

    /// <summary>Low nibble: the table used with probability <see cref="GetBlockFirstTableChance"/>%.</summary>
    public int GetBlockFirstTable(int block) => _data[BlockTablesOffset + CheckBlock(block)] & 0x0F;

    public void SetBlockFirstTable(int block, int table)
    {
        CheckRange(table, 16, nameof(table));
        var offset = BlockTablesOffset + CheckBlock(block);
        _data[offset] = (byte)((_data[offset] & 0xF0) | table);
    }

    /// <summary>High nibble: the table used otherwise.</summary>
    public int GetBlockSecondTable(int block) => _data[BlockTablesOffset + CheckBlock(block)] >> 4;

    public void SetBlockSecondTable(int block, int table)
    {
        CheckRange(table, 16, nameof(table));
        var offset = BlockTablesOffset + CheckBlock(block);
        _data[offset] = (byte)((_data[offset] & 0x0F) | (table << 4));
    }

    public byte GetBlockFirstTableChance(int block) => _data[BlockChanceOffset + CheckBlock(block)];

    public void SetBlockFirstTableChance(int block, byte percent) => _data[BlockChanceOffset + CheckBlock(block)] = percent;

    // ---------------------------------------------------------------- lairs

    public int GetLairSeedColumn(int block, int seed) => BitPacking.Get(_data, LairColumnOffset, LairIndex(block, seed), 3);

    public int GetLairSeedRow(int block, int seed) => BitPacking.Get(_data, LairRowOffset, LairIndex(block, seed), 3);

    public void SetLairSeed(int block, int seed, int col, int row)
    {
        BitPacking.Set(_data, LairColumnOffset, LairIndex(block, seed), 3, col);
        BitPacking.Set(_data, LairRowOffset, LairIndex(block, seed), 3, row);
    }

    /// <summary>A seed at (0,0) is skipped at map entry (WMAZE 0x4963), so it means "no seed".</summary>
    public bool IsLairSeedActive(int block, int seed) => GetLairSeedColumn(block, seed) + GetLairSeedRow(block, seed) > 0;

    private static int LairIndex(int block, int seed)
    {
        CheckBlock(block);
        CheckRange(seed, LairSeedsPerBlock, nameof(seed));
        return (block * LairSeedsPerBlock) + seed;
    }

    /// <summary>
    /// The lair bitmap the game builds at map entry (WMAZE 0x4651): flood fill from each active seed
    /// through value-0 edges, staying inside the seed's block.
    /// </summary>
    public bool[] ComputeLairCells()
    {
        var lair = new bool[CellCount];
        for (var block = 0; block < BlockCount; block++)
        {
            for (var seed = 0; seed < LairSeedsPerBlock; seed++)
            {
                if (IsLairSeedActive(block, seed))
                {
                    FloodLair(lair, block, GetLairSeedColumn(block, seed), GetLairSeedRow(block, seed));
                }
            }
        }

        return lair;
    }

    private void FloodLair(bool[] lair, int block, int startCol, int startRow)
    {
        var stack = new Stack<(int Col, int Row)>();
        stack.Push((startCol, startRow));
        while (stack.Count > 0)
        {
            var (col, row) = stack.Pop();
            var index = CellIndex(block, row, col);
            if (lair[index])
            {
                continue;
            }

            lair[index] = true;
            if (row < 7 && GetWallA(block, row, col) == 0)
            {
                stack.Push((col, row + 1));
            }

            if (col < 7 && GetWallB(block, row, col) == 0)
            {
                stack.Push((col + 1, row));
            }

            if (row > 0 && GetWallA(block, row - 1, col) == 0)
            {
                stack.Push((col, row - 1));
            }

            if (col > 0 && GetWallB(block, row, col - 1) == 0)
            {
                stack.Push((col - 1, row));
            }
        }
    }

    // ---------------------------------------------------------------- features and specials

    public int GetFeature(int block, int row, int col) => GetCell(FeaturesOffset, 4, block, row, col);

    public void SetFeature(int block, int row, int col, int feature) => SetCell(FeaturesOffset, 4, block, row, col, feature);

    public int GetFeatureFacing(int block, int row, int col) => GetCell(FeatureFacingOffset, 2, block, row, col);

    public void SetFeatureFacing(int block, int row, int col, int facing) => SetCell(FeatureFacingOffset, 2, block, row, col, facing);

    public bool GetSpecialA(int block, int row, int col) => GetCell(SpecialAOffset, 1, block, row, col) != 0;

    public void SetSpecialA(int block, int row, int col, bool value) => SetCell(SpecialAOffset, 1, block, row, col, value ? 1 : 0);

    public bool GetSpecialB(int block, int row, int col) => GetCell(SpecialBOffset, 1, block, row, col) != 0;

    public void SetSpecialB(int block, int row, int col, bool value) => SetCell(SpecialBOffset, 1, block, row, col, value ? 1 : 0);

    public ushort Padding
    {
        get => BitConverter.ToUInt16(_data, PaddingOffset);
        set => WriteUInt16(PaddingOffset, value);
    }

    // ---------------------------------------------------------------- events

    public MapEvent GetEvent(int index)
    {
        CheckRange(index, EventCount, nameof(index));
        return new MapEvent(this, index);
    }

    public IEnumerable<MapEvent> AllEvents()
    {
        for (var i = 0; i < EventCount; i++)
        {
            yield return new MapEvent(this, i);
        }
    }

    public IEnumerable<MapEvent> UsedEvents() => AllEvents().Where(e => !e.IsEmpty);

    public IEnumerable<MapEvent> EventsAt(int block, int row, int col)
    {
        return UsedEvents().Where(e => e.Block == block && e.Row == row && e.Column == col);
    }

    public int UsedEventCount => UsedEvents().Count();

    public byte GetFirstEventIndex(int block) => _data[FirstEventOffset + CheckBlock(block)];

    public void SetFirstEventIndex(int block, byte index) => _data[FirstEventOffset + CheckBlock(block)] = index;

    /// <summary>
    /// True when the used entries are grouped by block (empty slots between them are ignored, so
    /// shipped tables are never reordered needlessly) and the per-block first-entry index matches.
    /// </summary>
    public bool IsEventLayoutValid(out string problem)
    {
        var seenBlocks = new HashSet<int>();
        var lastBlock = -1;
        var firsts = new Dictionary<int, int>();
        for (var i = 0; i < EventCount; i++)
        {
            var entry = GetEvent(i);
            if (entry.IsEmpty)
            {
                continue;
            }

            if (entry.Block >= BlockCount)
            {
                problem = $"Entry {i} names block {entry.Block}, which does not exist.";
                return false;
            }

            if (entry.Block != lastBlock)
            {
                if (!seenBlocks.Add(entry.Block))
                {
                    problem = $"Entries for block {entry.Block} are not contiguous (entry {i}).";
                    return false;
                }

                firsts[entry.Block] = i;
                lastBlock = entry.Block;
            }
        }

        for (var block = 0; block < BlockCount; block++)
        {
            var expected = firsts.TryGetValue(block, out var first) ? first : NoFirstEvent;

            // Unused map slots (14 and 15 in the shipped files) leave the whole index at zero; with no
            // entries at all there is nothing for the game to run, so that is left alone.
            if (firsts.Count == 0 && GetFirstEventIndex(block) == 0)
            {
                continue;
            }

            if (GetFirstEventIndex(block) != expected)
            {
                problem = $"Block {block} first-entry index is {GetFirstEventIndex(block)}, expected {expected}.";
                return false;
            }
        }

        problem = string.Empty;
        return true;
    }

    /// <summary>
    /// Makes the event table usable by the game: used entries are grouped by block (the order of
    /// entries inside a block is kept, because the game runs them in table order), empty slots are
    /// zeroed and moved to the end, and the per-block first-entry index is rebuilt.
    /// Does nothing when the layout is already valid. Returns true if anything changed.
    /// </summary>
    public bool NormalizeEvents()
    {
        if (IsEventLayoutValid(out _))
        {
            return false;
        }

        var before = (byte[])_data.Clone();
        var used = UsedEvents().Select(e => e.Read()).ToList();
        var ordered = used
            .Select((entry, position) => (entry, position))
            .OrderBy(x => x.entry.Block)
            .ThenBy(x => x.position)
            .Select(x => x.entry)
            .ToList();

        for (var i = 0; i < EventCount; i++)
        {
            GetEvent(i).Write(i < ordered.Count ? ordered[i] : EventData.Empty);
        }

        RebuildFirstEventIndex();
        return !before.SequenceEqual(_data);
    }

    public void RebuildFirstEventIndex()
    {
        for (var block = 0; block < BlockCount; block++)
        {
            SetFirstEventIndex(block, NoFirstEvent);
        }

        for (var i = EventCount - 1; i >= 0; i--)
        {
            var entry = GetEvent(i);
            if (!entry.IsEmpty && entry.Block < BlockCount)
            {
                SetFirstEventIndex(entry.Block, (byte)i);
            }
        }
    }

    /// <summary>Adds an entry after the existing entries of its block. Returns the new index, or -1 if the table is full.</summary>
    public int AddEvent(EventData data)
    {
        if (data.Opcode == 0)
        {
            throw new ArgumentException("An event needs a non-zero opcode.", nameof(data));
        }

        NormalizeEvents();
        var entries = UsedEvents().Select(e => e.Read()).ToList();
        if (entries.Count >= EventCount)
        {
            return -1;
        }

        CheckBlock(data.Block);
        var lastOfBlock = entries.FindLastIndex(e => e.Block == data.Block);
        var insertAt = lastOfBlock >= 0 ? lastOfBlock + 1 : entries.Count;
        entries.Insert(insertAt, data);
        WriteEventList(entries);
        RebuildFirstEventIndex();
        return insertAt;
    }

    public void DeleteEvent(int index)
    {
        CheckRange(index, EventCount, nameof(index));
        var entries = AllEvents().Select(e => e.Read()).ToList();
        entries.RemoveAt(index);
        WriteEventList(entries.Where(e => e.Opcode != 0).ToList());
        RebuildFirstEventIndex();
        NormalizeEvents();
    }

    /// <summary>Swaps an entry with its neighbour in the same block. Returns the new index.</summary>
    public int MoveEventWithinBlock(int index, int delta)
    {
        var target = index + delta;
        if (target < 0 || target >= EventCount)
        {
            return index;
        }

        var a = GetEvent(index);
        var b = GetEvent(target);
        if (a.IsEmpty || b.IsEmpty || a.Block != b.Block)
        {
            return index;
        }

        var dataA = a.Read();
        a.Write(b.Read());
        b.Write(dataA);
        return target;
    }

    private void WriteEventList(IList<EventData> entries)
    {
        for (var i = 0; i < EventCount; i++)
        {
            GetEvent(i).Write(i < entries.Count ? entries[i] : EventData.Empty);
        }
    }

    // ---------------------------------------------------------------- whole-cell and whole-block helpers

    /// <summary>Clears a block's cells (walls, features, specials) and lair seeds. Events are left alone.</summary>
    public void ClearBlockCells(int block)
    {
        for (var row = 0; row < BlockSize; row++)
        {
            for (var col = 0; col < BlockSize; col++)
            {
                SetWallA(block, row, col, 0);
                SetWallB(block, row, col, 0);
                SetFeature(block, row, col, 0);
                SetFeatureFacing(block, row, col, 0);
                SetSpecialA(block, row, col, false);
                SetSpecialB(block, row, col, false);
            }
        }

        for (var seed = 0; seed < LairSeedsPerBlock; seed++)
        {
            SetLairSeed(block, seed, 0, 0);
        }
    }

    /// <summary>Surrounds a block with solid walls on its +row and +col borders (the edges the block stores).</summary>
    public void WallBlockBorder(int block, int value)
    {
        for (var i = 0; i < BlockSize; i++)
        {
            SetWallA(block, 7, i, value);
            SetWallB(block, i, 7, value);
        }
    }

    // ---------------------------------------------------------------- validation

    public IEnumerable<string> Validate()
    {
        foreach (var (first, second) in FindOverlappingBlocks())
        {
            yield return $"Blocks {first} and {second} overlap.";
        }

        if (!IsEventLayoutValid(out var problem))
        {
            yield return "Event table: " + problem + " It is fixed automatically on save.";
        }

        foreach (var entry in UsedEvents())
        {
            if (entry.Block >= BlockCount || entry.Row >= BlockSize || entry.Column >= BlockSize)
            {
                yield return $"Event {entry.Index} is at an invalid cell (block {entry.Block}, row {entry.Row}, col {entry.Column}).";
            }
            else if (!IsBlockLive(entry.Block))
            {
                yield return $"Event {entry.Index} is in block {entry.Block}, which is not placed on the map.";
            }

            if (!EventSchema.IsKnownOpcode(entry.Opcode))
            {
                yield return $"Event {entry.Index} uses opcode 0x{entry.Opcode:X2}, which the game treats as a no-op.";
            }

            if (entry.Opcode == 7)
            {
                for (var d = 0; d < 4; d++)
                {
                    if (BitPacking.Extract(entry.W2, 8 + (2 * d), 2) == 2
                        && entry.Block < BlockCount && entry.Row < BlockSize && entry.Column < BlockSize
                        && GetWall(entry.Block, entry.Row, entry.Column, d) != 2)
                    {
                        yield return $"Event {entry.Index}: secret door in direction {Directions.Name(d)} is not on a solid (2) wall.";
                    }
                }
            }
        }

        if (Padding != 0)
        {
            yield return $"Padding at +0x438 is 0x{Padding:X4} (zero in every shipped map).";
        }
    }

    // ---------------------------------------------------------------- internals

    private int GetCell(int offset, int width, int block, int row, int col)
    {
        return BitPacking.Get(_data, offset, CheckedCellIndex(block, row, col), width);
    }

    private void SetCell(int offset, int width, int block, int row, int col, int value)
    {
        BitPacking.Set(_data, offset, CheckedCellIndex(block, row, col), width, value);
    }

    private static int CheckedCellIndex(int block, int row, int col)
    {
        CheckBlock(block);
        CheckRange(row, BlockSize, nameof(row));
        CheckRange(col, BlockSize, nameof(col));
        return CellIndex(block, row, col);
    }

    internal void WriteUInt16(int offset, ushort value)
    {
        _data[offset] = (byte)(value & 0xFF);
        _data[offset + 1] = (byte)(value >> 8);
    }

    internal ushort ReadUInt16(int offset) => BitConverter.ToUInt16(_data, offset);

    private static int CheckBlock(int block)
    {
        CheckRange(block, BlockCount, nameof(block));
        return block;
    }

    private static void CheckRange(int value, int count, string name)
    {
        if (value < 0 || value >= count)
        {
            throw new ArgumentOutOfRangeException(name, value, $"Must be between 0 and {count - 1}.");
        }
    }
}

internal readonly struct CellLocation : IEquatable<CellLocation>
{
    public CellLocation(int block, int row, int col)
    {
        Block = block;
        Row = row;
        Col = col;
    }

    public int Block { get; }

    public int Row { get; }

    public int Col { get; }

    public bool Equals(CellLocation other) => Block == other.Block && Row == other.Row && Col == other.Col;

    public override bool Equals(object? obj) => obj is CellLocation other && Equals(other);

    public override int GetHashCode() => (Block * 64) + (Row * 8) + Col;

    public override string ToString() => $"block {Block}, row {Row}, col {Col}";
}

internal readonly struct EdgeLocation
{
    public EdgeLocation(int block, int row, int col, bool planeA)
    {
        Block = block;
        Row = row;
        Col = col;
        PlaneA = planeA;
    }

    public int Block { get; }

    public int Row { get; }

    public int Col { get; }

    public bool PlaneA { get; }
}

internal static class Directions
{
    /// <summary>
    /// 0 = +row, 1 = +col, 2 = -row, 3 = -col. The game turns right from +row to +col, so with +col as east
    /// +row is north (the map canvas draws +row upward by default, matching the 3D view).
    /// </summary>
    private static readonly string[] Names = { "+row (N)", "+col (E)", "-row (S)", "-col (W)" };

    private static readonly string[] Short = { "N", "E", "S", "W" };

    public static string Name(int direction) => Names[direction & 3];

    public static string ShortName(int direction) => Short[direction & 3];

    public static string[] All => (string[])Names.Clone();
}
