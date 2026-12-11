using System;
using System.Collections.Generic;

namespace MapEditor;

/// <summary>One draw call made by the game's maze-view routine.</summary>
internal readonly struct MazeDrawOp
{
    private MazeDrawOp(bool isSprite, int a, int b, int c, int d, int e, int f)
    {
        IsSprite = isSprite;
        Record = a;
        Mode = b;
        Placement = c;
        Slot = a;
        X = b;
        Y = c;
        ClipLeft = d;
        ClipRight = e;
        Frame = f;
    }

    public bool IsSprite { get; }

    /// <summary>MAZEDATA display record to draw (record ops).</summary>
    public int Record { get; }

    /// <summary>0 = copy, otherwise OR into all planes (record ops).</summary>
    public int Mode { get; }

    /// <summary>Record giving the mirrored placement, or 0xFFFF for an unmirrored draw (record ops).</summary>
    public int Placement { get; }

    /// <summary>Maze picture slot (sprite ops); see <see cref="MazeAssets.SlotPictures"/>.</summary>
    public int Slot { get; }

    public int X { get; }

    public int Y { get; }

    public int ClipLeft { get; }

    public int ClipRight { get; }

    /// <summary>1-based PIC frame number (sprite ops).</summary>
    public int Frame { get; }

    public static MazeDrawOp Rec(int record, int mode, int placement) => new MazeDrawOp(false, record, mode, placement, 0, 0, 0);

    public static MazeDrawOp Sprite(int slot, int x, int y, int clipLeft, int clipRight, int frame) =>
        new MazeDrawOp(true, slot, x, y, clipLeft, clipRight, frame);

    public override string ToString() => IsSprite
        ? $"S,{Slot},{X},{Y},{ClipLeft},{ClipRight},{Frame}"
        : $"R,{Record},{Mode},{Placement}";
}

/// <summary>
/// Port of the game's first-person view builder (WMAZE overlay, routine 0x903B and its helpers).
/// It walks up to four cells ahead of the party and emits the MAZEDATA display records and
/// maze pictures the game draws, in the game's order. The work variables live at their DGROUP
/// addresses in a small memory image so the overlapping array accesses of the original behave
/// the same way. See docs/MAZE_RENDERER.md.
/// </summary>
internal sealed class MazeViewBuilder
{
    private const int None = 0xFFFF;

    // Per-depth word tables in WROOT's DGROUP (constant data).
    private static readonly short[] LeftClip = { 0, 104, 128, 144 };      // DS:0x42
    private static readonly short[] RightClip = { 0, 216, 192, 176 };     // DS:0x4A
    private static readonly short[] SpriteX = { 0, 0, 0, -64, 0, 64, -32, 0, 32, -16, 0, 16, 0, -32, 32 }; // DS:0x52

    private readonly byte[] _m = new byte[0x5300];
    private readonly List<MazeDrawOp> _ops = new List<MazeDrawOp>();
    private byte[] _a = Array.Empty<byte>();
    private int _map;
    private int _facing;
    private int _blockCache;
    private int _anim;
    private int _state363E;
    private readonly byte[] _xOffsets = new byte[10 * 0x13A];

    /// <summary>
    /// Sprite metadata per picture slot (SCENARIO type-8 record of the slot's picture, 314 bytes);
    /// the game adds its per-frame x/y offsets to queued sprites.
    /// </summary>
    public void SetSlotMetadata(int slot, byte[]? record)
    {
        Array.Clear(_xOffsets, slot * 0x13A, 0x13A);
        if (record != null)
        {
            Array.Copy(record, 0, _xOffsets, slot * 0x13A, Math.Min(record.Length, 0x13A));
        }
    }

    /// <summary>
    /// Builds the draw list for a party at a local cell facing a direction (0 = +row, 1 = +col, 2 = -row, 3 = -col).
    /// <paramref name="anim"/> is the game's two-step animation counter (DS:0x3646, 0 or 1).
    /// </summary>
    public List<MazeDrawOp> Build(MapRecord map, int block, int row, int col, int facing, int anim = 0, int state363E = 0)
    {
        _a = map.Data;
        _map = map.MapIndex;
        _facing = facing & 3;
        _anim = anim & 1;
        _state363E = state363E;
        Array.Clear(_m, 0, _m.Length);
        _ops.Clear();
        View(block, row, col, OriginCol(block) + col, OriginRow(block) + row);
        return new List<MazeDrawOp>(_ops);
    }

    // ------------------------------------------------------------------ memory helpers

    private int B(int addr) => _m[addr];

    private void SB(int addr, int v) => _m[addr] = (byte)v;

    private int W(int addr) => (short)(_m[addr] | (_m[addr + 1] << 8));

    private void SW(int addr, int v)
    {
        _m[addr] = (byte)v;
        _m[addr + 1] = (byte)(v >> 8);
    }

    private int Depth => W(0x5040);

    private int P1A => W(0x521A);

    private int P1C => W(0x521C);

    private int OriginCol(int block) => _a[MapRecord.OriginColumnOffset + block];

    private int OriginRow(int block) => _a[MapRecord.OriginRowOffset + block];

    private bool SpecialA(int si) => TestBit(MapRecord.SpecialAOffset, si);

    private bool SpecialB(int si) => TestBit(MapRecord.SpecialBOffset, si);

    private bool TestBit(int baseOffset, int index) => (_a[baseOffset + (index >> 3)] & (1 << (index & 7))) != 0;

    /// <summary>WROOT 0x2925: an n-bit field, LSB first, read as a 16-bit word.</summary>
    private int Field(int baseOffset, int index, int bits)
    {
        var bit = index * bits;
        var at = baseOffset + (bit >> 3);
        var word = _a[at] | (at + 1 < _a.Length ? _a[at + 1] << 8 : 0);
        return (word >> (bit & 7)) & ((1 << bits) - 1);
    }

    private static int Mod(int a, int b) => a % b; // C semantics (idiv): sign follows the dividend

    private void Rec(int rec, int mode, int alt) => _ops.Add(MazeDrawOp.Rec(rec & 0xFFFF, mode & 0xFFFF, alt & 0xFFFF));

    private bool OutdoorMap => _map == 10 || _map == 12;

    // ------------------------------------------------------------------ position helpers

    private struct Pos
    {
        public int WCol;
        public int WRow;
        public int Col;
        public int Row;
        public int Block;

        public int Cell => (Block << 6) + (Row << 3) + Col;
    }

    /// <summary>0x7ADE: the block holds the world cell?</summary>
    private bool BlockHolds(int block, int wcol, int wrow)
    {
        var ox = OriginCol(block);
        var oy = OriginRow(block);
        return ox <= wcol && ox + 7 >= wcol && oy <= wrow && oy + 7 >= wrow;
    }

    /// <summary>0x7B1B: find the block holding a world cell (hint, last found, then the rest in a cycle). True = not in the map.</summary>
    private bool Locate(ref Pos p, int wcol, int wrow)
    {
        var found = -1;
        if (BlockHolds(p.Block, wcol, wrow))
        {
            found = p.Block;
        }
        else if (BlockHolds(_blockCache, wcol, wrow))
        {
            found = _blockCache;
        }
        else
        {
            var si = Mod(p.Block + 1, 12);
            while (true)
            {
                if (BlockHolds(si, wcol, wrow))
                {
                    found = si;
                    break;
                }

                si = Mod(si + 1, 12);
                if (si == p.Block)
                {
                    return true;
                }
            }
        }

        p.Col = wcol - OriginCol(found);
        p.Row = wrow - OriginRow(found);
        p.Block = found;
        _blockCache = found;
        return false;
    }

    /// <summary>0x7D0B: move by (lateral, forward) relative to the facing. True = not in the map.</summary>
    private bool Move(ref Pos p, int lateral, int forward)
    {
        switch (_facing)
        {
            case 0: p.WCol += lateral; p.WRow += forward; break;
            case 1: p.WCol += forward; p.WRow -= lateral; break;
            case 2: p.WCol -= lateral; p.WRow -= forward; break;
            default: p.WCol -= forward; p.WRow += lateral; break;
        }

        return Locate(ref p, p.WCol, p.WRow);
    }

    /// <summary>0x7CA6: the -col side of a cell (stored as the +col edge of its -col neighbour).</summary>
    private int WallMinusCol(Pos p)
    {
        if (Locate(ref p, p.WCol - 1, p.WRow))
        {
            return OutdoorMap ? 0 : 2;
        }

        return Field(MapRecord.WallsBOffset, p.Cell, 2);
    }

    /// <summary>0x7C41: the -row side of a cell (stored as the +row edge of its -row neighbour).</summary>
    private int WallMinusRow(Pos p)
    {
        if (Locate(ref p, p.WCol, p.WRow - 1))
        {
            return OutdoorMap ? 0 : 2;
        }

        return Field(MapRecord.WallsAOffset, p.Cell, 2);
    }

    private int WallToward(Pos p, int direction)
    {
        switch (direction & 3)
        {
            case 0: return Field(MapRecord.WallsAOffset, p.Cell, 2);
            case 1: return Field(MapRecord.WallsBOffset, p.Cell, 2);
            case 2: return WallMinusRow(p);
            default: return WallMinusCol(p);
        }
    }

    // ------------------------------------------------------------------ cell classifiers

    /// <summary>0x7D8C: what the party sees on the far side of a cell (side -1/0/+1 = cell to the left/ahead/right).</summary>
    private int Front(Pos p, int side)
    {
        var d = Depth;
        var idx3 = (d * 3) + side + 1;
        if (side != 0 && Move(ref p, side, 0))
        {
            if (OutdoorMap)
            {
                SB(0x5042 + idx3, 1);
                SW(0x504E + (idx3 * 2), 1);
                return 0;
            }

            return 2;
        }

        var si = p.Cell;
        if (SpecialA(si))
        {
            switch (_map)
            {
                case 0:
                case 4:
                case 5:
                case 12:
                    if (_map == 12 && p.Block < 9)
                    {
                        SW(0x504E + (idx3 * 2), 1);
                        break;
                    }

                    SB(0x5066 + idx3, 1);
                    switch (side)
                    {
                        case -1:
                            SB(0x5072 + d, 0);
                            SB(0x507A + d, 0);
                            SB(0x5082 + d, 0);
                            break;
                        case 0:
                            SB(0x508A + d, 0);
                            break;
                        case 1:
                            SB(0x5092 + d, 0);
                            SB(0x509A + d, 0);
                            SB(0x50A2 + d, 0);
                            break;
                    }

                    return 0;
                case 1:
                    SB(0x50AA + idx3, 1);
                    SB(0x5042 + idx3, 1);
                    break;
                case 2:
                case 3:
                case 6:
                case 11:
                case 13:
                    SB(0x50AA + idx3, 1);
                    break;
                case 8:
                case 10:
                    SW(0x504E + (idx3 * 2), 1);
                    break;
            }
        }

        if (SpecialB(si))
        {
            switch (_map)
            {
                case 0: case 1: case 3: case 4: case 6: case 8: case 10: case 11: case 12: case 13:
                    SB(0x5042 + idx3, 1);
                    break;
            }
        }

        var result = WallToward(p, _facing);
        var feature = Field(MapRecord.FeaturesOffset, si, 4);
        var featureFacing = Field(MapRecord.FeatureFacingOffset, si, 2);
        if (featureFacing == _facing || feature == 6 || feature > 12)
        {
            switch (feature)
            {
                case 1: result = 5; break;
                case 2: result = 6; break;
                case 3: result = 8; break;
                case 4: result = 9; break;
                case 5: result = 0xE; break;
                case 6: SW(0x50B6 + (idx3 * 2), 1); break;
                case 7: result = 4; break;
                case 8: result = 7; break;
                case 9: result = 0xA; break;
                case 10: result = 0xB; break;
                case 11: result = 0xC; break;
                case 12: result = 0xD; break;
                case 13: SW(0x504E + (idx3 * 2), 1); break;
                case 14: SB(0x50AA + idx3, 1); break;
                case 15: SB(0x5042 + idx3, 1); break;
            }
        }

        return result;
    }

    /// <summary>0x8175 / 0x8332: what is on the left (turn = 1) or right (turn = 3) side wall of a cell.</summary>
    private int SideWall(Pos p, bool left)
    {
        var si = p.Cell;
        if (SpecialA(si) && (_map == 0 || _map == 4 || _map == 5 || _map == 12))
        {
            if (!(_map == 12 && p.Block <= 8))
            {
                return 0;
            }
        }

        var result = WallToward(p, left ? _facing + 3 : _facing + 1);
        var feature = Field(MapRecord.FeaturesOffset, si, 4);
        var featureFacing = Field(MapRecord.FeatureFacingOffset, si, 2);
        if (Mod(featureFacing + (left ? 1 : 3), 4) == _facing)
        {
            switch (feature)
            {
                case 1: result = 5; break;
                case 2: result = 6; break;
                case 3: result = 8; break;
                case 4: result = 9; break;
                case 7: result = 4; break;
                case 8: result = 7; break;
                case 9: result = 0xA; break;
                case 10: result = 0xB; break;
                case 11: result = 0xC; break;
                case 12: result = 0xD; break;
            }
        }

        return result;
    }

    // ------------------------------------------------------------------ the queue (0x84F1)

    private void Queue(int type, int x, int y, int frame, int a4, int a5, int depth)
    {
        var count = W(0x50CE);
        if (count >= 30)
        {
            return; // the game aborts here (fatal error 0xAAA)
        }

        var e = 0x50D0 + (count * 11);
        SB(e + 8, type);
        SW(e, x);
        SW(e + 2, y);
        if ((type & 0xFF) != 0xFF)
        {
            var meta = (type & 0xFF) * 0x13A;
            SW(e, W(e) + _xOffsets[meta + 6 + ((frame & 0xFF) * 2)]);
            SW(e + 2, W(e + 2) + _xOffsets[meta + 0x39 + (frame & 0xFF)]);
        }

        SB(e + 9, frame);
        SW(e + 4, a4);
        SW(e + 6, a5);
        SB(e + 10, depth);
        SW(0x50CE, count + 1);
    }

    // ------------------------------------------------------------------ drawing helpers

    /// <summary>0x85D0: a cell ahead or to the side (s = 0 left, 1 centre, 2 right) and its far wall of type t.</summary>
    private void DrawCell(int d, int t, int s, int clL, int clR, int[] a)
    {
        int R(int off) => a[(off - 0xE) / 2] + d;
        var idx = (3 * d) + s;
        var q = P1A != 0;
        var p = P1C != 0;
        if (B(0x5042 + idx) == 0)
        {
            Rec(q ? R(0x10) : R(0xE), 1, q ? R(0xE) : None);
        }

        if (d < 3)
        {
            if (t == 2 || t >= 7)
            {
                Rec(p ? R(0x14) : R(0x12), 1, p ? R(0x12) : None);
            }

            switch (t)
            {
                case 1:
                case 3:
                case 4:
                    if (t == 3)
                    {
                        if (s == 1)
                        {
                            if (d == 0 && _state363E > 0)
                            {
                                Queue(2, 0, 0, _state363E + 0xF, clL, clR, d);
                            }
                            else if (d > 0 || _state363E == 0)
                            {
                                Queue(0xFF, R(0x16), None, 0, None, None, d);
                            }
                        }
                        else if (d > 0)
                        {
                            Queue(0xFF, R(0x16), None, 0, None, None, d);
                        }
                    }
                    else if (t == 4 && (d > 0 || s == 1))
                    {
                        Queue(2, SpriteX[(d * 3) + s], 0, d + 0xA, clL, clR, d);
                    }

                    Queue(0xFF, R(0x18), R(0x1C), 0, R(0x1A), R(0x1E), d);
                    Queue(0xFF, R(0x20), R(0x24), 0, R(0x22), R(0x26), d);
                    if (d > 0 || s == 1)
                    {
                        Queue(2, SpriteX[(d * 3) + s], 0, d + 0xD, clL, clR, d + 1);
                    }

                    break;
                case 5:
                    Rec(p ? R(0x2A) : R(0x28), 1, p ? R(0x28) : None);
                    break;
                case 6:
                    Rec(p ? R(0x2E) : R(0x2C), 1, p ? R(0x2C) : None);
                    break;
                case 7:
                    Rec(p ? R(0x32) : R(0x30), 0, None);
                    break;
                case 8:
                    if (d > 0 || s == 1)
                    {
                        Queue(1, SpriteX[(d * 3) + s], 0, ((p && d < 2) ? 0x12 : 0) + (2 * d) + _anim + 1, clL, clR, d);
                    }

                    break;
                case 9:
                    if (d > 0 || s == 1)
                    {
                        Queue(2, SpriteX[(d * 3) + s], 0, d + 1, clL, clR, d);
                    }

                    break;
                case 10:
                case 11:
                case 12:
                case 13:
                    Rec(p ? R(0x36) : R(0x34), 0, p ? R(0x34) : None);
                    if (t == 11)
                    {
                        Rec(p ? R(0x3A) : R(0x38), 0, p ? R(0x38) : None);
                    }
                    else if (t == 12)
                    {
                        Rec(p ? R(0x3E) : R(0x3C), 0, p ? R(0x3C) : None);
                    }
                    else if (t == 13)
                    {
                        Rec(R(0x40), 0, None);
                    }

                    break;
                case 14:
                    if (d == 0 && s == 1)
                    {
                        Rec(0x158, 0, p ? 0x158 : None);
                    }

                    break;
            }
        }

        DrawFloorCeiling(d, s, R(0x42), R(0x44), R(0x46), R(0x48));
    }

    /// <summary>Common tail of 0x85D0 and 0x8D07: the floor/ceiling pieces of a cell (unless suppressed).</summary>
    private void DrawFloorCeiling(int d, int s, int r1, int r2, int r3, int r4)
    {
        var idx = (3 * d) + s;
        var q = P1A != 0;
        if (B(0x50AA + idx) != 0)
        {
            return;
        }

        if (W(0x504E + (idx * 2)) == 0)
        {
            Rec(q ? r2 : r1, 1, q ? r1 : None);
            if (d == 1 && s == 1 && W(0x50B6 + 8) == 1)
            {
                Rec(0x159, 0, q ? 0x159 : None);
            }
        }
        else
        {
            var q2 = Mod(P1A + _anim, 2) != 0;
            Rec(q2 ? r4 : r3, 1, q2 ? r3 : None);
        }
    }

    /// <summary>0x8B18: a side wall of the cell at depth d.</summary>
    private void DrawSideWall(int d, int t, int f8Base, int f9Base, int[] a)
    {
        int R(int off) => a[(off - 0xC) / 2] + d;
        var p = P1A != 0;
        if ((d == 3 && t != 0) || t == 2 || t >= 7)
        {
            Rec(p ? R(0xE) : R(0xC), 1, p ? R(0xC) : None);
        }

        if (d >= 3)
        {
            return;
        }

        switch (t)
        {
            case 1:
            case 3:
            case 4:
                Rec(p ? R(0x12) : R(0x10), 1, p ? R(0x10) : None);
                if (t == 3)
                {
                    Rec(R(0x14), 0, None);
                }
                else if (t == 4)
                {
                    Rec(R(0x16), 0, None);
                }

                break;
            case 5:
            case 6:
                Rec(p ? R(0x1A) : R(0x18), 1, p ? R(0x18) : None);
                break;
            case 7:
                Rec(p ? R(0x1E) : R(0x1C), 0, p ? R(0x1C) : None);
                break;
            case 8:
                Queue(1, 0, 0, (2 * d) + f8Base + _anim, 0x48, 0xF8, d);
                break;
            case 9:
                Queue(2, 0, 0, d + f9Base, 0x48, 0xF8, d);
                break;
            case 10:
            case 11:
            case 12:
            case 13:
                Rec(p ? R(0x22) : R(0x20), 0, p ? R(0x20) : None);
                break;
        }
    }

    /// <summary>0x8D07: the open cell beyond a side opening.</summary>
    private void DrawOpenSide(int d, int s, int r8, int rA, int rC, int rE, int r10, int r12)
    {
        var idx = (3 * d) + s;
        var q = P1A != 0;
        if (B(0x5042 + idx) == 0)
        {
            Rec(q ? rA + d : r8 + d, 1, q ? r8 + d : None);
        }

        DrawFloorCeiling(d, s, rC + d, rE + d, r10 + d, r12 + d);
    }

    // ------------------------------------------------------------------ 0x903B

    private static readonly int[] CentreCell =
        { 0x7A, 0x7A, 0, 0, 0x5B, 0x17, 0x17, 0x1A, 0x1A, 0x1D, 0x20, 0x20, 0x1D, 0xB2, 0xB2, 0xC7, 0xC7, 0xF2, 0x101, 0x116, 0x116, 0x12B, 0x12B, 0x13A, 0x13A, 0x149, 0x96, 0x96, 0xD6, 0xD6 };
    private static readonly int[] LeftWall = { 0xF, 0x13, 0x53, 0x57, 0x6A, 0x72, 0xC1, 0xC4, 0x110, 0x113, 0x125, 0x128 };
    private static readonly int[] RightWall = { 0x13, 0xF, 0x57, 0x53, 0x6E, 0x76, 0xC4, 0xC1, 0x113, 0x110, 0x128, 0x125 };
    private static readonly int[] LeftCellNear =
        { 0x82, 0x8E, 3, 0xC, 0x5E, 0x23, 0x3E, 0x29, 0x44, 0x2F, 0x50, 0x35, 0x4A, 0xB5, 0xBE, 0xCA, 0xD3, 0xF5, 0x104, 0x119, 0x122, 0x12E, 0x137, 0x13D, 0x146, 0x14C, 0x9E, 0xAA, 0xDE, 0xEA };
    private static readonly int[] LeftCellFar =
        { 0x86, 0x8A, 6, 9, 0x61, 0x26, 0x3B, 0x2C, 0x41, 0x32, 0x4D, 0x38, 0x47, 0xB8, 0xBB, 0xCD, 0xD0, 0xF8, 0x107, 0x11C, 0x11F, 0x131, 0x134, 0x140, 0x143, 0x14F, 0xA2, 0xA6, 0xE2, 0xE6 };
    private static readonly int[] RightCellNear =
        { 0x8A, 0x86, 9, 6, 0x64, 0x3B, 0x26, 0x41, 0x2C, 0x47, 0x38, 0x4D, 0x32, 0xBB, 0xB8, 0xD0, 0xCD, 0xFB, 0x10A, 0x11F, 0x11C, 0x134, 0x131, 0x143, 0x140, 0x152, 0xA6, 0xA2, 0xE6, 0xE2 };
    private static readonly int[] RightCellFar =
        { 0x8E, 0x82, 0xC, 3, 0x67, 0x3E, 0x23, 0x44, 0x29, 0x4A, 0x35, 0x50, 0x2F, 0xBE, 0xB5, 0xD3, 0xCA, 0xFE, 0x10D, 0x122, 0x119, 0x137, 0x12E, 0x146, 0x13D, 0x155, 0xAA, 0x9E, 0xEA, 0xDE };

    private void View(int block, int row, int col, int wcol, int wrow)
    {
        _blockCache = 0;
        var pos = new Pos { WCol = wcol, WRow = wrow, Col = col, Row = row, Block = block };
        if (SpecialA(pos.Cell) && (_map == 0 || _map == 4 || _map == 5))
        {
            StatusIcons(); // dark cell: only the status icons are drawn
            return;
        }

        for (var i = 0; i < 4; i++)
        {
            SB(0x508A + i, 1);
            SB(0x5072 + i, 1);
            SB(0x507A + i, 1);
            SB(0x5092 + i, 1);
            SB(0x509A + i, 1);
            SB(0x5082 + i, 1);
            SB(0x50A2 + i, 1);
        }

        SB(0x5072, 0);
        SB(0x509A, 0);
        SB(0x5082, 0);
        SB(0x5083, 0);
        SB(0x50A2, 0);
        SB(0x50A3, 0);

        // Step back one cell; the step uses a copy of the block, as the game does.
        var back = pos;
        Move(ref back, 0, -1);
        pos.WCol = back.WCol;
        pos.WRow = back.WRow;
        pos.Col = back.Col;
        pos.Row = back.Row;

        SW(0x521E, 4);
        SW(0x521A, Mod(wcol + wrow + _facing, 2));
        for (SW(0x5040, 0); Depth < W(0x521E); SW(0x5040, Depth + 1))
        {
            var d = Depth;
            SW(0x521C, Mod(wcol + wrow + _facing + d, 2));
            if (Move(ref pos, 0, 1))
            {
                if (OutdoorMap)
                {
                    SB(0x5043 + (d * 3), 1);
                    SW(0x5050 + (d * 6), 1);
                    SW(0x5220, 0);
                    SW(0x5222, 0);
                    SW(0x5224, 0);
                }
                else
                {
                    SW(0x5220, 2);
                    SW(0x5222, 2);
                    SW(0x5224, 2);
                }
            }
            else
            {
                SW(0x5220, Front(pos, 0));
                SW(0x5222, SideWall(pos, true));
                SW(0x5224, SideWall(pos, false));
            }

            SW(0x5226, Front(pos, -1));
            SW(0x5228, Front(pos, 1));

            if (B(0x508A + d) == 1)
            {
                DrawCell(d, W(0x5220), 1, 0x48, 0xF8, CentreCell);
            }

            ClearAfterFront(d, W(0x5220));
            if (B(0x508A + d) == 1)
            {
                DrawSideWall(d, W(0x5222), 7, 4, LeftWall);
            }

            if (W(0x5222) != 0 || B(0x5066 + (3 * d) + 1) == 1)
            {
                SB(0x507A + d, 0);
                SB(0x5073 + d, 0);
                SB(0x5084 + d, 0);
            }

            if (B(0x508A + d) == 1)
            {
                DrawSideWall(d, W(0x5224), 0xD, 7, RightWall);
            }

            if (W(0x5224) != 0 || B(0x5066 + (3 * d) + 1) == 1)
            {
                SB(0x5092 + d, 0);
                SB(0x509B + d, 0);
                SB(0x50A4 + d, 0);
            }

            if (B(0x5082 + d) == 1)
            {
                DrawOpenSide(d, 0, 0x7E, 0x92, 0x9A, 0xAE, 0xDA, 0xEE);
            }

            if (B(0x5072 + d) == 1)
            {
                DrawCell(d, W(0x5226), 0, 0x48, LeftClip[d], LeftCellNear);
            }

            var t = W(0x5226);
            if (t == 2 || t >= 5 || B(0x5066 + (3 * d)) == 1)
            {
                SB(0x5083 + d, 0);
            }

            if (B(0x507A + d) == 1)
            {
                DrawCell(d, W(0x5226), 0, LeftClip[d], 0xF8, LeftCellFar);
            }

            if (t == 2 || t >= 5 || B(0x5066 + (3 * d)) == 1)
            {
                SB(0x5073 + d, 0);
                SB(0x5084 + d, 0);
            }

            if (B(0x5092 + d) == 1)
            {
                DrawCell(d, W(0x5228), 2, 0x48, RightClip[d], RightCellNear);
            }

            t = W(0x5228);
            if (t == 2 || t >= 5 || B(0x5068 + (3 * d)) == 1)
            {
                SB(0x509B + d, 0);
                SB(0x50A4 + d, 0);
            }

            if (B(0x509A + d) == 1)
            {
                DrawCell(d, W(0x5228), 2, RightClip[d], 0xF8, RightCellFar);
            }

            if (t == 2 || t >= 5 || B(0x5068 + (3 * d)) == 1)
            {
                SB(0x50A3 + d, 0);
            }

            if (B(0x50A2 + d) == 1)
            {
                DrawOpenSide(d, 2, 0x92, 0x7E, 0xAE, 0x9A, 0xEE, 0xDA);
            }
        }

        // Draw the queued wall decorations and pictures, farthest first.
        var count = W(0x50CE);
        for (var d = W(0x521E); d >= 0; d--)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                var e = 0x50D0 + (i * 11);
                SW(0x521C, Mod(B(e + 10) + wcol + wrow + _facing, 2));
                if (B(e + 10) != d || B(e + 8) != 0xFF)
                {
                    continue;
                }

                var p = P1C != 0;
                for (var k = 0; k < 2; k++)
                {
                    var main = W(e + (2 * k));
                    var alt = W(e + 4 + (2 * k));
                    if (main == -1)
                    {
                        continue;
                    }

                    if (alt != -1)
                    {
                        Rec(p ? alt : main, B(e + 9), p ? main : None);
                    }
                    else
                    {
                        Rec(main, B(e + 9), None);
                    }
                }
            }

            for (var i = count - 1; i >= 0; i--)
            {
                var e = 0x50D0 + (i * 11);
                if (B(e + 10) != d || B(e + 8) == 0xFF)
                {
                    continue;
                }

                _ops.Add(MazeDrawOp.Sprite(B(e + 8), W(e), W(e + 2), W(e + 4) & 0xFFFF, W(e + 6) & 0xFFFF, B(e + 9)));
            }
        }

        StatusIcons();
    }

    /// <summary>
    /// 0x8F79: the six spell-status icons above the maze window, drawn in their "inactive" state
    /// (the editor has no active spells; an active one would add an animation/facing offset).
    /// </summary>
    private void StatusIcons()
    {
        foreach (var record in new[] { 0x169, 0x15D, 0x163, 0x15A, 0x160, 0x166 })
        {
            Rec(record, 0, None);
        }
    }

    /// <summary>0x8DF6: a blocked or dark cell ahead hides everything behind it.</summary>
    private void ClearAfterFront(int d, int t)
    {
        if (t == 2 || t >= 5 || B(0x5066 + (3 * d) + 1) == 1)
        {
            foreach (var a in new[] { 0x508B, 0x508C, 0x508D, 0x507B, 0x5093, 0x5074, 0x507C, 0x5094, 0x509C })
            {
                SB(a + d, 0);
            }

            if (d + 3 < W(0x521E))
            {
                SW(0x521E, d + 3);
            }
        }
    }
}
