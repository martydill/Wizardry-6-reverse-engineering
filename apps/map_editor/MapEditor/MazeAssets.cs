using System;
using System.Collections.Generic;
using System.IO;

namespace MapEditor;

/// <summary>
/// The game's maze graphics (MAZEDATA.EGA wall pieces and the maze MON*.PIC pictures) and a software
/// version of the EGA driver calls the maze view uses. Pictures are drawn into a 320x200 planar shadow
/// buffer exactly as EGA.DRV does; <see cref="Viewport"/> crops the 176x112 maze window.
/// See docs/MAZE_RENDERER.md and file_format_docs/MAZEDATA_EGA.md.
/// </summary>
internal sealed class MazeAssets
{
    public const int ScreenWidth = 320;
    public const int ScreenHeight = 200;
    public const int ViewX = 72;
    public const int ViewY = 32;
    public const int ViewWidth = 176;
    public const int ViewHeight = 112;
    private const int BytesPerRow = 40;
    private const int PlaneSize = 0x2000;
    private const int MaxPictureFrames = 25;
    private const int MaxPictureTiles = 160;

    /// <summary>Maze picture slots and the MON*.PIC file each holds (WINIT loads them once).</summary>
    public static readonly IReadOnlyDictionary<int, int> SlotPictures = new Dictionary<int, int>
    {
        [0] = 3, [1] = 1, [2] = 2, [3] = 7, [7] = 4, [8] = 5, [9] = 6,
    };

    /// <summary>The palette the game programs into the EGA (as captured from DOSBox), as 0xRRGGBB.</summary>
    public static readonly int[] Palette =
    {
        0x000000, 0xFFFFFF, 0x5555FF, 0xFF55FF, 0xFF5555, 0xFFFF55, 0x55FF55, 0x55FFFF,
        0x555555, 0xAAAAAA, 0x0000AA, 0xAA00AA, 0xAA0000, 0xAA5500, 0x00AA00, 0x00AAAA,
    };

    private static readonly byte[] Reverse = BuildReverse();

    private readonly byte[] _maze;
    private readonly int _tileCount;
    private readonly int _recordCount;
    private readonly int _pixelBase;
    private readonly Dictionary<int, PicFrame?[]> _pictures = new Dictionary<int, PicFrame?[]>();
    private readonly Dictionary<int, byte[]> _slotMetadata = new Dictionary<int, byte[]>();

    public MazeAssets(byte[] mazeData)
    {
        if (mazeData.Length < 4)
        {
            throw new InvalidDataException("MAZEDATA.EGA is too short.");
        }

        _maze = mazeData;
        _tileCount = BitConverter.ToUInt16(mazeData, 0);
        _recordCount = BitConverter.ToUInt16(mazeData, 2);
        _pixelBase = 4 + (_tileCount * 5) + (_recordCount * 5);
        if (_pixelBase > mazeData.Length)
        {
            throw new InvalidDataException("MAZEDATA.EGA header does not fit the file.");
        }
    }

    public int TileCount => _tileCount;

    public int RecordCount => _recordCount;

    /// <summary>Loads MAZEDATA.EGA, the slot pictures and their SCENARIO metadata from a game folder.</summary>
    public static MazeAssets Load(string folder, GameText? text = null)
    {
        var mazePath = GameText.FindFile(folder, "MAZEDATA.EGA") ?? throw new FileNotFoundException("MAZEDATA.EGA not found in " + folder);
        var assets = new MazeAssets(File.ReadAllBytes(mazePath));
        text ??= GameText.Load(folder);
        foreach (var kv in SlotPictures)
        {
            var pic = GameText.FindFile(folder, $"MON{kv.Value:00}.PIC");
            if (pic != null)
            {
                assets._pictures[kv.Key] = DecodePicture(File.ReadAllBytes(pic));
            }

            var meta = text.Record(8, kv.Value);
            if (meta != null)
            {
                assets._slotMetadata[kv.Key] = meta;
            }
        }

        return assets;
    }

    /// <summary>Gives a view builder the per-frame sprite offsets of the loaded pictures.</summary>
    public void Configure(MazeViewBuilder builder)
    {
        foreach (var kv in SlotPictures)
        {
            builder.SetSlotMetadata(kv.Key, _slotMetadata.TryGetValue(kv.Key, out var m) ? m : null);
        }
    }

    // ------------------------------------------------------------------ rendering

    /// <summary>Draws a draw list into a fresh shadow buffer and returns the screen as palette indices (320x200).</summary>
    public byte[] RenderScreen(IEnumerable<MazeDrawOp> ops)
    {
        var planes = new byte[4][];
        for (var p = 0; p < 4; p++)
        {
            planes[p] = new byte[PlaneSize];
        }

        foreach (var op in ops)
        {
            if (op.IsSprite)
            {
                DrawSprite(planes, op);
            }
            else
            {
                DrawRecord(planes, op.Record, op.Mode, op.Placement);
            }
        }

        var screen = new byte[ScreenWidth * ScreenHeight];
        for (var y = 0; y < ScreenHeight; y++)
        {
            for (var x = 0; x < ScreenWidth; x++)
            {
                var o = (y * BytesPerRow) + (x >> 3);
                var bit = 0x80 >> (x & 7);
                var c = 0;
                for (var p = 0; p < 4; p++)
                {
                    if ((planes[p][o] & bit) != 0)
                    {
                        c |= 1 << p;
                    }
                }

                screen[(y * ScreenWidth) + x] = (byte)c;
            }
        }

        return screen;
    }

    /// <summary>The 176x112 maze window of a rendered screen.</summary>
    public static byte[] Viewport(byte[] screen)
    {
        var view = new byte[ViewWidth * ViewHeight];
        for (var y = 0; y < ViewHeight; y++)
        {
            Array.Copy(screen, ((ViewY + y) * ScreenWidth) + ViewX, view, y * ViewWidth, ViewWidth);
        }

        return view;
    }

    /// <summary>EGA.DRV display-record draw (WROOT thunk 0x36AC): placement 0xFFFF = as stored, otherwise mirrored into the placement record's position.</summary>
    private void DrawRecord(byte[][] planes, int record, int mode, int placement)
    {
        if (record < 0 || record >= _recordCount)
        {
            return;
        }

        var r = 4 + (_tileCount * 5) + (record * 5);
        var tile = _maze[r];
        if (tile >= _tileCount)
        {
            return;
        }

        var t = 4 + (tile * 5);
        var seg = BitConverter.ToUInt16(_maze, t);
        int b2 = _maze[t + 2], w = _maze[t + 3], h = _maze[t + 4];
        var tileBase = _pixelBase + (seg * 16);
        var planeSize = w * h;
        bool mirror = placement != 0xFFFF;
        int p;
        int src;
        if (!mirror)
        {
            p = r;
            src = b2 + _maze[r + 3];
        }
        else
        {
            if (placement < 0 || placement >= _recordCount)
            {
                return;
            }

            p = 4 + (_tileCount * 5) + (placement * 5);
            src = b2 + w - 1 - _maze[p + 3];
        }

        int count = _maze[p + 4];
        if (count == 0)
        {
            return;
        }

        var di = (sbyte)_maze[p + 1] + _maze[p + 3] + (_maze[p + 2] * BytesPerRow);
        for (var row = 0; row < h; row++)
        {
            for (var plane = 0; plane < 4; plane++)
            {
                var s = tileBase + (plane * planeSize) + src;
                for (var i = 0; i < count; i++)
                {
                    var at = s + (mirror ? -i : i);
                    if (at < 0 || at >= _maze.Length)
                    {
                        continue;
                    }

                    var v = _maze[at];
                    if (mirror)
                    {
                        v = Reverse[v];
                    }

                    var d = di + i;
                    if (d >= 0 && d < PlaneSize)
                    {
                        if (mode != 0)
                        {
                            planes[plane][d] |= v;
                        }
                        else
                        {
                            planes[plane][d] = v;
                        }
                    }
                }
            }

            di += BytesPerRow;
            src += w;
        }
    }

    /// <summary>EGA.DRV picture draw (WROOT thunk 0x3670) with the flags the maze uses (none): colour 15 is transparent, clipped to [clipLeft, clipRight).</summary>
    private void DrawSprite(byte[][] planes, MazeDrawOp op)
    {
        if (!_pictures.TryGetValue(op.Slot, out var frames) || op.Frame < 1 || op.Frame > frames.Length)
        {
            return;
        }

        var frame = frames[op.Frame - 1];
        if (frame == null)
        {
            return;
        }

        for (var j = 0; j < frame.Height; j++)
        {
            var y = op.Y + j;
            if (y < 0 || y >= ScreenHeight)
            {
                continue;
            }

            for (var i = 0; i < frame.Width; i++)
            {
                var v = frame.Pixels[(j * frame.Width) + i];
                var x = op.X + i;
                if (v == 15 || x < op.ClipLeft || x >= op.ClipRight || x < 0 || x >= ScreenWidth)
                {
                    continue;
                }

                var o = (y * BytesPerRow) + (x >> 3);
                var bit = (byte)(0x80 >> (x & 7));
                for (var p = 0; p < 4; p++)
                {
                    if ((v & (1 << p)) != 0)
                    {
                        planes[p][o] |= bit;
                    }
                    else
                    {
                        planes[p][o] &= (byte)~bit;
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ pictures

    public sealed class PicFrame
    {
        public PicFrame(int width, int height, byte[] pixels)
        {
            Width = width;
            Height = height;
            Pixels = pixels;
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>Palette indices, 15 = transparent.</summary>
        public byte[] Pixels { get; }
    }

    /// <summary>MON*.PIC: RLE in 0x1000-byte chunks (last byte of each skipped), then 24-byte frame records from offset 0.</summary>
    public static PicFrame?[] DecodePicture(byte[] raw)
    {
        var d = DecodeRle(raw);
        if (d.Length < 2)
        {
            return Array.Empty<PicFrame?>();
        }

        var headerLength = BitConverter.ToUInt16(d, 0);
        // The game's frame table is always 25 records (0x258 bytes); a corrupt header must not
        // make us decode thousands of frames.
        var count = Math.Min(Math.Min(headerLength / 24, d.Length / 24), MaxPictureFrames);
        var frames = new PicFrame?[count];
        for (var f = 0; f < count; f++)
        {
            var o = f * 24;
            var offset = BitConverter.ToUInt16(d, o);
            int tw = d[o + 2], th = d[o + 3];
            if (tw == 0 || th == 0 || tw * th > MaxPictureTiles)
            {
                continue; // empty, or more tiles than the 20-byte mask can describe
            }

            int w = tw * 8, h = th * 8;
            var px = new byte[w * h];
            for (var i = 0; i < px.Length; i++)
            {
                px[i] = 15;
            }

            var ptr = offset;
            for (var t = 0; t < tw * th; t++)
            {
                if (t / 8 >= 20 || (d[o + 4 + (t / 8)] & (1 << (t % 8))) == 0)
                {
                    continue;
                }

                if (ptr + 32 > d.Length)
                {
                    break;
                }

                int tx = (t % tw) * 8, ty = (t / tw) * 8;
                for (var r = 0; r < 8; r++)
                {
                    for (var c = 0; c < 8; c++)
                    {
                        var bit = 0x80 >> c;
                        var v = 0;
                        for (var p = 0; p < 4; p++)
                        {
                            if ((d[ptr + r + (p * 8)] & bit) != 0)
                            {
                                v |= 1 << p;
                            }
                        }

                        px[((ty + r) * w) + tx + c] = (byte)v;
                    }
                }

                ptr += 32;
            }

            frames[f] = new PicFrame(w, h, px);
        }

        return frames;
    }

    private static byte[] DecodeRle(byte[] data)
    {
        var output = new List<byte>(data.Length * 2);
        for (var pos = 0; pos < data.Length; pos += 0x1000)
        {
            var end = Math.Min(pos + 0xFFF, data.Length);
            var chunkEnd = Math.Min(pos + 0x1000, data.Length);
            var i = pos;
            while (i < end)
            {
                var c = data[i];
                if (c == 0)
                {
                    return output.ToArray();
                }

                if (c < 0x80)
                {
                    for (var k = 1; k <= c && i + k < chunkEnd; k++)
                    {
                        output.Add(data[i + k]);
                    }

                    i += 1 + c;
                }
                else
                {
                    if (i + 1 < chunkEnd)
                    {
                        for (var k = 0; k < 256 - c; k++)
                        {
                            output.Add(data[i + 1]);
                        }
                    }

                    i += 2;
                }
            }
        }

        return output.ToArray();
    }

    private static byte[] BuildReverse()
    {
        var table = new byte[256];
        for (var b = 0; b < 256; b++)
        {
            var r = 0;
            for (var i = 0; i < 8; i++)
            {
                if ((b & (1 << i)) != 0)
                {
                    r |= 0x80 >> i;
                }
            }

            table[b] = (byte)r;
        }

        return table;
    }
}
