using System.IO;
using System.Linq;
using NUnit.Framework;

namespace MapEditor.Tests;

[TestFixture]
public sealed class MapDocumentTests
{
    [Test]
    public void DetectKind_RecognisesNewgameSavegameAndScenario()
    {
        Assert.That(MapDocument.DetectKind("NEWGAME.DBS", 0xC2C0), Is.EqualTo(MapFileKind.World));
        Assert.That(MapDocument.DetectKind("SAVEGAME.DBS", 0xC2C0 + (3 * 0x1B0)), Is.EqualTo(MapFileKind.World));
        Assert.That(MapDocument.DetectKind("SCENARIO.DBS", 0x20000), Is.EqualTo(MapFileKind.Scenario));
        Assert.That(() => MapDocument.DetectKind("X.DBS", 100), Throws.InstanceOf<InvalidDataException>());
    }

    [Test]
    public void Layout_MatchesDocumentedOffsets()
    {
        Assert.That(MapDocument.WorldMapsOffset, Is.EqualTo(0x19E));
        Assert.That(MapDocument.PartyStateOffset, Is.EqualTo(0xC27E));
        Assert.That(MapDocument.WorldFileSize, Is.EqualTo(0xC2C0));
        Assert.That(MapDocument.ScenarioMinimumSize, Is.EqualTo(0x154E8));
    }

    [Test]
    public void SaveWithoutChanges_IsByteIdentical_ForValidTables()
    {
        var bytes = new byte[MapDocument.WorldFileSize + (2 * 0x1B0)];
        new System.Random(3).NextBytes(bytes);
        var original = MapDocument.FromBytes(bytes, MapFileKind.World);
        // Make every event table valid so normalisation is a no-op, as in shipped data.
        foreach (var map in original.Maps)
        {
            for (var i = 0; i < MapRecord.EventCount; i++)
            {
                map.GetEvent(i).Write(EventData.Empty);
            }

            map.RebuildFirstEventIndex();
        }

        var expected = original.CurrentBytes();
        var document = MapDocument.FromBytes(expected, MapFileKind.World);
        Assert.That(document.ToBytes(), Is.EqualTo(expected));
    }

    [Test]
    public void Save_WritesMapEditsAtRecordOffset_AndKeepsTrailingBytes()
    {
        var path = Path.GetTempFileName();
        try
        {
            var bytes = TestData.RandomBytes(MapDocument.WorldFileSize + 0x1B0, 11);
            File.WriteAllBytes(path, bytes);
            var document = MapDocument.Load(path, MapFileKind.World);
            document.Maps[3].SetOriginColumn(4, 0xAB);
            document.Save(path, keepBackup: false);

            var saved = File.ReadAllBytes(path);
            Assert.That(saved.Length, Is.EqualTo(bytes.Length));
            Assert.That(saved[0x19E + (3 * 0xC0E) + 0x1E0 + 4], Is.EqualTo(0xAB));
            Assert.That(saved.Skip(MapDocument.PartyStateOffset), Is.EqualTo(bytes.Skip(MapDocument.PartyStateOffset)));
            Assert.That(saved.Take(0x19E), Is.EqualTo(bytes.Take(0x19E)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Save_KeepsBackupOfOriginal()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, new byte[MapDocument.WorldFileSize]);
            var document = MapDocument.Load(path, MapFileKind.World);
            document.Maps[0].SetOriginRow(0, 9);
            document.Save(path);
            Assert.That(File.Exists(path + ".bak"), Is.True);
            Assert.That(File.ReadAllBytes(path + ".bak").All(b => b == 0), Is.True);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    [Test]
    public void ScenarioDocument_ReadsMapsAt0x9408()
    {
        var bytes = new byte[MapDocument.ScenarioMinimumSize + 100];
        bytes[0x9408 + MapRecord.OriginColumnOffset] = 42;
        var document = MapDocument.FromBytes(bytes, MapFileKind.Scenario);
        Assert.That(document.Maps[0].GetOriginColumn(0), Is.EqualTo(42));
        Assert.That(document.Header, Is.Null);
        Assert.That(document.Party, Is.Null);
    }

    [Test]
    public void ScenarioDocument_StoresChunkAAndChunkBAsSeparateRecordTypes()
    {
        var bytes = new byte[MapDocument.ScenarioMinimumSize];
        bytes[0x9408 + (3 * 0x542) + MapRecord.OriginRowOffset] = 7;
        bytes[0xE828 + (3 * 0x6CC) + 0x360] = 0x10; // map 3, event 0 opcode
        var document = MapDocument.FromBytes(bytes, MapFileKind.Scenario);

        Assert.That(document.Maps[3].GetOriginRow(0), Is.EqualTo(7));
        Assert.That(document.Maps[3].GetEvent(0).Opcode, Is.EqualTo(0x10));

        document.Maps[3].GetEvent(0).W0 = 0x1234;
        var saved = document.CurrentBytes();
        Assert.That(saved[0xE828 + (3 * 0x6CC)], Is.EqualTo(0x34));
        Assert.That(saved[0xE828 + (3 * 0x6CC) + 1], Is.EqualTo(0x12));
    }

    [Test]
    public void ToBytes_LeavesAllZeroMapSlotsUnchanged()
    {
        var document = MapDocument.CreateBlankWorld();
        Assert.That(document.ToBytes().All(b => b == 0), Is.True);
    }

    [Test]
    public void Restore_PutsSnapshotBack_IntoExistingViews()
    {
        var document = TestData.TwoBlockWorld();
        var snapshot = document.CurrentBytes();
        var map = document.Maps[0];
        map.SetFeature(0, 1, 1, 4);
        document.Party!.CurrentMap = 5;

        document.Restore(snapshot);
        Assert.That(map.GetFeature(0, 1, 1), Is.EqualTo(0));
        Assert.That(document.Party.CurrentMap, Is.EqualTo(0));
    }

    [Test]
    public void HeaderAndParty_ReadDocumentedFields()
    {
        var document = MapDocument.CreateBlankWorld();
        document.Header!.SetMapFlag(2, 9, true);
        document.Header.SetGlobalFlag(10, true);
        document.Header.SetNpcState(3, 0x1234);
        document.Header.InstallPath = "C:\\BANE\\";
        document.Party!.GameClock = 0x00012345;
        document.Party.SetEffectPower(5, 7);

        var bytes = document.CurrentBytes();
        Assert.That(bytes[20 + 1], Is.EqualTo(0x02));
        Assert.That(bytes[0xA0 + 1], Is.EqualTo(0x04));
        Assert.That(bytes[0xA8 + 6], Is.EqualTo(0x34));
        Assert.That(bytes[0x148], Is.EqualTo((byte)'C'));
        Assert.That(bytes[0xC27E + 28], Is.EqualTo(0x45));
        Assert.That(bytes[0xC27E + 30], Is.EqualTo(0x01));
        Assert.That(bytes[0xC27E + (31 * 2)], Is.EqualTo(7));
    }

    [Test]
    public void PlaceParty_SetsWorldAndLocalCoordinates()
    {
        var document = TestData.TwoBlockWorld();
        document.Party!.PlaceParty(document.Maps[0], new CellLocation(1, 2, 3), 1);
        Assert.That(document.Party.WorldColumn, Is.EqualTo(111));
        Assert.That(document.Party.WorldRow, Is.EqualTo(52));
        Assert.That(document.Party.Block, Is.EqualTo(1));
        Assert.That(document.Validate().Where(v => v.StartsWith("Party: world")), Is.Empty);
    }

    [Test]
    public void ImportMap_Throws_WhenRecordHasWrongSize()
    {
        var document = MapDocument.CreateBlankWorld();
        Assert.That(() => document.ImportMap(0, new byte[10]), Throws.InstanceOf<InvalidDataException>());
    }
}
