using System;

namespace MapEditor.Tests;

internal static class TestData
{
    /// <summary>A blank NEWGAME-shaped document with map 0 holding two placed blocks side by side.</summary>
    public static MapDocument TwoBlockWorld()
    {
        var document = MapDocument.CreateBlankWorld();
        var map = document.Maps[0];
        map.SetOriginColumn(0, 100);
        map.SetOriginRow(0, 50);
        map.SetOriginColumn(1, 108);
        map.SetOriginRow(1, 50);
        return document;
    }

    public static byte[] RandomBytes(int length, int seed)
    {
        var random = new Random(seed);
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    public static EventData Event(byte opcode, int block, int row, int col, ushort w0 = 0, ushort w1 = 0, ushort w2 = 0, byte flag = 0, byte param = 0)
    {
        return new EventData(w0, w1, w2, opcode, (byte)col, (byte)row, (byte)block, flag, param);
    }
}
