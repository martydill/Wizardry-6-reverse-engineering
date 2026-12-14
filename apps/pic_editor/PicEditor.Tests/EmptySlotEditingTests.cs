using System.Linq;
using NUnit.Framework;

namespace PicEditor.Tests;

/// <summary>Empty PIC slots (gaps in the frame table) under paste and undo-style restore.</summary>
[TestFixture]
public sealed class EmptySlotEditingTests
{
    [Test]
    public void Paste_IntoEmptySlot_TakesTheSourceSizeAndBecomesARealFrame()
    {
        var slot = IndexedFrame.CreateEmptySlot();
        var source = new IndexedFrame { Width = 48, Height = 64, Pixels = Enumerable.Repeat((byte)3, 48 * 64).ToArray() };

        Assert.That(FrameEditingService.Paste(slot, source), Is.True);
        Assert.That(slot.IsEmptySlot, Is.False);
        Assert.That((slot.Width, slot.Height), Is.EqualTo((48, 64)));
        Assert.That(slot.Pixels, Is.EqualTo(source.Pixels));
        Assert.That(slot.Pixels, Is.Not.SameAs(source.Pixels));
    }

    [Test]
    public void Paste_EmptySlotOntoFrame_EmptiesItWhateverItsSize()
    {
        var frame = new IndexedFrame { Width = 16, Height = 8, Pixels = new byte[128] };

        Assert.That(FrameEditingService.Paste(frame, IndexedFrame.CreateEmptySlot()), Is.True);
        Assert.That(frame.IsEmptySlot, Is.True);
        Assert.That((frame.Width, frame.Height), Is.EqualTo((8, 8)));
    }

    [Test]
    public void Paste_StillRefusesMismatchedRealFrames()
    {
        var target = new IndexedFrame { Width = 16, Height = 8, Pixels = new byte[128] };
        var source = new IndexedFrame { Width = 8, Height = 8, Pixels = new byte[64] };
        Assert.That(FrameEditingService.Paste(target, source), Is.False);
    }

    [Test]
    public void CopyFrom_Snapshot_RestoresSizePixelsAndEmptyFlag()
    {
        // MainForm's undo: snapshot with Clone(), restore with CopyFrom().
        var frame = new IndexedFrame { Width = 8, Height = 8, Pixels = Enumerable.Repeat((byte)7, 64).ToArray() };
        var snapshot = frame.Clone();

        FrameEditingService.Paste(frame, IndexedFrame.CreateEmptySlot());
        Assert.That(frame.IsEmptySlot, Is.True);

        frame.CopyFrom(snapshot);
        Assert.That(frame.IsEmptySlot, Is.False);
        Assert.That(frame.Pixels.All(p => p == 7), Is.True);
        Assert.That(frame.Pixels, Is.Not.SameAs(snapshot.Pixels));
    }
}
