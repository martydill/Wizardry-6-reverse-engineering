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

    private static readonly Color Background = Color.FromArgb(24, 26, 32);
    private static readonly Color CellColor = Color.FromArgb(48, 52, 62);
    private static readonly Color UnusedCellColor = Color.FromArgb(36, 34, 40);
    private static readonly Color GridColor = Color.FromArgb(64, 68, 80);
    private static readonly Color LairColor = Color.FromArgb(90, 150, 40, 40);
    private static readonly Color SelectionColor = Color.FromArgb(255, 230, 0);

    private readonly HashSet<(int Block, int Row, int Col, int Dir)> _strokeEdges = new HashSet<(int, int, int, int)>();
    private readonly HashSet<CellLocation> _strokeCells = new HashSet<CellLocation>();
    private Rectangle _worldBounds = new Rectangle(0, 0, 8, 8);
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
            var newBounds = ComputeWorldBounds();
            if (recenter || newBounds != _worldBounds)
            {
                _worldBounds = newBounds;
                if (recenter)
                {
                    _scroll = Point.Empty;
                    FitToWindow();
                }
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
        if (Width <= 0 || Height <= 0 || _worldBounds.Width <= 0 || _worldBounds.Height <= 0)
        {
            return;
        }

        var fit = Math.Min(Width / _worldBounds.Width, Height / _worldBounds.Height);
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

    private Rectangle ComputeWorldBounds()
    {
        if (Map == null)
        {
            return new Rectangle(0, 0, 8, 8);
        }

        var blocks = VisibleBlocks().ToList();
        if (blocks.Count == 0)
        {
            return new Rectangle(0, 0, 8, 8);
        }

        var minCol = blocks.Min(b => (int)Map.GetOriginColumn(b));
        var minRow = blocks.Min(b => (int)Map.GetOriginRow(b));
        var maxCol = blocks.Max(b => Map.GetOriginColumn(b) + 8);
        var maxRow = blocks.Max(b => Map.GetOriginRow(b) + 8);
        return new Rectangle(minCol - WorldMargin, minRow - WorldMargin, maxCol - minCol + (2 * WorldMargin), maxRow - minRow + (2 * WorldMargin));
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

    private Size ContentSize => new Size(_worldBounds.Width * CellSize, _worldBounds.Height * CellSize);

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

    private Point WorldToScreen(int worldCol, int worldRow)
    {
        var offset = Offset;
        return new Point(offset.X + ((worldCol - _worldBounds.X) * CellSize), offset.Y + ((worldRow - _worldBounds.Y) * CellSize));
    }

    private Rectangle CellRectangle(CellLocation cell)
    {
        var p = WorldToScreen(Map!.GetOriginColumn(cell.Block) + cell.Col, Map.GetOriginRow(cell.Block) + cell.Row);
        return new Rectangle(p.X, p.Y, CellSize, CellSize);
    }

    public MapHit? HitTest(Point point)
    {
        if (Map == null)
        {
            return null;
        }

        var offset = Offset;
        var fx = ((point.X - offset.X) / (float)CellSize) + _worldBounds.X;
        var fy = ((point.Y - offset.Y) / (float)CellSize) + _worldBounds.Y;
        var worldCol = (int)Math.Floor(fx);
        var worldRow = (int)Math.Floor(fy);
        var cell = ResolveVisible(worldCol, worldRow);
        if (cell == null)
        {
            return null;
        }

        var dx = fx - worldCol;
        var dy = fy - worldRow;
        var distances = new[] { 1 - dy, 1 - dx, dy, dx };
        var nearest = 0;
        for (var d = 1; d < 4; d++)
        {
            if (distances[d] < distances[nearest])
            {
                nearest = d;
            }
        }

        return new MapHit(cell.Value, distances[nearest] < 0.28f ? nearest : -1);
    }

    private CellLocation? ResolveVisible(int worldCol, int worldRow)
    {
        var live = Map!.ResolveWorld(worldCol, worldRow, 0, liveBlocksOnly: true);
        if (live != null || !ShowUnusedBlocks)
        {
            return live;
        }

        return Map.ResolveWorld(worldCol, worldRow);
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

        DrawParty(g);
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
                switch (facing)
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
        switch (direction)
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
        var topLeft = WorldToScreen(map.GetOriginColumn(block), map.GetOriginRow(block));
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

    private void DrawParty(Graphics g)
    {
        if (Party == null || Map == null || Party.CurrentMap != Map.MapIndex || Party.Block >= MapRecord.BlockCount || Party.LocalRow >= 8 || Party.LocalColumn >= 8)
        {
            return;
        }

        var rect = CellRectangle(new CellLocation(Party.Block, Party.LocalRow, Party.LocalColumn));
        var c = new PointF(rect.X + (rect.Width / 2f), rect.Y + (rect.Height / 2f));
        var r = CellSize * 0.38f;
        var angle = new[] { 90.0, 0.0, 270.0, 180.0 }[Party.Facing & 3] * Math.PI / 180.0;
        PointF P(double a, float radius) => new PointF(c.X + (float)(Math.Cos(a) * radius), c.Y + (float)(Math.Sin(a) * radius));
        var triangle = new[] { P(angle, r), P(angle + 2.4, r * 0.8f), P(angle - 2.4, r * 0.8f) };
        using (var brush = new SolidBrush(Color.FromArgb(230, 60, 220, 90)))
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

    private static void HighlightEdge(Graphics g, Rectangle rect, int direction, Color color)
    {
        using (var pen = new Pen(color, 4))
        {
            switch (direction)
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
