using System.Linq;
using NUnit.Framework;

namespace MapEditor.Tests;

[TestFixture]
public sealed class MapEventTests
{
    [Test]
    public void EventFields_AreStoredAsStructureOfArrays()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        var entry = map.GetEvent(5);
        entry.Write(TestData.Event(0x10, 3, 4, 2, w0: 0x1234, w1: 0x5678, w2: 0x9ABC, flag: 9, param: 11));

        Assert.That(map.Data[0x542 + 10], Is.EqualTo(0x34));
        Assert.That(map.Data[0x542 + 11], Is.EqualTo(0x12));
        Assert.That(map.Data[0x542 + 0x120 + 10], Is.EqualTo(0x78));
        Assert.That(map.Data[0x542 + 0x240 + 11], Is.EqualTo(0x9A));
        Assert.That(map.Data[0x542 + 0x360 + 5], Is.EqualTo(0x10));
        Assert.That(map.Data[0x542 + 0x3F0 + 5], Is.EqualTo(2));
        Assert.That(map.Data[0x542 + 0x480 + 5], Is.EqualTo(4));
        Assert.That(map.Data[0x542 + 0x510 + 5], Is.EqualTo(3));
        Assert.That(map.Data[0x542 + 0x5A0 + 5], Is.EqualTo(9));
        Assert.That(map.Data[0x542 + 0x630 + 5], Is.EqualTo(11));
    }

    [Test]
    public void AddEvent_GroupsByBlock_AndRebuildsFirstIndex()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.RebuildFirstEventIndex();
        Assert.That(map.AddEvent(TestData.Event(0x10, 2, 0, 0, w0: 1)), Is.EqualTo(0));
        Assert.That(map.AddEvent(TestData.Event(0x10, 0, 0, 0, w0: 2)), Is.EqualTo(1));
        Assert.That(map.AddEvent(TestData.Event(0x10, 2, 1, 1, w0: 3)), Is.EqualTo(1));

        Assert.That(map.UsedEvents().Select(e => e.W0), Is.EqualTo(new[] { 1, 3, 2 }));
        Assert.That(map.GetFirstEventIndex(2), Is.EqualTo(0));
        Assert.That(map.GetFirstEventIndex(0), Is.EqualTo(2));
        Assert.That(map.GetFirstEventIndex(1), Is.EqualTo(MapRecord.NoFirstEvent));
        Assert.That(map.IsEventLayoutValid(out _), Is.True);
    }

    [Test]
    public void NormalizeEvents_RegroupsScatteredEntries_KeepingOrderInsideBlock()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.GetEvent(0).Write(TestData.Event(0x10, 1, 0, 0, w0: 10));
        map.GetEvent(3).Write(TestData.Event(0x10, 0, 0, 0, w0: 20));
        map.GetEvent(7).Write(TestData.Event(0x10, 1, 0, 0, w0: 30));

        Assert.That(map.IsEventLayoutValid(out _), Is.False);
        Assert.That(map.NormalizeEvents(), Is.True);
        Assert.That(map.UsedEvents().Select(e => e.W0), Is.EqualTo(new[] { 20, 10, 30 }));
        Assert.That(map.UsedEvents().Select(e => e.Index), Is.EqualTo(new[] { 0, 1, 2 }));
        Assert.That(map.GetFirstEventIndex(0), Is.EqualTo(0));
        Assert.That(map.GetFirstEventIndex(1), Is.EqualTo(1));
        Assert.That(map.NormalizeEvents(), Is.False);
    }

    [Test]
    public void NormalizeEvents_LeavesValidTableUnchanged_EvenIfBlocksAreNotAscending()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.GetEvent(0).Write(TestData.Event(0x10, 3, 0, 0, w0: 1));
        map.GetEvent(1).Write(TestData.Event(0x10, 1, 0, 0, w0: 2));
        map.RebuildFirstEventIndex();
        var before = (byte[])map.Data.Clone();

        Assert.That(map.NormalizeEvents(), Is.False);
        Assert.That(map.Data, Is.EqualTo(before));
    }

    [Test]
    public void IsEventLayoutValid_IgnoresEmptySlotsBetweenGroupedEntries()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.GetEvent(0).Write(TestData.Event(0x10, 0, 0, 0, w0: 1));
        map.GetEvent(2).Write(TestData.Event(0x10, 0, 0, 0, w0: 2));
        map.GetEvent(3).Write(TestData.Event(0x10, 4, 0, 0, w0: 3));
        map.RebuildFirstEventIndex();
        var before = (byte[])map.Data.Clone();

        Assert.That(map.IsEventLayoutValid(out _), Is.True);
        Assert.That(map.NormalizeEvents(), Is.False);
        Assert.That(map.Data, Is.EqualTo(before));
    }

    [Test]
    public void DeleteEvent_CompactsTable()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.RebuildFirstEventIndex();
        map.AddEvent(TestData.Event(0x10, 0, 0, 0, w0: 1));
        map.AddEvent(TestData.Event(0x10, 0, 0, 0, w0: 2));
        map.AddEvent(TestData.Event(0x10, 1, 0, 0, w0: 3));
        map.DeleteEvent(0);

        Assert.That(map.UsedEvents().Select(e => e.W0), Is.EqualTo(new[] { 2, 3 }));
        Assert.That(map.GetFirstEventIndex(1), Is.EqualTo(1));
        Assert.That(map.GetEvent(2).IsEmpty, Is.True);
    }

    [Test]
    public void MoveEventWithinBlock_SwapsOnlyInsideSameBlock()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        map.RebuildFirstEventIndex();
        map.AddEvent(TestData.Event(0x10, 0, 0, 0, w0: 1));
        map.AddEvent(TestData.Event(0x10, 0, 0, 0, w0: 2));
        map.AddEvent(TestData.Event(0x10, 1, 0, 0, w0: 3));

        Assert.That(map.MoveEventWithinBlock(1, -1), Is.EqualTo(0));
        Assert.That(map.GetEvent(0).W0, Is.EqualTo(2));
        Assert.That(map.MoveEventWithinBlock(1, 1), Is.EqualTo(1));
    }

    [Test]
    public void AddEvent_ReturnsMinusOne_WhenTableIsFull()
    {
        var map = new MapRecord(0, new byte[MapRecord.Size]);
        for (var i = 0; i < MapRecord.EventCount; i++)
        {
            map.GetEvent(i).Write(TestData.Event(0x10, 0, 0, 0));
        }

        map.RebuildFirstEventIndex();
        Assert.That(map.AddEvent(TestData.Event(0x10, 0, 0, 0)), Is.EqualTo(-1));
    }
}
