using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MapEditor;

internal enum EditTool
{
    Select,
    Wall,
    Feature,
    SpecialA,
    SpecialB,
    LairSeed,
    PlaceEvent,
    PartyStart,
}

/// <summary>A point on the map: a cell, plus the side of it nearest the mouse (or -1 for the cell centre).</summary>
internal readonly struct MapHit
{
    public MapHit(CellLocation cell, int edge)
    {
        Cell = cell;
        Edge = edge;
    }

    public CellLocation Cell { get; }

    /// <summary>Direction of the nearest side (0 = +row, 1 = +col, 2 = -row, 3 = -col), or -1.</summary>
    public int Edge { get; }
}

/// <summary>
/// Draws one map in world coordinates (row 0 at the top, so +row is drawn downward) and turns mouse
/// input into edits for the active tool.
/// </summary>
internal sealed class MapCanvas : Control
{
    private const int WorldMargin = 1;

    /// <summary>Blocks closer than this many cells are drawn in the same group.</summary>
    private const int ClusterGap = 4;

    /// <summary>Cells between groups in the compact layout.</summary>
    private const int ClusterSpacing = 3;

    /// <summary>Compact layout wraps to a new row of groups past this width, in cells.</summary>
    private const int CompactWrapWidth = 56;

    private static readonly Color Background = Color.FromArgb(24, 26, 32);
    private static readonly Color CellColor = Color.FromArgb(48, 52, 62);
    private static readonly Color UnusedCellColor = Color.FromArgb(36, 34, 40);
    private static readonly Color GridColor = Color.FromArgb(64, 68, 80);
    private static readonly Color LairColor = Color.FromArgb(90, 150, 40, 40);
    private static readonly Color SelectionColor = Color.FromArgb(255, 230, 0);

    private readonly HashSet<(int Block, int Row, int Col, int Dir)> _strokeEdges = new HashSet<(int, int, int, int)>();
    private readonly HashSet<CellLocation> _strokeCells = new HashSet<CellLocation>();
    private MapLayout _layout = MapLayout.Empty;
    private bool _mouseDown;
    private MouseButtons _strokeButton;
    private bool[] _lair = new bool[MapRecord.CellCount];
    private Point _scroll;
    private Point _panStart;
    private Point _panScrollStart;
    private bool _panning;

    public MapCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Background;
        TabStop = true;
    }

    public event EventHandler? EditStarting;

    public event EventHandler? EditFinished;

    public event EventHandler? SelectionChanged;

    public event EventHandler<MapHit?>? HoverChanged;

    /// <summary>Raised for the PlaceEvent tool with the clicked cell.</summary>
    public event EventHandler<CellLocation>? PlaceEventRequested;

    public MapRecord? Map { get; private set; }

    public PartyState? Party { get; set; }

    /// <summary>
    /// Draw +row upward (row 0 of each block at the bottom). This matches the game's own geometry: turning
    /// right from facing +row gives +col. Off = the older layout with row 0 at the top (a mirror image).
    /// </summary>
    public bool RowsUp { get; set; } = true;

    /// <summary>Position and facing of the 3D view window, drawn as a magenta arrow (null = no 3D view).</summary>
    public (CellLocation Cell, int Facing)? Viewer { get; set; }

    public INameLookup Names { get; set; } = NullNameLookup.Instance;

    public EditTool Tool { get; set; } = EditTool.Select;

    public int WallValue { get; set; } = 2;

    public int FeatureId { get; set; } = 3;

    public int FeatureFacing { get; set; }

    public int CellSize { get; private set; } = 26;

    public bool ShowGrid { get; set; } = true;

    public bool ShowLair { get; set; } = true;

    public bool ShowEvents { get; set; } = true;

    public bool ShowFeatures { get; set; } = true;

    public bool ShowSpecials { get; set; } = true;

    public bool ShowBlockLabels { get; set; } = true;

    public bool ShowUnusedBlocks { get; set; }

    /// <summary>
    /// Draws every block at its true world position. When false, groups of
    /// neighbouring blocks that are far apart in the world are packed side by side.
    /// </summary>
    public bool TrueWorldLayout { get; set; }

    public CellLocation? SelectedCell { get; private set; }

    public int SelectedEdge { get; private set; } = -1;

    public MapHit? Hover { get; private set; }

    /// <summary>Selected event index, highlighted on the map.</summary>
    public int HighlightedEvent { get; set; } = -1;

    public void SetMap(MapRecord? map)
    {
        Map = map;
        SelectedCell = null;
        SelectedEdge = -1;
        RefreshMap(true);
    }

    /// <summary>Recomputes derived data (bounds, lairs) and redraws.</summary>
    public void RefreshMap(bool recenter = false)
    {
        if (Map != null)
        {
            _lair = Map.ComputeLairCells();
            _layout = ComputeLayout();
            if (recenter)
            {
                _scroll = Point.Empty;
                FitToWindow();
            }
        }

        ClampScroll();
        Invalidate();
    }

    public void SelectCell(CellLocation? cell, int edge = -1)
    {
        SelectedCell = cell;
        SelectedEdge = edge;
        if (cell != null)
        {
            EnsureVisible(cell.Value);
        }

        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Zoom(int delta)
    {
        var size = Math.Max(10, Math.Min(64, CellSize + delta));
        if (size == CellSize)
        {
            return;
        }

        var centre = new PointF((_scroll.X + (Width / 2f)) / CellSize, (_scroll.Y + (Height / 2f)) / CellSize);
        CellSize = size;
        _scroll = new Point((int)((centre.X * CellSize) - (Width / 2f)), (int)((centre.Y * CellSize) - (Height / 2f)));
        ClampScroll();
        Invalidate();
    }

    /// <summary>Chooses a cell size that shows the whole map, within a readable range.</summary>
    public void FitToWindow()
    {
        if (Width <= 0 || Height <= 0 || _layout.Size.Width <= 0 || _layout.Size.Height <= 0)
        {
            return;
        }

        var fit = Math.Min(Width / _layout.Size.Width, Height / _layout.Size.Height);
        CellSize = Math.Max(14, Math.Min(48, fit));
        ClampScroll();
        Invalidate();
    }

    public void EnsureVisible(CellLocation cell)
    {
        if (Map == null)
        {
            return;
        }

        var rect = CellRectangle(cell);
        if (!ClientRectangle.Contains(rect))
        {
            _scroll.X += rect.X + (rect.Width / 2) - (Width / 2);
            _scroll.Y += rect.Y + (rect.Height / 2) - (Height / 2);
            ClampScroll();
        }
    }

    // ------------------------------------------------------------------ geometry

    /// <summary>
    /// Places each visible block in layout cells. Blocks whose 8x8 squares come within
    /// <see cref="ClusterGap"/> cells of each other form a group that keeps its world
    /// shape; in the compact layout groups are then packed left to right.
    /// </summary>
    private MapLayout ComputeLayout()
    {
        var map = Map;
        var blocks = VisibleBlocks().ToList();
        if (map == null || blocks.Count == 0)
        {
            return MapLayout.Empty;
        }

        Rectangle WorldRect(int b) => new Rectangle(map.GetOriginColumn(b), map.GetOriginRow(b), 8, 8);

        var groups = new List<List<int>>();
        if (TrueWorldLayout)
        {
            groups.Add(blocks);
        }
        else
        {
            var parent = blocks.ToDictionary(b => b, b => b);
            int Find(int b) => parent[b] == b ? b : parent[b] = Find(parent[b]);
            foreach (var a in blocks)
            {
                var grown = Rectangle.Inflate(WorldRect(a), ClusterGap, ClusterGap);
                foreach (var b in blocks)
                {
                    if (a < b && grown.IntersectsWith(WorldRect(b)))
                    {
                        parent[Find(a)] = Find(b);
                    }
                }
            }

            groups = blocks.GroupBy(Find).Select(grp => grp.ToList())
                .OrderBy(grp => grp.Min(b => map.IsBlockLive(b) ? 0 : 1))
                .ThenBy(grp => grp.Min())
                .ToList();
        }

        var positions = new Dictionary<int, Point>();
        var labels = new List<(Point At, string Text)>();
        int x = WorldMargin, y = WorldMargin, rowHeight = 0, width = 0;
        foreach (var group in groups)
        {
            var minCol = group.Min(b => WorldRect(b).Left);
            var minRow = group.Min(b => WorldRect(b).Top);
            var groupWidth = group.Max(b => WorldRect(b).Right) - minCol;
            var groupHeight = group.Max(b => WorldRect(b).Bottom) - minRow;
            if (x > WorldMargin && x + groupWidth > CompactWrapWidth)
            {
                x = WorldMargin;
                y += rowHeight + ClusterSpacing;
                rowHeight = 0;
            }

            var maxRow = group.Max(b => WorldRect(b).Bottom);
            foreach (var b in group)
            {
                var top = RowsUp ? maxRow - WorldRect(b).Bottom : WorldRect(b).Top - minRow;
                positions[b] = new Point(x + WorldRect(b).Left - minCol, y + top);
            }

            if (groups.Count > 1)
            {
                labels.Add((new Point(x, y + groupHeight), $"world col {minCol}, row {minRow}"));
            }

            width = Math.Max(width, x + groupWidth);
            rowHeight = Math.Max(rowHeight, groupHeight + (groups.Count > 1 ? 1 : 0));
            x += groupWidth + ClusterSpacing;
        }

        return new MapLayout(positions, labels, new Size(width + WorldMargin, y + rowHeight + WorldMargin));
    }

    private IEnumerable<int> VisibleBlocks()
    {
        if (Map == null)
        {
            yield break;
        }

        for (var b = 0; b < MapRecord.BlockCount; b++)
        {
            if (ShowUnusedBlocks || Map.IsBlockLive(b))
            {
                yield return b;
            }
        }
    }

    private Size ContentSize => new Size(_layout.Size.Width * CellSize, _layout.Size.Height * CellSize);

    private void ClampScroll()
    {
        var content = ContentSize;
        var maxX = Math.Max(0, content.Width - Width);
        var maxY = Math.Max(0, content.Height - Height);
        _scroll = new Point(Math.Max(0, Math.Min(maxX, _scroll.X)), Math.Max(0, Math.Min(maxY, _scroll.Y)));
    }

    private Point Offset
    {
        get
        {
            var content = ContentSize;
            var x = content.Width < Width ? (Width - content.Width) / 2 : -_scroll.X;
            var y = content.Height < Height ? (Height - content.Height) / 2 : -_scroll.Y;
            return new Point(x, y);
        }
    }

    private Point BlockTopLeft(int block)
    {
        var offset = Offset;
        var cell = _layout.Positions.TryGetValue(block, out var p) ? p : new Point(-1000, -1000);
        return new Point(offset.X + (cell.X * CellSize), offset.Y + (cell.Y * CellSize));
    }

    private Rectangle CellRectangle(CellLocation cell)
    {
        var p = BlockTopLeft(cell.Block);
        var row = RowsUp ? 7 - cell.Row : cell.Row;
        return new Rectangle(p.X + (cell.Col * CellSize), p.Y + (row * CellSize), CellSize, CellSize);
    }

    /// <summary>The screen side (0 bottom, 1 right, 2 top, 3 left) a direction is drawn on; its own inverse.</summary>
    private int ScreenSide(int direction)
    {
        direction &= 3;
        return RowsUp && (direction & 1) == 0 ? direction ^ 2 : direction;
    }

    public MapHit? HitTest(Point point)
    {
        if (Map == null)
        {
            return null;
        }

        var offset = Offset;
        var fx = (point.X - offset.X) / (float)CellSize;
        var fy = (point.Y - offset.Y) / (float)CellSize;
        CellLocation? cell = null;
        var cx = 0f;
        var cy = 0f;

        // Live blocks win where blocks overlap (only possible in the true world layout).
        foreach (var block in _layout.Positions.Keys.OrderBy(b => Map.IsBlockLive(b) ? 0 : 1).ThenBy(b => b))
        {
            var p = _layout.Positions[block];
            var lx = fx - p.X;
            var ly = fy - p.Y;
            if (lx >= 0 && ly >= 0 && lx < 8 && ly < 8)
            {
                cell = new CellLocation(block, RowsUp ? 7 - (int)ly : (int)ly, (int)lx);
                cx = lx - (int)lx;
                cy = ly - (int)ly;
                break;
            }
        }

        if (cell == null)
        {
            return null;
        }

        var distances = new[] { 1 - cy, 1 - cx, cy, cx };
        var nearest = 0;
        for (var d = 1; d < 4; d++)
        {
            if (distances[d] < distances[nearest])
            {
                nearest = d;
            }
        }

        return new MapHit(cell.Value, distances[nearest] < 0.28f ? ScreenSide(nearest) : -1);
    }

    // ------------------------------------------------------------------ painting

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(Background);
        if (Map == null)
        {
            TextRenderer.DrawText(g, "Open NEWGAME.DBS, SAVEGAME.DBS or SCENARIO.DBS (File > Open).", Font, ClientRectangle, Color.Gainsboro,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        if (Map.IsAllZero)
        {
            TextRenderer.DrawText(g, "This map slot is empty. Place a block in the Block tab to start drawing.", Font, ClientRectangle, Color.Gainsboro,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        var blocks = VisibleBlocks().ToList();
        var eventsByCell = Map.UsedEvents()
            .Where(ev => ev.Block < MapRecord.BlockCount && ev.Row < 8 && ev.Column < 8)
            .GroupBy(ev => new CellLocation(ev.Block, ev.Row, ev.Column))
            .ToDictionary(grp => grp.Key, grp => grp.ToList());

        using (var glyphFont = new Font(FontFamily.GenericSansSerif, Math.Max(6f, CellSize * 0.32f), FontStyle.Bold, GraphicsUnit.Pixel))
        {
            foreach (var block in blocks)
            {
                DrawBlockCells(g, block, eventsByCell, glyphFont);
            }
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var block in blocks)
        {
            DrawBlockWalls(g, block);
        }

        foreach (var block in blocks)
        {
            DrawBlockOutline(g, block);
        }

        DrawGroupLabels(g);
        DrawParty(g);
        DrawViewer(g);
        DrawSelection(g);
        g.SmoothingMode = SmoothingMode.Default;
    }

    private void DrawBlockCells(Graphics g, int block, Dictionary<CellLocation, List<MapEvent>> eventsByCell, Font glyphFont)
    {
        var map = Map!;
        var live = map.IsBlockLive(block);
        using (var cellBrush = new SolidBrush(live ? CellColor : UnusedCellColor))
        using (var gridPen = new Pen(GridColor))
        using (var lairBrush = new SolidBrush(LairColor))
        using (var specialABrush = new SolidBrush(Color.FromArgb(150, SpecialAColor(map.MapIndex))))
        using (var specialBBrush = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(150, 170, 120, 220), Color.Transparent))
        {
            for (var row = 0; row < 8; row++)
            {
                for (var col = 0; col < 8; col++)
                {
                    var cell = new CellLocation(block, row, col);
                    var rect = CellRectangle(cell);
                    if (!rect.IntersectsWith(ClientRectangle))
                    {
                        continue;
                    }

                    g.FillRectangle(cellBrush, rect);
                    if (ShowLair && _lair[MapRecord.CellIndex(block, row, col)])
                    {
                        g.FillRectangle(lairBrush, rect);
                    }

                    if (ShowSpecials && map.GetSpecialA(block, row, col))
                    {
                        g.FillRectangle(specialABrush, Rectangle.Inflate(rect, -2, -2));
                    }

                    if (ShowSpecials && map.GetSpecialB(block, row, col))
                    {
                        g.FillRectangle(specialBBrush, rect);
                    }

                    if (ShowGrid)
                    {
                        g.DrawRectangle(gridPen, rect.X, rect.Y, rect.Width, rect.Height);
                    }

                    if (ShowFeatures)
                    {
                        DrawFeature(g, rect, map.GetFeature(block, row, col), map.GetFeatureFacing(block, row, col));
                    }

                    if (ShowEvents && eventsByCell.TryGetValue(cell, out var events))
                    {
                        DrawEventGlyphs(g, rect, events, glyphFont);
                    }
                }
            }

            for (var seed = 0; seed < MapRecord.LairSeedsPerBlock; seed++)
            {
                if (ShowLair && map.IsLairSeedActive(block, seed))
                {
                    var rect = CellRectangle(new CellLocation(block, map.GetLairSeedRow(block, seed), map.GetLairSeedColumn(block, seed)));
                    using (var pen = new Pen(Color.FromArgb(255, 90, 90), 2))
                    {
                        var inner = Rectangle.Inflate(rect, -CellSize / 4, -CellSize / 4);
                        g.DrawEllipse(pen, inner);
                    }
                }
            }
        }
    }

    private static Color SpecialAColor(int map)
    {
        var meaning = GameConstants.SpecialAMeaning[map & 15];
        if (meaning.StartsWith("water", StringComparison.Ordinal))
        {
            return Color.FromArgb(40, 110, 230);
        }

        return meaning.StartsWith("no effect", StringComparison.Ordinal) ? Color.FromArgb(120, 120, 120) : Color.FromArgb(10, 10, 10);
    }

    private void DrawFeature(Graphics g, Rectangle rect, int feature, int facing)
    {
        if (feature == 0)
        {
            return;
        }

        var info = GameConstants.Feature(feature);
        using (var brush = new SolidBrush(info.Color))
        {
            if (info.Kind == FeatureKind.WallMounted)
            {
                var thickness = Math.Max(3, CellSize / 5);
                Rectangle bar;
                switch (ScreenSide(facing))
                {
                    case 0: bar = new Rectangle(rect.X + 3, rect.Bottom - thickness - 1, rect.Width - 6, thickness); break;
                    case 1: bar = new Rectangle(rect.Right - thickness - 1, rect.Y + 3, thickness, rect.Height - 6); break;
                    case 2: bar = new Rectangle(rect.X + 3, rect.Y + 2, rect.Width - 6, thickness); break;
                    default: bar = new Rectangle(rect.X + 2, rect.Y + 3, thickness, rect.Height - 6); break;
                }

                g.FillRectangle(brush, bar);
            }
            else if (info.Kind == FeatureKind.Ceiling)
            {
                using (var pen = new Pen(info.Color, 2))
                {
                    g.DrawEllipse(pen, Rectangle.Inflate(rect, -CellSize / 5, -CellSize / 5));
                }
            }
            else
            {
                g.FillRectangle(brush, Rectangle.Inflate(rect, -CellSize / 4, -CellSize / 4));
            }
        }
    }

    private void DrawEventGlyphs(Graphics g, Rectangle rect, List<MapEvent> events, Font font)
    {
        var glyphs = new string(events.Select(ev => EventSchema.Get(ev.Opcode)?.Glyph ?? '·').Distinct().Take(3).ToArray());
        var highlighted = events.Any(ev => ev.Index == HighlightedEvent);
        var color = highlighted ? Color.Yellow : EventColor(events[0].Opcode);
        TextRenderer.DrawText(g, glyphs, font, rect, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private static Color EventColor(byte opcode)
    {
        switch (opcode)
        {
            case 0x01: case 0x02: return Color.FromArgb(80, 230, 120);
            case 0x03: return Color.FromArgb(255, 210, 60);
            case 0x04: return Color.FromArgb(255, 80, 80);
            case 0x05: return Color.FromArgb(80, 230, 230);
            case 0x07: return Color.FromArgb(255, 150, 40);
            case 0x09: return Color.FromArgb(230, 80, 230);
            case 0x0A: case 0x15: case 0x17: return Color.FromArgb(120, 170, 255);
            case 0x19: return Color.FromArgb(255, 140, 200);
            default: return Color.FromArgb(220, 220, 220);
        }
    }

    private void DrawBlockWalls(Graphics g, int block)
    {
        var map = Map!;
        for (var row = 0; row < 8; row++)
        {
            for (var col = 0; col < 8; col++)
            {
                var rect = CellRectangle(new CellLocation(block, row, col));
                if (!Rectangle.Inflate(rect, CellSize, CellSize).IntersectsWith(ClientRectangle))
                {
                    continue;
                }

                DrawEdge(g, rect, 0, map.GetWallA(block, row, col), false);
                DrawEdge(g, rect, 1, map.GetWallB(block, row, col), false);

                // Sides 2 and 3 are stored in the world neighbour; draw them only when no block holds it.
                if (row == 0 && map.ResolveEdge(block, row, col, 2) == null)
                {
                    DrawEdge(g, rect, 2, map.OutOfBoundsWallValue, true);
                }

                if (col == 0 && map.ResolveEdge(block, row, col, 3) == null)
                {
                    DrawEdge(g, rect, 3, map.OutOfBoundsWallValue, true);
                }
            }
        }
    }

    private void DrawEdge(Graphics g, Rectangle rect, int direction, int value, bool implicitEdge)
    {
        if (value == 0)
        {
            return;
        }

        Point a, b;
        switch (ScreenSide(direction))
        {
            case 0: a = new Point(rect.Left, rect.Bottom); b = new Point(rect.Right, rect.Bottom); break;
            case 1: a = new Point(rect.Right, rect.Top); b = new Point(rect.Right, rect.Bottom); break;
            case 2: a = new Point(rect.Left, rect.Top); b = new Point(rect.Right, rect.Top); break;
            default: a = new Point(rect.Left, rect.Top); b = new Point(rect.Left, rect.Bottom); break;
        }

        var width = Math.Max(2f, CellSize / 9f);
        var color = implicitEdge ? Color.FromArgb(110, 110, 110) : GameConstants.WallColors[value];
        using (var pen = new Pen(color, value == 1 ? width * 0.8f : width))
        {
            if (implicitEdge)
            {
                pen.DashStyle = DashStyle.Dot;
            }
            else if (value == 1)
            {
                pen.DashStyle = DashStyle.Dash;
            }

            pen.StartCap = LineCap.Square;
            pen.EndCap = LineCap.Square;
            if (value == 3 && !implicitEdge)
            {
                // A door: wall stubs at both ends with the door leaf in the middle.
                g.DrawLine(pen, a, b);
                using (var leaf = new Pen(Color.FromArgb(120, 70, 20), width))
                {
                    var mid1 = new PointF(a.X + ((b.X - a.X) * 0.3f), a.Y + ((b.Y - a.Y) * 0.3f));
                    var mid2 = new PointF(a.X + ((b.X - a.X) * 0.7f), a.Y + ((b.Y - a.Y) * 0.7f));
                    g.DrawLine(leaf, mid1, mid2);
                }
            }
            else
            {
                g.DrawLine(pen, a, b);
            }
        }
    }

    private void DrawBlockOutline(Graphics g, int block)
    {
        var map = Map!;
        var topLeft = BlockTopLeft(block);
        var rect = new Rectangle(topLeft.X, topLeft.Y, CellSize * 8, CellSize * 8);
        var live = map.IsBlockLive(block);
        using (var pen = new Pen(live ? Color.FromArgb(90, 140, 200, 255) : Color.FromArgb(90, 200, 120, 120), 1) { DashStyle = DashStyle.Dash })
        {
            g.DrawRectangle(pen, rect);
        }

        if (ShowBlockLabels)
        {
            var label = $"B{block}" + (live ? string.Empty : " (unused)");
            using (var brush = new SolidBrush(Color.FromArgb(150, 160, 200, 255)))
            using (var font = new Font(FontFamily.GenericSansSerif, Math.Max(7f, CellSize * 0.3f), GraphicsUnit.Pixel))
            {
                g.DrawString(label, font, brush, rect.X + 2, rect.Y + 1);
            }
        }
    }

    private void DrawGroupLabels(Graphics g)
    {
        if (_layout.Labels.Count == 0)
        {
            return;
        }

        var offset = Offset;
        using (var brush = new SolidBrush(Color.FromArgb(180, 200, 200, 140)))
        using (var font = new Font(FontFamily.GenericSansSerif, Math.Max(9f, CellSize * 0.4f), GraphicsUnit.Pixel))
        {
            foreach (var (at, text) in _layout.Labels)
            {
                g.DrawString(text, font, brush, offset.X + (at.X * CellSize), offset.Y + (at.Y * CellSize) + 2);
            }
        }
    }

    private void DrawParty(Graphics g)
    {
        if (Party == null || Map == null || Party.CurrentMap != Map.MapIndex || Party.Block >= MapRecord.BlockCount || Party.LocalRow >= 8 || Party.LocalColumn >= 8)
        {
            return;
        }

        DrawArrow(g, new CellLocation(Party.Block, Party.LocalRow, Party.LocalColumn), Party.Facing, Color.FromArgb(230, 60, 220, 90));
    }

    private void DrawViewer(Graphics g)
    {
        if (Viewer != null && Map != null)
        {
            DrawArrow(g, Viewer.Value.Cell, Viewer.Value.Facing, Color.FromArgb(240, 255, 60, 255));
        }
    }

    private void DrawArrow(Graphics g, CellLocation cell, int facing, Color color)
    {
        var rect = CellRectangle(cell);
        var c = new PointF(rect.X + (rect.Width / 2f), rect.Y + (rect.Height / 2f));
        var r = CellSize * 0.38f;
        var angle = new[] { 90.0, 0.0, 270.0, 180.0 }[ScreenSide(facing)] * Math.PI / 180.0;
        PointF P(double a, float radius) => new PointF(c.X + (float)(Math.Cos(a) * radius), c.Y + (float)(Math.Sin(a) * radius));
        var triangle = new[] { P(angle, r), P(angle + 2.4, r * 0.8f), P(angle - 2.4, r * 0.8f) };
        using (var brush = new SolidBrush(color))
        using (var pen = new Pen(Color.Black, 1))
        {
            g.FillPolygon(brush, triangle);
            g.DrawPolygon(pen, triangle);
        }
    }

    private void DrawSelection(Graphics g)
    {
        if (Hover != null)
        {
            var rect = CellRectangle(Hover.Value.Cell);
            using (var pen = new Pen(Color.FromArgb(160, 255, 255, 255), 1))
            {
                g.DrawRectangle(pen, rect);
            }

            if (Hover.Value.Edge >= 0 && (Tool == EditTool.Wall || Tool == EditTool.Feature || Tool == EditTool.PartyStart))
            {
                HighlightEdge(g, rect, Hover.Value.Edge, Color.FromArgb(200, 0, 200, 255));
            }
        }

        if (SelectedCell != null)
        {
            var rect = CellRectangle(SelectedCell.Value);
            using (var pen = new Pen(SelectionColor, 2))
            {
                g.DrawRectangle(pen, rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height - 2);
            }

            if (SelectedEdge >= 0)
            {
                HighlightEdge(g, rect, SelectedEdge, SelectionColor);
            }
        }
    }

    private void HighlightEdge(Graphics g, Rectangle rect, int direction, Color color)
    {
        using (var pen = new Pen(color, 4))
        {
            switch (ScreenSide(direction))
            {
                case 0: g.DrawLine(pen, rect.Left, rect.Bottom, rect.Right, rect.Bottom); break;
                case 1: g.DrawLine(pen, rect.Right, rect.Top, rect.Right, rect.Bottom); break;
                case 2: g.DrawLine(pen, rect.Left, rect.Top, rect.Right, rect.Top); break;
                default: g.DrawLine(pen, rect.Left, rect.Top, rect.Left, rect.Bottom); break;
            }
        }
    }

    // ------------------------------------------------------------------ input

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (Map == null)
        {
            return;
        }

        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && ModifierKeys.HasFlag(Keys.Space)))
        {
            _panning = true;
            _panStart = e.Location;
            _panScrollStart = _scroll;
            Cursor = Cursors.SizeAll;
            return;
        }

        var hit = HitTest(e.Location);
        if (hit == null)
        {
            return;
        }

        if (Tool == EditTool.Select || e.Button == MouseButtons.Left && ModifierKeys.HasFlag(Keys.Alt))
        {
            SelectCell(hit.Value.Cell, hit.Value.Edge);
            return;
        }

        _mouseDown = true;
        _strokeButton = e.Button;
        _strokeEdges.Clear();
        _strokeCells.Clear();
        EditStarting?.Invoke(this, EventArgs.Empty);
        ApplyTool(hit.Value, true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_panning)
        {
            _scroll = new Point(_panScrollStart.X - (e.X - _panStart.X), _panScrollStart.Y - (e.Y - _panStart.Y));
            ClampScroll();
            Invalidate();
            return;
        }

        var hit = HitTest(e.Location);
        if (!Nullable.Equals(hit, Hover))
        {
            Hover = hit;
            HoverChanged?.Invoke(this, hit);
            Invalidate();
        }

        if (_mouseDown && hit != null)
        {
            ApplyTool(hit.Value, false);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_panning)
        {
            _panning = false;
            Cursor = Cursors.Default;
            return;
        }

        if (_mouseDown)
        {
            _mouseDown = false;
            RefreshMap();
            EditFinished?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Hover = null;
        HoverChanged?.Invoke(this, null);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (ModifierKeys.HasFlag(Keys.Control))
        {
            Zoom(e.Delta > 0 ? 4 : -4);
            return;
        }

        if (ModifierKeys.HasFlag(Keys.Shift))
        {
            _scroll.X -= e.Delta / 2;
        }
        else
        {
            _scroll.Y -= e.Delta / 2;
        }

        ClampScroll();
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Map == null || SelectedCell == null)
        {
            return;
        }

        int direction;
        switch (e.KeyCode)
        {
            case Keys.Down: direction = 0; break;
            case Keys.Right: direction = 1; break;
            case Keys.Up: direction = 2; break;
            case Keys.Left: direction = 3; break;
            default: return;
        }

        direction = ScreenSide(direction);

        var next = Map.Step(SelectedCell.Value, direction);
        if (next != null)
        {
            SelectCell(next);
        }

        e.Handled = true;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ClampScroll();
    }

    private void ApplyTool(MapHit hit, bool first)
    {
        var map = Map!;
        var cell = hit.Cell;
        var erase = _strokeButton == MouseButtons.Right;
        switch (Tool)
        {
            case EditTool.Wall:
            {
                if (hit.Edge < 0)
                {
                    return;
                }

                var key = (cell.Block, cell.Row, cell.Col, hit.Edge);
                if (!_strokeEdges.Add(key))
                {
                    return;
                }

                map.SetWall(cell.Block, cell.Row, cell.Col, hit.Edge, erase ? 0 : WallValue);
                break;
            }

            case EditTool.Feature:
                if (!_strokeCells.Add(cell))
                {
                    return;
                }

                if (erase)
                {
                    map.SetFeature(cell.Block, cell.Row, cell.Col, 0);
                    map.SetFeatureFacing(cell.Block, cell.Row, cell.Col, 0);
                }
                else
                {
                    map.SetFeature(cell.Block, cell.Row, cell.Col, FeatureId);
                    var facing = GameConstants.Feature(FeatureId).Kind == FeatureKind.WallMounted && hit.Edge >= 0 ? hit.Edge : FeatureFacing;
                    map.SetFeatureFacing(cell.Block, cell.Row, cell.Col, facing);
                }

                break;
            case EditTool.SpecialA:
                if (_strokeCells.Add(cell))
                {
                    map.SetSpecialA(cell.Block, cell.Row, cell.Col, !erase);
                }

                break;
            case EditTool.SpecialB:
                if (_strokeCells.Add(cell))
                {
                    map.SetSpecialB(cell.Block, cell.Row, cell.Col, !erase);
                }

                break;
            case EditTool.LairSeed:
                if (first)
                {
                    ToggleLairSeed(cell, erase);
                }

                break;
            case EditTool.PlaceEvent:
                if (first && !erase)
                {
                    SelectCell(cell);
                    PlaceEventRequested?.Invoke(this, cell);
                }

                break;
            case EditTool.PartyStart:
                if (first && Party != null)
                {
                    var facing = hit.Edge >= 0 ? hit.Edge : Party.Facing;
                    Party.PlaceParty(map, cell, facing);
                }

                break;
        }

        if (Tool != EditTool.PlaceEvent)
        {
            SelectedCell = cell;
            SelectedEdge = Tool == EditTool.Wall ? hit.Edge : -1;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        RefreshMap();
    }

    private void ToggleLairSeed(CellLocation cell, bool erase)
    {
        var map = Map!;
        for (var seed = 0; seed < MapRecord.LairSeedsPerBlock; seed++)
        {
            if (map.IsLairSeedActive(cell.Block, seed) && map.GetLairSeedColumn(cell.Block, seed) == cell.Col && map.GetLairSeedRow(cell.Block, seed) == cell.Row)
            {
                map.SetLairSeed(cell.Block, seed, 0, 0);
                return;
            }
        }

        if (erase || (cell.Col == 0 && cell.Row == 0))
        {
            // (0,0) cannot be a seed: the game treats it as "no seed".
            return;
        }

        for (var seed = 0; seed < MapRecord.LairSeedsPerBlock; seed++)
        {
            if (!map.IsLairSeedActive(cell.Block, seed))
            {
                map.SetLairSeed(cell.Block, seed, cell.Col, cell.Row);
                return;
            }
        }
    }
}

/// <summary>Where each visible block is drawn, in cells, plus group captions.</summary>
internal sealed class MapLayout
{
    public static readonly MapLayout Empty = new MapLayout(new Dictionary<int, Point>(), new List<(Point, string)>(), new Size(8, 8));

    public MapLayout(Dictionary<int, Point> positions, List<(Point At, string Text)> labels, Size size)
    {
        Positions = positions;
        Labels = labels;
        Size = size;
    }

    public Dictionary<int, Point> Positions { get; }

    public List<(Point At, string Text)> Labels { get; }

    public Size Size { get; }
}
