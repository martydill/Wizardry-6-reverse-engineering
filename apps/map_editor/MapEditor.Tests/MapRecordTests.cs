using System.Linq;
using NUnit.Framework;

namespace MapEditor.Tests;

[TestFixture]
public sealed class MapRecordTests
{
    [Test]
    public void CellFields_UseDocumentedOffsets()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);

        map.SetWallA(0, 0, 1, 3);
        Assert.That(map.Data[0x060], Is.EqualTo(0b0000_1100));

        map.SetWallB(1, 0, 0, 2);
        Assert.That(map.Data[0x120 + 16], Is.EqualTo(2));

        map.SetFeature(0, 0, 1, 0xB);
        Assert.That(map.Data[0x1F8], Is.EqualTo(0xB0));

        map.SetFeatureFacing(0, 0, 0, 3);
        Assert.That(map.Data[0x378], Is.EqualTo(3));

        map.SetSpecialA(0, 0, 7, true);
        Assert.That(map.Data[0x43A], Is.EqualTo(0x80));

        map.SetSpecialB(0, 1, 0, true);
        Assert.That(map.Data[0x49A + 1], Is.EqualTo(0x01));

        map.SetOriginColumn(2, 40);
        map.SetOriginRow(2, 41);
        Assert.That(map.Data[0x1E0 + 2], Is.EqualTo(40));
        Assert.That(map.Data[0x1EC + 2], Is.EqualTo(41));
    }

    [Test]
    public void EncounterTables_AreTableRowTierBytes()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.SetEncounterMonster(2, 3, 1, 77);
        Assert.That(map.Data[(2 * 12) + (3 * 3) + 1], Is.EqualTo(77));
        Assert.That(map.GetEncounterMonster(2, 3, 1), Is.EqualTo(77));
    }

    [Test]
    public void BlockEncounterSelection_PacksNibbles()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.SetBlockFirstTable(3, 5);
        map.SetBlockSecondTable(3, 7);
        map.SetBlockFirstTableChance(3, 60);
        Assert.That(map.Data[0x52A + 3], Is.EqualTo(0x75));
        Assert.That(map.Data[0x536 + 3], Is.EqualTo(60));
        Assert.That(map.GetBlockFirstTable(3), Is.EqualTo(5));
        Assert.That(map.GetBlockSecondTable(3), Is.EqualTo(7));
    }

    [Test]
    public void LairSeeds_ArePackedThreeBitPairs_AndZeroMeansNone()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.SetLairSeed(1, 2, 5, 6);
        Assert.That(BitPacking.Get(map.Data, 0x4FA, 7, 3), Is.EqualTo(5));
        Assert.That(BitPacking.Get(map.Data, 0x512, 7, 3), Is.EqualTo(6));
        Assert.That(map.IsLairSeedActive(1, 2), Is.True);
        Assert.That(map.IsLairSeedActive(1, 3), Is.False);
    }

    [Test]
    public void ComputeLairCells_FloodsThroughOpenEdgesOnly()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.SetOriginColumn(0, 10);
        // Wall off column 0..1 from the rest with solid +col walls on column 1.
        for (var row = 0; row < 8; row++)
        {
            map.SetWallB(0, row, 1, 2);
        }

        map.SetLairSeed(0, 0, 1, 3);
        var lair = map.ComputeLairCells();
        Assert.That(lair[MapRecord.CellIndex(0, 0, 0)], Is.True);
        Assert.That(lair[MapRecord.CellIndex(0, 7, 1)], Is.True);
        Assert.That(lair[MapRecord.CellIndex(0, 0, 2)], Is.False);
        Assert.That(lair.Count(x => x), Is.EqualTo(16));
    }

    [Test]
    public void GetWall_ReadsNegativeSidesFromWorldNeighbour_AcrossBlocks()
    {
        var map = TestData.TwoBlockWorld().Maps[0];
        map.SetWallB(0, 3, 7, 3);
        Assert.That(map.GetWall(1, 3, 0, 3), Is.EqualTo(3));

        Assert.That(map.SetWall(1, 4, 0, 3, 1), Is.True);
        Assert.That(map.GetWallB(0, 4, 7), Is.EqualTo(1));
    }

    [Test]
    public void GetWall_ReturnsOutOfBoundsValue_WhenNoBlockHoldsNeighbour()
    {
        var map = TestData.TwoBlockWorld().Maps[0];
        Assert.That(map.GetWall(0, 0, 0, 2), Is.EqualTo(2));
        Assert.That(map.SetWall(0, 0, 0, 2, 1), Is.False);

        var water = new MapRecord(10, new byte[MapRecord.Size]);
        water.SetOriginColumn(0, 100);
        Assert.That(water.OutOfBoundsWallValue, Is.EqualTo(0));
    }

    [Test]
    public void Step_FindsNeighbourInAdjacentBlock()
    {
        var map = TestData.TwoBlockWorld().Maps[0];
        var next = map.Step(new CellLocation(0, 2, 7), 1);
        Assert.That(next, Is.EqualTo(new CellLocation(1, 2, 0)));
    }

    [Test]
    public void FindOverlappingBlocks_ReportsLiveOverlaps()
    {
        var map = TestData.TwoBlockWorld().Maps[0];
        Assert.That(map.FindOverlappingBlocks(), Is.Empty);
        map.SetOriginColumn(1, 104);
        Assert.That(map.FindOverlappingBlocks().Single(), Is.EqualTo((0, 1)));
    }

    [Test]
    public void IsBlockLive_IsFalse_ForEmptyBlockAtOrigin()
    {
        var map = TestData.TwoBlockWorld().Maps[0];
        Assert.That(map.IsBlockLive(5), Is.False);
        map.SetSpecialA(5, 1, 1, true);
        Assert.That(map.IsBlockLive(5), Is.False);
        map.SetFeature(5, 0, 0, 3);
        Assert.That(map.IsBlockLive(5), Is.True);
    }
}
