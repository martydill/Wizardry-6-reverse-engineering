using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace CharacterRosterEditor.Tests;

[TestFixture]
public sealed class LookupTablesTests
{
    [TestCase(0, "Fighter")]
    [TestCase(1, "Mage")]
    [TestCase(2, "Priest")]
    [TestCase(3, "Thief")]
    [TestCase(4, "Ranger")]
    [TestCase(5, "Alchemist")]
    [TestCase(6, "Bard")]
    [TestCase(7, "Psionic")]
    [TestCase(8, "Valkyrie")]
    [TestCase(9, "Bishop")]
    [TestCase(10, "Lord")]
    [TestCase(11, "Samurai")]
    [TestCase(12, "Monk")]
    [TestCase(13, "Ninja")]
    public void Classes_MatchFormatSpec(int id, string name)
    {
        Assert.That(LookupTables.Classes[(byte)id], Is.EqualTo(name));
    }

    [Test]
    public void Races_MatchFormatSpec_AndLeaveUnusedIdsUnmapped()
    {
        var expected = new[] { "Human", "Elf", "Dwarf", "Gnome", "Hobbit", "Faerie", "Lizardman", "Dracon", "Felpurr", "Rawulf", "Mook" };
        Assert.Multiple(() =>
        {
            Assert.That(Enumerable.Range(0, expected.Length).Select(i => LookupTables.Races[(byte)i]), Is.EqualTo(expected));
            Assert.That(LookupTables.Races.ContainsKey(11), Is.False);
        });
    }
}

[TestFixture]
public sealed class CharacterRecordNameTests
{
    [Test]
    public void ToBytes_PreservesNonAsciiNameBytes_WhenNameIsUnchanged()
    {
        var bytes = new byte[CharacterRecord.RecordSize];
        bytes[0] = (byte)'A';
        bytes[1] = 0xE9;
        bytes[2] = 0x9F;
        var record = CharacterRecord.FromBytes(0, bytes);

        Assert.That(record.ToBytes(CharacterRecord.RecordSize).Take(8), Is.EqualTo(bytes.Take(8)));
    }

    [Test]
    public void ToBytes_PreservesBytesAfterNameTerminator_WhenNameIsUnchanged()
    {
        var bytes = new byte[CharacterRecord.RecordSize];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'O';
        bytes[2] = (byte)'B';
        bytes[3] = 0;
        bytes[4] = 0x55;
        bytes[7] = 0x66;
        var record = CharacterRecord.FromBytes(0, bytes);

        Assert.Multiple(() =>
        {
            Assert.That(record.Name, Is.EqualTo("BOB"));
            Assert.That(record.ToBytes(CharacterRecord.RecordSize).Take(8), Is.EqualTo(bytes.Take(8)));
        });
    }

    [Test]
    public void ToBytes_WritesPaddedName_WhenNameChanges()
    {
        var bytes = Enumerable.Repeat((byte)0x7A, CharacterRecord.RecordSize).ToArray();
        var record = CharacterRecord.FromBytes(0, bytes);
        record.Name = "AL";

        var written = record.ToBytes(CharacterRecord.RecordSize);
        Assert.That(written.Take(8), Is.EqualTo(new byte[] { (byte)'A', (byte)'L', 0, 0, 0, 0, 0, 0 }));
    }

    [Test]
    public void Validation_WarnsAboutLongOrNonAsciiNames()
    {
        var record = CharacterRecord.FromBytes(0, new byte[CharacterRecord.RecordSize]);
        record.Name = "TOOLONGNAME";
        Assert.That(record.GetValidationWarnings(), Has.Some.Contains("longer than 8"));

        record.Name = "ÉLAN";
        Assert.That(record.GetValidationWarnings(), Has.Some.Contains("printable ASCII"));
    }
}

[TestFixture]
public sealed class CharacterRecordFeatureTests
{
    private static readonly int[] MappedSingleBytes = { 0x19C, 0x19D, 0x19E, 0x19F, 0x1A9, 0x1AA, 0x1AC, 0x1AD };

    [Test]
    public void UnknownRegions_AndMappedFields_CoverTheRecordExactlyOnce()
    {
        var coverage = new int[CharacterRecord.RecordSize];
        void Mark(int start, int length)
        {
            for (var i = start; i < start + length; i++)
            {
                coverage[i]++;
            }
        }

        Mark(0x000, 0x00C); // name + age
        Mark(0x018, 0x028); // vitals, load, rank, level, spell points
        Mark(0x040, 20 * 8); // inventory
        Mark(0x12C, 8); // stats
        Mark(0x134, 30); // skills block (holes counted again below, so subtract them)
        Mark(0x188, 12); // known spells
        foreach (var offset in MappedSingleBytes)
        {
            Mark(offset, 1);
        }

        foreach (var region in CharacterRecord.UnknownRegions)
        {
            Mark(region.Offset, region.Length);
        }

        var skillHoles = new[] { 0x13E, 0x145, 0x146, 0x147, 0x148, 0x149 };
        foreach (var hole in skillHoles)
        {
            coverage[hole]--;
        }

        Assert.That(coverage, Is.All.EqualTo(1));
    }

    [Test]
    public void WriteUnknownBytes_ChangesOnlyThatRegion()
    {
        var baseline = Enumerable.Range(0, CharacterRecord.RecordSize).Select(i => (byte)(i * 7)).ToArray();
        foreach (var region in CharacterRecord.UnknownRegions)
        {
            var record = CharacterRecord.FromBytes(0, baseline);
            var replacement = Enumerable.Repeat((byte)0xEE, region.Length).ToArray();

            record.WriteUnknownBytes(region.Offset, replacement);
            var written = record.ToBytes(CharacterRecord.RecordSize);

            for (var i = 0; i < written.Length; i++)
            {
                var inside = i >= region.Offset && i < region.Offset + region.Length;
                Assert.That(written[i], Is.EqualTo(inside ? (byte)0xEE : baseline[i]), $"{region.Label}: offset 0x{i:X3}");
            }
        }
    }

    [Test]
    public void WriteUnknownBytes_RejectsMappedFields()
    {
        var record = CharacterRecord.FromBytes(0, new byte[CharacterRecord.RecordSize]);
        Assert.That(() => record.WriteUnknownBytes(0x018, new byte[2]), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(() => record.WriteUnknownBytes(0x00C, new byte[13]), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public void SpellBits_UseSpellIdAsBitIndex()
    {
        var record = CharacterRecord.FromBytes(0, new byte[CharacterRecord.RecordSize]);
        record.SetSpellKnown(0, true);
        record.SetSpellKnown(81, true);
        record.SetSpellKnown(9, true);
        record.SetSpellKnown(9, false);

        Assert.Multiple(() =>
        {
            Assert.That(record.KnownSpellsBitset[0], Is.EqualTo(0x01));
            Assert.That(record.KnownSpellsBitset[1], Is.EqualTo(0x00));
            Assert.That(record.KnownSpellsBitset[10], Is.EqualTo(0x02));
            Assert.That(record.IsSpellKnown(81), Is.True);
            Assert.That(record.IsSpellKnown(9), Is.False);
        });
    }

    [Test]
    public void SpellCatalog_HasSequentialIds()
    {
        Assert.That(SpellCatalog.Spells.Select(spell => spell.Id), Is.EqualTo(Enumerable.Range(0, 82)));
    }

    [Test]
    public void RecalculateInventoryPageCounts_CoversLastOccupiedSlotPerPage()
    {
        var record = CharacterRecord.FromBytes(0, new byte[CharacterRecord.RecordSize]);
        record.Inventory[0].ItemId = 5;
        record.Inventory[3].ItemId = 6;
        record.Inventory[12].ItemId = 7;
        record.Inventory[0].LoadTenths = 30;
        record.Inventory[3].LoadTenths = 45;
        record.Inventory[12].LoadTenths = 5;

        record.RecalculateInventoryPageCounts();

        Assert.Multiple(() =>
        {
            Assert.That(record.InventoryPage1Count, Is.EqualTo(4));
            Assert.That(record.InventoryPage2Count, Is.EqualTo(3));
            Assert.That(record.ComputeInventoryLoadTenths(), Is.EqualTo(80));
        });
    }

    [Test]
    public void Validation_IsEmptyForPlausibleCharacter_AndFlagsInconsistencies()
    {
        var record = CharacterRecord.FromBytes(0, new byte[CharacterRecord.RecordSize]);
        record.Name = "OK";
        record.HitPointsCurrent = 5;
        record.HitPointsMax = 10;
        Assert.That(record.GetValidationWarnings(), Is.Empty);

        record.HitPointsCurrent = 11;
        record.GenderId = 2;
        record.Inventory[15].ItemId = 1;
        record.SetSpellKnown(90, true);
        var warnings = record.GetValidationWarnings();
        Assert.Multiple(() =>
        {
            Assert.That(warnings, Has.Some.Contains("HP current"));
            Assert.That(warnings, Has.Some.Contains("Gender id 2"));
            Assert.That(warnings, Has.Some.Contains("hidden"));
            Assert.That(warnings, Has.Some.Contains("bit 90"));
        });
    }

    [Test]
    public void NewValidationWarnings_IgnoreProblemsPresentAtLoad_ButReportNewOnes()
    {
        var bytes = new byte[CharacterRecord.RecordSize];
        bytes[0] = (byte)'O';
        bytes[0x020] = 200; // load current 20.0
        bytes[0x022] = 100; // load max 10.0
        var record = CharacterRecord.FromBytes(0, bytes);

        Assert.Multiple(() =>
        {
            Assert.That(record.GetValidationWarnings(), Has.Some.Contains("load"));
            Assert.That(record.GetNewValidationWarnings(), Is.Empty);
        });

        record.HitPointsCurrent = 9;
        record.HitPointsMax = 1;
        Assert.That(record.GetNewValidationWarnings(), Has.Exactly(1).Contains("HP current"));
    }

    [Test]
    public void NewValidationWarnings_ReportEverythingAfterClearAndRefill()
    {
        var bytes = new byte[CharacterRecord.RecordSize];
        bytes[0] = (byte)'O';
        bytes[0x018] = 5; // HP current above max (0)
        var record = CharacterRecord.FromBytes(0, bytes);
        Assert.That(record.GetNewValidationWarnings(), Is.Empty);

        record.Clear();
        record.Name = "NEW";
        record.HitPointsCurrent = 5;
        Assert.That(record.GetNewValidationWarnings(), Has.Some.Contains("HP current"));
    }

    [Test]
    public void Validation_IgnoresEmptySlots()
    {
        var record = CharacterRecord.FromBytes(0, Enumerable.Repeat((byte)0xFF, CharacterRecord.RecordSize).Select((b, i) => i < 8 ? (byte)0 : b).ToArray());
        Assert.That(record.GetValidationWarnings(), Is.Empty);
    }

    [Test]
    public void CloneToSlot_CopiesAllBytes_AndIsIndependent()
    {
        var bytes = Enumerable.Range(0, CharacterRecord.RecordSize).Select(i => (byte)(i * 3 + 1)).ToArray();
        bytes[0] = (byte)'X';
        bytes[1] = 0;
        var original = CharacterRecord.FromBytes(2, bytes);

        var copy = original.CloneToSlot(5);
        copy.Stats[0] = 99;
        copy.Inventory[0].ItemId = 1234;

        Assert.Multiple(() =>
        {
            Assert.That(copy.SlotIndex, Is.EqualTo(5));
            Assert.That(original.ToBytes(CharacterRecord.RecordSize), Is.EqualTo(bytes));
            Assert.That(copy.Name, Is.EqualTo("X"));
        });
    }
}

[TestFixture]
public sealed class PcfileDocumentPreservationTests
{
    private static byte[] BuildFile(ushort recordSize, ushort slotCount, int recordsPresent, byte[] trailing)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(recordSize);
        writer.Write(slotCount);
        writer.Write((ushort)PcfileDocument.HeaderSize);
        writer.Write(Enumerable.Range(0, PcfileDocument.HeaderSize - 6).Select(i => (byte)(i + 1)).ToArray());
        for (var r = 0; r < recordsPresent; r++)
        {
            var record = Enumerable.Range(0, recordSize).Select(i => (byte)(i + r)).ToArray();
            record[0] = (byte)('A' + r);
            for (var i = 1; i < 8; i++)
            {
                record[i] = 0;
            }

            writer.Write(record);
        }

        writer.Write(trailing);
        writer.Flush();
        return stream.ToArray();
    }

    [Test]
    public void RoundTrip_IsByteIdentical_ForTruncatedFile()
    {
        var partial = Enumerable.Range(0, 100).Select(i => (byte)(0x80 + i)).ToArray();
        var original = BuildFile(PcfileDocument.DefaultRecordSize, 3, 1, partial);

        var document = PcfileDocument.FromBytes(original);

        Assert.Multiple(() =>
        {
            Assert.That(document.Records.Count, Is.EqualTo(1));
            Assert.That(document.IsTruncated, Is.True);
            Assert.That(document.SlotCount, Is.EqualTo(3));
            Assert.That(document.ToBytes(), Is.EqualTo(original));
        });
    }

    [Test]
    public void RoundTrip_PreservesTrailingBytes()
    {
        var original = BuildFile(PcfileDocument.DefaultRecordSize, 2, 2, new byte[] { 1, 2, 3, 4, 5 });
        var document = PcfileDocument.FromBytes(original);

        Assert.Multiple(() =>
        {
            Assert.That(document.IsTruncated, Is.False);
            Assert.That(document.ToBytes(), Is.EqualTo(original));
        });
    }

    [Test]
    public void RoundTrip_SupportsRecordsLargerThanKnownLayout()
    {
        var original = BuildFile(PcfileDocument.DefaultRecordSize + 16, 2, 2, Array.Empty<byte>());
        Assert.That(PcfileDocument.FromBytes(original).ToBytes(), Is.EqualTo(original));
    }

    [Test]
    public void FromBytes_Throws_WhenRecordSizeIsTooSmall()
    {
        var file = BuildFile(0x0100, 1, 0, new byte[0x100]);
        Assert.That(() => PcfileDocument.FromBytes(file), Throws.InstanceOf<InvalidDataException>());
    }

    [Test]
    public void FromBytes_Throws_WhenFirstRecordOffsetIsPastEndOfFile()
    {
        var file = BuildFile(PcfileDocument.DefaultRecordSize, 0, 0, Array.Empty<byte>());
        file[4] = 0xFF;
        file[5] = 0x7F;
        Assert.That(() => PcfileDocument.FromBytes(file), Throws.InstanceOf<InvalidDataException>());
    }

    [Test]
    public void Save_ReplacesExistingFile_KeepsBackup_AndLeavesNoTempFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "roster-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "PCFILE.DBS");
            var backup = path + ".bak";
            var original = BuildFile(PcfileDocument.DefaultRecordSize, 1, 1, Array.Empty<byte>());
            File.WriteAllBytes(path, original);

            var document = PcfileDocument.Load(path);
            document.Records[0].Name = "NEW";
            document.Save(path, backup);

            Assert.Multiple(() =>
            {
                Assert.That(PcfileDocument.Load(path).Records[0].Name, Is.EqualTo("NEW"));
                Assert.That(File.ReadAllBytes(backup), Is.EqualTo(original));
                Assert.That(Directory.GetFiles(directory).Select(Path.GetFileName), Is.EquivalentTo(new[] { "PCFILE.DBS", "PCFILE.DBS.bak" }));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Save_DoesNotTouchUnrelatedTmpFile_OrCreateBackupForNewFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "roster-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "PCFILE.DBS");
            var userTmp = path + ".tmp";
            File.WriteAllBytes(userTmp, new byte[] { 9, 8, 7 });

            var document = PcfileDocument.FromBytes(BuildFile(PcfileDocument.DefaultRecordSize, 1, 1, Array.Empty<byte>()));
            document.Save(path, path + ".bak");

            Assert.Multiple(() =>
            {
                Assert.That(File.ReadAllBytes(userTmp), Is.EqualTo(new byte[] { 9, 8, 7 }));
                Assert.That(Directory.GetFiles(directory).Select(Path.GetFileName), Is.EquivalentTo(new[] { "PCFILE.DBS", "PCFILE.DBS.tmp" }));
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

[TestFixture]
public sealed class EditorParsingTests
{
    [TestCase("0", 255u, true, 0u)]
    [TestCase("255", 255u, true, 255u)]
    [TestCase(" 42 ", 255u, true, 42u)]
    [TestCase("256", 255u, false, 0u)]
    [TestCase("300", 255u, false, 0u)]
    [TestCase("70000", 65535u, false, 0u)]
    [TestCase("-1", 255u, false, 0u)]
    [TestCase("abc", 255u, false, 0u)]
    [TestCase("", 255u, false, 0u)]
    [TestCase(null, 255u, false, 0u)]
    public void TryParseUnsigned_AcceptsOnlyInRangeWholeNumbers(string? text, uint max, bool ok, uint expected)
    {
        var result = EditorParsing.TryParseUnsigned(text, max, out var parsed);
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(ok));
            if (ok)
            {
                Assert.That(parsed, Is.EqualTo(expected));
            }
        });
    }

    [Test]
    public void TryParseHexBytes_AcceptsSpacedOrDashedHex()
    {
        Assert.That(EditorParsing.TryParseHexBytes("0a FF-10", 3, out var bytes), Is.True);
        Assert.That(bytes, Is.EqualTo(new byte[] { 0x0A, 0xFF, 0x10 }));
    }

    [TestCase("0A0B")]
    [TestCase("0A0B0C0D")]
    [TestCase("0A0BZZ")]
    [TestCase("")]
    public void TryParseHexBytes_RejectsWrongLengthOrInvalidDigits(string text)
    {
        Assert.That(EditorParsing.TryParseHexBytes(text, 3, out _), Is.False);
    }
}
