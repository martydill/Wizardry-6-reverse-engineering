using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MapEditor;

/// <summary>
/// First-person view of the current map, drawn with the game's own wall pieces and pictures by a port
/// of the game's view routine (<see cref="MazeViewBuilder"/>). Walk with the arrow keys or WASD.
/// </summary>
internal sealed class Maze3DForm : Form
{
    private readonly MazeAssets _assets;
    private readonly MazeViewBuilder _builder = new MazeViewBuilder();
    private readonly ViewBox _view = new ViewBox();
    private readonly ToolStripStatusLabel _status = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Timer _animTimer = new Timer { Interval = 450 };
    private readonly Bitmap _bitmap = new Bitmap(MazeAssets.ViewWidth, MazeAssets.ViewHeight, PixelFormat.Format32bppArgb);
    private MapRecord? _map;
    private int _anim;
    private bool _walkThroughWalls;

    public Maze3DForm(MazeAssets assets)
    {
        _assets = assets;
        _assets.Configure(_builder);
        Text = "3D View - arrows/WASD: move and turn, Q/E: strafe, G: walk through walls, P: animation";
        KeyPreview = true;
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size((MazeAssets.ViewWidth * 4) + 16, (MazeAssets.ViewHeight * 4) + 40);
        MinimumSize = new Size(MazeAssets.ViewWidth + 40, MazeAssets.ViewHeight + 90);
        BackColor = Color.Black;

        _view.Dock = DockStyle.Fill;
        _view.Image = _bitmap;
        var status = new StatusStrip();
        status.Items.Add(_status);
        Controls.Add(_view);
        Controls.Add(status);

        _animTimer.Tick += (_, __) =>
        {
            _anim ^= 1;
            Render();
        };
        _animTimer.Start();
        FormClosed += (_, __) =>
        {
            _animTimer.Dispose();
            _bitmap.Dispose();
        };
    }

    /// <summary>Raised after the viewer moves or turns.</summary>
    public event EventHandler? ViewerMoved;

    public CellLocation Cell { get; private set; }

    public int Facing { get; private set; }

    public MapRecord? Map => _map;

    /// <summary>Shows a map at a cell and facing (0 = +row, 1 = +col, 2 = -row, 3 = -col).</summary>
    public void ShowAt(MapRecord map, CellLocation cell, int facing)
    {
        _map = map;
        Cell = cell;
        Facing = facing & 3;
        Render();
        ViewerMoved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Redraws after the map was edited (or replaced by another map).</summary>
    public void SetMap(MapRecord? map)
    {
        if (map != null && map != _map)
        {
            ShowAt(map, FirstCell(map), 0);
            return;
        }

        Render();
    }

    private static CellLocation FirstCell(MapRecord map)
    {
        for (var b = 0; b < MapRecord.BlockCount; b++)
        {
            if (map.BlockHasContent(b))
            {
                return new CellLocation(b, 0, 0);
            }
        }

        return new CellLocation(0, 0, 0);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && HandleKey(e.KeyData))
        {
            e.Handled = true;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _view.Focus();
    }

    private bool HandleKey(Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Up:
            case Keys.W:
                Walk(0);
                return true;
            case Keys.Down:
            case Keys.S:
                Walk(2);
                return true;
            case Keys.Left:
            case Keys.A:
                Turn(3);
                return true;
            case Keys.Right:
            case Keys.D:
                Turn(1);
                return true;
            case Keys.Q:
                Walk(3);
                return true;
            case Keys.E:
                Walk(1);
                return true;
            case Keys.G:
                _walkThroughWalls = !_walkThroughWalls;
                Render();
                return true;
            case Keys.P:
                _animTimer.Enabled = !_animTimer.Enabled;
                return true;
            case Keys.Escape:
                Close();
                return true;
        }

        return false;
    }

    private void Turn(int quarter)
    {
        Facing = (Facing + quarter) & 3;
        Render();
        ViewerMoved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Steps relative to the facing (0 ahead, 1 right, 2 back, 3 left). Walls (value 2) block unless walking through walls.</summary>
    private void Walk(int relative)
    {
        if (_map == null)
        {
            return;
        }

        var direction = (Facing + relative) & 3;
        var next = _map.Step(Cell, direction);
        if (next == null || (!_walkThroughWalls && _map.GetWall(Cell.Block, Cell.Row, Cell.Col, direction) == 2))
        {
            System.Media.SystemSounds.Beep.Play();
            return;
        }

        Cell = next.Value;
        Render();
        ViewerMoved?.Invoke(this, EventArgs.Empty);
    }

    private void Render()
    {
        if (_map == null)
        {
            return;
        }

        var ops = _builder.Build(_map, Cell.Block, Cell.Row, Cell.Col, Facing, _anim);
        var view = MazeAssets.Viewport(_assets.RenderScreen(ops));
        var argb = new int[view.Length];
        for (var i = 0; i < view.Length; i++)
        {
            argb[i] = unchecked((int)0xFF000000) | MazeAssets.Palette[view[i]];
        }

        var data = _bitmap.LockBits(new Rectangle(0, 0, _bitmap.Width, _bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < _bitmap.Height; y++)
            {
                Marshal.Copy(argb, y * _bitmap.Width, data.Scan0 + (y * data.Stride), _bitmap.Width);
            }
        }
        finally
        {
            _bitmap.UnlockBits(data);
        }

        _view.Invalidate();
        var wcol = _map.GetOriginColumn(Cell.Block) + Cell.Col;
        var wrow = _map.GetOriginRow(Cell.Block) + Cell.Row;
        var ahead = _map.GetWall(Cell.Block, Cell.Row, Cell.Col, Facing);
        var aheadName = ahead >= 0 && ahead < GameConstants.WallNames.Length ? GameConstants.WallNames[ahead] : ahead.ToString();
        _status.Text = $"map {_map.MapIndex}  block {Cell.Block}  local ({Cell.Col},{Cell.Row})  world ({wcol},{wrow})  facing {Directions.ShortName(Facing)} ({Facing})  ahead: {aheadName}"
                       + (_walkThroughWalls ? "  [walk through walls]" : string.Empty);
    }

    /// <summary>Draws the 176x112 view scaled by whole pixels, centred.</summary>
    private sealed class ViewBox : Control
    {
        public ViewBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.Black;
            TabStop = true;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(keyData);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
        }

        public Image? Image { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Image == null)
            {
                return;
            }

            var scale = Math.Max(1, Math.Min(Width / Image.Width, Height / Image.Height));
            var w = Image.Width * scale;
            var h = Image.Height * scale;
            e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(Image, new Rectangle((Width - w) / 2, (Height - h) / 2, w, h));
        }
    }
}
