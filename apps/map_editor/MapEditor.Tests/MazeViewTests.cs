using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace MapEditor.Tests;

[TestFixture]
public sealed class MazeViewTests
{
    private static readonly int[] StatusIcons = { 0x169, 0x15D, 0x163, 0x15A, 0x160, 0x166 };

    private static MapRecord OpenMap()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.SetOriginColumn(0, 100);
        map.SetOriginRow(0, 100);
        return map;
    }

    private static List<MazeDrawOp> Build(MapRecord map, int row, int col, int facing, int anim = 0) =>
        new MazeViewBuilder().Build(map, 0, row, col, facing, anim);

    [Test]
    public void Build_EndsWithTheStatusIcons()
    {
        var ops = Build(OpenMap(), 2, 3, 0);
        Assert.That(ops.Skip(ops.Count - 6).Select(o => o.Record), Is.EqualTo(StatusIcons));
        Assert.That(ops.Any(o => o.IsSprite), Is.False);
    }

    [Test]
    public void Build_DarkCell_DrawsOnlyTheStatusIcons()
    {
        var map = OpenMap();
        BitPacking.Set(map.Data, MapRecord.SpecialAOffset, MapRecord.CellIndex(0, 2, 3), 1, 1);
        var ops = Build(map, 2, 3, 0);
        Assert.That(ops.Select(o => o.Record), Is.EqualTo(StatusIcons));
    }

    [Test]
    public void Build_WallAhead_DrawsTheNearWallAndHidesTheCorridorBehind()
    {
        var open = Build(OpenMap(), 2, 3, 0);
        var map = OpenMap();
        map.SetWallA(0, 2, 3, 2);
        var walled = Build(map, 2, 3, 0);

        // Wall type 2 at depth 0 draws display record 0 (centre wall), mirrored on odd squares.
        Assert.That(walled.Any(o => !o.IsSprite && o.Record == 0 && o.Mode == 1), Is.True);
        Assert.That(walled.Count, Is.LessThan(open.Count));
    }

    [Test]
    public void Build_SconceFacingTheParty_QueuesTheSconcePicture()
    {
        var map = OpenMap();
        BitPacking.Set(map.Data, MapRecord.FeaturesOffset, MapRecord.CellIndex(0, 3, 3), 4, 3);
        BitPacking.Set(map.Data, MapRecord.FeatureFacingOffset, MapRecord.CellIndex(0, 3, 3), 2, 0);
        var ops = Build(map, 2, 3, 0, anim: 1);

        // One cell ahead (depth 1), centre: slot 1 (MON01.PIC), frame 2*depth + anim + 1, offset 0x12 on odd squares.
        var sprite = ops.Single(o => o.IsSprite);
        Assert.That(sprite.Slot, Is.EqualTo(1));
        // Square parity (world col 103 + row 102 + facing 0 + depth 1) is even here, so no 0x12 offset.
        Assert.That(sprite.Frame, Is.EqualTo((2 * 1) + 1 + 1));
        Assert.That((sprite.ClipLeft, sprite.ClipRight), Is.EqualTo((0x48, 0xF8)));
    }

    [Test]
    public void Build_TurningChangesTheView()
    {
        var map = OpenMap();
        map.SetWallB(0, 2, 3, 2);
        var north = Build(map, 2, 3, 0).Select(o => o.ToString()).ToList();
        var east = Build(map, 2, 3, 1).Select(o => o.ToString()).ToList();
        Assert.That(east, Is.Not.EqualTo(north));
    }

    private static byte[] OnePixelMazeData()
    {
        // 1 tile (1 byte x 1 row), 1 display record at screen byte column 9, row 4.
        return new byte[]
        {
            1, 0, 1, 0,
            0, 0, 0, 1, 1,          // tile: segment 0, column 0, width 1 byte, height 1
            0, 9, 4, 0, 1,          // record: tile 0, x 9, y 4, skip 0, count 1
            0x80, 0x00, 0x00, 0x80, // planes 0-3 of the tile's single byte
        };
    }

    [Test]
    public void RenderScreen_DrawsADisplayRecord()
    {
        var assets = new MazeAssets(OnePixelMazeData());
        var screen = assets.RenderScreen(new[] { MazeDrawOp.Rec(0, 0, 0xFFFF) });
        Assert.That(screen[(4 * 320) + 72], Is.EqualTo(9)); // planes 0 and 3
        Assert.That(screen[(4 * 320) + 73], Is.EqualTo(0));
    }

    [Test]
    public void RenderScreen_MirroredRecordReversesTheBits()
    {
        var assets = new MazeAssets(OnePixelMazeData());
        var screen = assets.RenderScreen(new[] { MazeDrawOp.Rec(0, 0, 0) });
        Assert.That(screen[(4 * 320) + 72], Is.EqualTo(0));
        Assert.That(screen[(4 * 320) + 79], Is.EqualTo(9));
    }

    [Test]
    public void DecodePicture_ReadsFrameRecordsFromOffsetZero()
    {
        var raw = new List<byte>();
        var header = new byte[24];
        header[0] = 24;   // frame 0 pixel data offset == header length (one frame)
        header[2] = 1;    // 1 tile wide
        header[3] = 1;    // 1 tile high
        header[4] = 1;    // tile 0 present
        var tile = new byte[32];
        tile[0] = 0xFF;   // plane 0, row 0
        tile[8 + 1] = 0x80; // plane 1, row 1, first pixel
        var data = header.Concat(tile).ToArray();
        raw.Add((byte)data.Length);
        raw.AddRange(data);
        raw.Add(0);

        var frames = MazeAssets.DecodePicture(raw.ToArray());
        Assert.That(frames, Has.Length.EqualTo(1));
        var f = frames[0]!;
        Assert.That((f.Width, f.Height), Is.EqualTo((8, 8)));
        Assert.That(f.Pixels[0], Is.EqualTo(1));
        Assert.That(f.Pixels[8], Is.EqualTo(2));
        Assert.That(f.Pixels[9], Is.EqualTo(0));
    }

    [Test]
    public void Build_RandomMapsAllMapNumbers_FinishesForEveryCellAndFacing()
    {
        var builder = new MazeViewBuilder();
        var assets = new MazeAssets(OnePixelMazeData());
        for (var m = 0; m < 16; m++)
        {
            var map = new MapRecord(m, TestData.RandomBytes(MapRecord.Size, 100 + m));
            for (var cell = 0; cell < MapRecord.CellCount; cell += 7)
            {
                for (var facing = 0; facing < 4; facing++)
                {
                    var ops = builder.Build(map, cell / 64, (cell / 8) % 8, cell % 8, facing, cell & 1, m % 3);
                    Assert.That(ops, Is.Not.Empty);
                    assets.RenderScreen(ops);
                }
            }
        }
    }

    [Test]
    public void DecodePicture_And_RenderScreen_SurviveCorruptInput()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var raw = TestData.RandomBytes(64 + (seed * 37), seed);
            Assert.DoesNotThrow(() => MazeAssets.DecodePicture(raw));
        }

        // Random tile sizes go up to 255x255 bytes, so keep the drawing part short.
        for (var seed = 0; seed < 12; seed++)
        {
            var maze = TestData.RandomBytes(4000 + seed, seed);
            maze[0] = (byte)(seed % 40);
            maze[1] = 0;
            maze[2] = (byte)(seed % 50);
            maze[3] = 0;
            var assets = new MazeAssets(maze);
            var ops = new List<MazeDrawOp>();
            for (var r = 0; r < 20; r++)
            {
                ops.Add(MazeDrawOp.Rec(r, r & 1, (r % 3) == 0 ? 0xFFFF : r / 2));
            }

            Assert.DoesNotThrow(() => assets.RenderScreen(ops));
        }
    }
}
