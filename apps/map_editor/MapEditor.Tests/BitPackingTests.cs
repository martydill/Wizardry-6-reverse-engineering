using NUnit.Framework;

namespace MapEditor.Tests;

[TestFixture]
public sealed class BitPackingTests
{
    [Test]
    public void Get_ReadsLsbFirst_ForTwoBitFields()
    {
        var buffer = new byte[] { 0b1110_0100 };
        Assert.That(BitPacking.Get(buffer, 0, 0, 2), Is.EqualTo(0));
        Assert.That(BitPacking.Get(buffer, 0, 1, 2), Is.EqualTo(1));
        Assert.That(BitPacking.Get(buffer, 0, 2, 2), Is.EqualTo(2));
        Assert.That(BitPacking.Get(buffer, 0, 3, 2), Is.EqualTo(3));
    }

    [Test]
    public void Get_ReadsFieldsThatCrossByteBoundaries()
    {
        // 3-bit element 2 occupies bits 6-8.
        var buffer = new byte[] { 0b1100_0000, 0b0000_0001 };
        Assert.That(BitPacking.Get(buffer, 0, 2, 3), Is.EqualTo(7));
    }

    [Test]
    public void Set_ThenGet_RoundTrips_WithoutTouchingNeighbours()
    {
        var buffer = new byte[8];
        for (var i = 0; i < 20; i++)
        {
            BitPacking.Set(buffer, 0, i, 3, i % 8);
        }

        for (var i = 0; i < 20; i++)
        {
            Assert.That(BitPacking.Get(buffer, 0, i, 3), Is.EqualTo(i % 8));
        }

        BitPacking.Set(buffer, 0, 5, 3, 0);
        Assert.That(BitPacking.Get(buffer, 0, 4, 3), Is.EqualTo(4));
        Assert.That(BitPacking.Get(buffer, 0, 6, 3), Is.EqualTo(6));
    }

    [Test]
    public void Set_Throws_WhenValueDoesNotFit()
    {
        Assert.That(() => BitPacking.Set(new byte[2], 0, 0, 2, 4), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
    }

    [Test]
    public void Insert_ReplacesOnlyTheGivenBits()
    {
        Assert.That(BitPacking.Insert(0xFFFF, 4, 4, 0), Is.EqualTo(0xFF0F));
        Assert.That(BitPacking.Extract(0xABCD, 4, 8), Is.EqualTo(0xBC));
    }
}
