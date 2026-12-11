using System.Linq;
using NUnit.Framework;

namespace MapEditor.Tests;

[TestFixture]
public sealed class EventSchemaTests
{
    [Test]
    public void Schema_DefinesAllDecodedOpcodes()
    {
        var expected = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 0xA, 0xB, 0xC, 0xD, 0x10, 0x13, 0x15, 0x16, 0x17, 0x18, 0x19 };
        Assert.That(EventSchema.All.Select(o => o.Opcode), Is.EqualTo(expected));
        Assert.That(EventSchema.IsKnownOpcode(0xE), Is.False);
    }

    [Test]
    public void Fields_DoNotOverlapWithinASlot()
    {
        foreach (var info in EventSchema.All)
        {
            foreach (var group in info.Fields.GroupBy(f => f.Slot))
            {
                var used = 0;
                foreach (var field in group)
                {
                    var mask = ((1 << field.Width) - 1) << field.Shift;
                    Assert.That(used & mask, Is.Zero, $"{info.Name}: {field.Name} overlaps another field");
                    used |= mask;
                }
            }
        }
    }

    [Test]
    public void TeleportTarget_PacksColumnRowBlockIntoW2()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        var entry = map.GetEvent(0);
        entry.Opcode = 1;
        var fields = EventSchema.Get(1)!.Fields;
        fields.Single(f => f.Name == "Target column").Set(entry, 5);
        fields.Single(f => f.Name == "Target row").Set(entry, 6);
        fields.Single(f => f.Name == "Target block").Set(entry, 11);
        fields.Single(f => f.Name == "Completion").Set(entry, 2);
        fields.Single(f => f.Name == "Target map").Set(entry, 3);

        Assert.That(entry.W2, Is.EqualTo(5 | (6 << 3) | (11 << 6) | (2 << 10)));
        Assert.That(entry.Param, Is.EqualTo(3));
        Assert.That(EventSchema.Describe(entry, NullNameLookup.Instance), Does.Contain("map 3").And.Contain("block 11"));
    }

    [Test]
    public void DoorLockFields_MapToTwoBitDirectionPairs()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        var entry = map.GetEvent(0);
        entry.Opcode = 7;
        var fields = EventSchema.Get(7)!.Fields;
        fields.Single(f => f.Name.StartsWith("Hidden -row")).Set(entry, 2);
        fields.Single(f => f.Name.StartsWith("Lock +col")).Set(entry, 1);
        Assert.That(entry.W2, Is.EqualTo((2 << 12) | (1 << 2)));
    }

    [Test]
    public void Describe_HandlesEveryOpcode_WithArbitraryValues()
    {
        var map = new MapRecord(0, TestData.RandomBytes(MapRecord.Size, 7));
        foreach (var info in EventSchema.All)
        {
            var entry = map.GetEvent(0);
            entry.Opcode = info.Opcode;
            Assert.That(EventSchema.Describe(entry, NullNameLookup.Instance), Is.Not.Empty);
            Assert.That(EventSchema.DescribeFields(entry, NullNameLookup.Instance), Is.Not.Empty);
        }
    }
}
