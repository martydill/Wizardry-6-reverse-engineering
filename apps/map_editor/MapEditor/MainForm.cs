using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MapEditor;

internal sealed partial class MainForm : Form
{
    private const int UndoLimit = 200;

    private readonly MapCanvas _canvas = new MapCanvas { Dock = DockStyle.Fill };
    private readonly ListBox _mapList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly TabControl _tabs = new TabControl { Dock = DockStyle.Fill };
    private readonly ToolStripStatusLabel _statusLabel = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _namesLabel = new ToolStripStatusLabel();
    private readonly Dictionary<EditTool, ToolStripButton> _toolButtons = new Dictionary<EditTool, ToolStripButton>();
    private readonly ToolStripComboBox _wallValueCombo = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly ToolStripComboBox _featureCombo = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly ToolStripComboBox _facingCombo = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly ToolStripComboBox _newEventCombo = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
    private readonly Stack<byte[]> _undo = new Stack<byte[]>();
    private readonly Stack<byte[]> _redo = new Stack<byte[]>();

    private MapDocument? _document;
    private GameText? _gameText;
    private Maze3DForm? _maze3D;
    private MazeAssets? _mazeAssets;
    private string? _mazeAssetsFolder;
    private int _mapIndex;
    private bool _dirty;
    private bool _updatingMapList;
    private BlockClipboard? _blockClipboard;

    public MainForm(string? initialPath = null)
    {
        Text = "Wizardry 6 Map Editor";
        Width = 1600;
        Height = 960;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        BuildUi();
        ApplyStyle();
        RefreshAll();

        if (initialPath != null)
        {
            Shown += (_, __) => OpenDocument(initialPath);
        }
    }

    private MapRecord? CurrentMap => _document?.Maps[_mapIndex];

    private INameLookup Names => (INameLookup?)_gameText ?? NullNameLookup.Instance;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!e.Cancel && !ConfirmDiscardChanges())
        {
            e.Cancel = true;
        }

        base.OnFormClosing(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Single-key tool shortcuts, only while the map has focus.
        if (_canvas.Focused && (keyData & (Keys.Control | Keys.Alt)) == 0)
        {
            var tool = (keyData & Keys.KeyCode) switch
            {
                Keys.S => EditTool.Select,
                Keys.W => EditTool.Wall,
                Keys.F => EditTool.Feature,
                Keys.A => EditTool.SpecialA,
                Keys.B => EditTool.SpecialB,
                Keys.L => EditTool.LairSeed,
                Keys.E => EditTool.PlaceEvent,
                Keys.P => EditTool.PartyStart,
                _ => (EditTool?)null,
            };
            if (tool != null)
            {
                SetTool(tool.Value);
                return true;
            }

            var digit = (keyData & Keys.KeyCode) - Keys.D0;
            if (digit >= 0 && digit <= 3)
            {
                _wallValueCombo.SelectedIndex = digit;
                SetTool(EditTool.Wall);
                return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ------------------------------------------------------------------ layout

    private void BuildUi()
    {
        var menu = BuildMenu();
        var toolStrip = BuildToolStrip();

        var status = new StatusStrip();
        status.Items.Add(_statusLabel);
        status.Items.Add(_namesLabel);

        var leftPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };
        leftPanel.Controls.Add(_mapList);
        leftPanel.Controls.Add(new Label { Text = "Maps", Dock = DockStyle.Top, Height = 22, Font = new Font(Font, FontStyle.Bold) });
        _mapList.SelectedIndexChanged += (_, __) =>
        {
            if (!_updatingMapList && _mapList.SelectedIndex >= 0)
            {
                SelectMap(_mapList.SelectedIndex);
            }
        };

        _tabs.TabPages.Add(new TabPage("Cell") { Controls = { BuildCellTab() }, AutoScroll = true });
        _tabs.TabPages.Add(new TabPage("Block") { Controls = { BuildBlockTab() }, AutoScroll = true });
        _tabs.TabPages.Add(new TabPage("Encounters") { Controls = { BuildEncounterTab() } });
        _tabs.TabPages.Add(new TabPage("Events") { Controls = { BuildEventsTab() } });
        _tabs.TabPages.Add(new TabPage("Flags && Header") { Controls = { BuildHeaderTab() }, AutoScroll = true });
        _tabs.TabPages.Add(new TabPage("Party") { Controls = { BuildPartyTab() }, AutoScroll = true });

        var rightSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel2 };
        rightSplit.Panel1.Controls.Add(_canvas);
        rightSplit.Panel2.Controls.Add(_tabs);

        var mainSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel1 };
        mainSplit.Panel1.Controls.Add(leftPanel);
        mainSplit.Panel2.Controls.Add(rightSplit);

        Controls.Add(mainSplit);
        Controls.Add(toolStrip);
        Controls.Add(menu);
        Controls.Add(status);
        MainMenuStrip = menu;

        Load += (_, __) =>
        {
            mainSplit.SplitterDistance = 150;
            rightSplit.SplitterDistance = Math.Max(300, rightSplit.Width - 620);
        };

        _canvas.EditStarting += (_, __) => PushUndo();
        _canvas.EditFinished += (_, __) => AfterEdit();
        _canvas.SelectionChanged += (_, __) => RefreshCellPanel();
        _canvas.HoverChanged += (_, hit) => UpdateStatus(hit);
        _canvas.PlaceEventRequested += (_, cell) => AddEventAt(cell);
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip();

        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(new ToolStripMenuItem("&Open...", null, (_, __) => OpenFileDialog(), Keys.Control | Keys.O));
        file.DropDownItems.Add(new ToolStripMenuItem("New &Blank NEWGAME.DBS", null, (_, __) => NewBlankDocument()));
        file.DropDownItems.Add(new ToolStripMenuItem("Load &Names From Game Folder...", null, (_, __) => LoadNamesDialog()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Save", null, (_, __) => Save(false), Keys.Control | Keys.S));
        file.DropDownItems.Add(new ToolStripMenuItem("Save &As...", null, (_, __) => Save(true), Keys.Control | Keys.Shift | Keys.S));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Import Map Record Into Current Slot...", null, (_, __) => ImportMap()));
        file.DropDownItems.Add(new ToolStripMenuItem("&Export Current Map Record...", null, (_, __) => ExportMap()));
        file.DropDownItems.Add(new ToolStripMenuItem("Copy Current Map Into &Another File...", null, (_, __) => CopyMapToFile()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (_, __) => Close()));

        var edit = new ToolStripMenuItem("&Edit");
        edit.DropDownItems.Add(new ToolStripMenuItem("&Undo", null, (_, __) => Undo(), Keys.Control | Keys.Z));
        edit.DropDownItems.Add(new ToolStripMenuItem("&Redo", null, (_, __) => Redo(), Keys.Control | Keys.Y));
        edit.DropDownItems.Add(new ToolStripSeparator());
        edit.DropDownItems.Add(new ToolStripMenuItem("&Copy Block Cells", null, (_, __) => CopyBlock(), Keys.Control | Keys.Shift | Keys.C));
        edit.DropDownItems.Add(new ToolStripMenuItem("&Paste Block Cells", null, (_, __) => PasteBlock(), Keys.Control | Keys.Shift | Keys.V));
        edit.DropDownItems.Add(new ToolStripMenuItem("Clear Current &Map...", null, (_, __) => ClearMap()));

        var view = new ToolStripMenuItem("&View");
        view.DropDownItems.Add(new ToolStripMenuItem("Zoom to &Fit", null, (_, __) => _canvas.FitToWindow(), Keys.Control | Keys.D0));
        view.DropDownItems.Add(new ToolStripMenuItem("Zoom &In", null, (_, __) => _canvas.Zoom(4), Keys.Control | Keys.Oemplus));
        view.DropDownItems.Add(new ToolStripMenuItem("Zoom &Out", null, (_, __) => _canvas.Zoom(-4), Keys.Control | Keys.OemMinus));
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(LayerToggle("&Grid", () => _canvas.ShowGrid, v => _canvas.ShowGrid = v));
        view.DropDownItems.Add(LayerToggle("&Features", () => _canvas.ShowFeatures, v => _canvas.ShowFeatures = v));
        view.DropDownItems.Add(LayerToggle("&Special Bits", () => _canvas.ShowSpecials, v => _canvas.ShowSpecials = v));
        view.DropDownItems.Add(LayerToggle("&Lairs", () => _canvas.ShowLair, v => _canvas.ShowLair = v));
        view.DropDownItems.Add(LayerToggle("&Events", () => _canvas.ShowEvents, v => _canvas.ShowEvents = v));
        view.DropDownItems.Add(LayerToggle("&Block Labels", () => _canvas.ShowBlockLabels, v => _canvas.ShowBlockLabels = v));
        view.DropDownItems.Add(LayerToggle("&Unused Blocks", () => _canvas.ShowUnusedBlocks, v => _canvas.ShowUnusedBlocks = v));
        var trueLayout = new ToolStripMenuItem("&True World Positions") { CheckOnClick = true };
        trueLayout.CheckedChanged += (_, __) =>
        {
            _canvas.TrueWorldLayout = trueLayout.Checked;
            _canvas.RefreshMap(true);
        };
        view.DropDownItems.Add(trueLayout);
        var rowZeroTop = new ToolStripMenuItem("Row 0 at Top (&Mirrored)") { CheckOnClick = true };
        rowZeroTop.CheckedChanged += (_, __) =>
        {
            _canvas.RowsUp = !rowZeroTop.Checked;
            _canvas.RefreshMap(true);
        };
        view.DropDownItems.Add(rowZeroTop);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(new ToolStripMenuItem("&3D View...", null, (_, __) => Open3DView(), Keys.F3));
        view.DropDownItems.Add(new ToolStripMenuItem("Move 3D View to &Selected Cell", null, (_, __) => Move3DViewToSelection(), Keys.Shift | Keys.F3));

        var tools = new ToolStripMenuItem("&Tools");
        tools.DropDownItems.Add(new ToolStripMenuItem("&Validate", null, (_, __) => ShowValidation(), Keys.F7));
        tools.DropDownItems.Add(new ToolStripMenuItem("&Normalize Event Tables", null, (_, __) => NormalizeEventTables()));

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(new ToolStripMenuItem("&Legend and Shortcuts", null, (_, __) => ShowHelp(), Keys.F1));

        menu.Items.AddRange(new ToolStripItem[] { file, edit, view, tools, help });
        return menu;
    }

    private ToolStripMenuItem LayerToggle(string text, Func<bool> get, Action<bool> set)
    {
        var item = new ToolStripMenuItem(text) { Checked = get(), CheckOnClick = true };
        item.CheckedChanged += (_, __) =>
        {
            set(item.Checked);
            _canvas.RefreshMap();
        };
        return item;
    }

    private ToolStrip BuildToolStrip()
    {
        var strip = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 2, 4, 2) };
        AddToolButton(strip, EditTool.Select, "Select (S)", "Click a cell to inspect and edit it. Arrow keys move.");
        AddToolButton(strip, EditTool.Wall, "Wall (W)", "Click near a cell side to set that wall. Right-click clears. Keys 0-3 pick the value.");
        AddToolButton(strip, EditTool.Feature, "Feature (F)", "Paint the chosen feature. Wall-mounted features face the side you click nearest. Right-click clears.");
        AddToolButton(strip, EditTool.SpecialA, "Special A (A)", "Paint special bit A (pit/chute/water, by map). Right-click clears.");
        AddToolButton(strip, EditTool.SpecialB, "Special B (B)", "Paint special bit B (ceiling marker; rock on map 2). Right-click clears.");
        AddToolButton(strip, EditTool.LairSeed, "Lair Seed (L)", "Toggle a lair seed (max 5 per block; (0,0) cannot be a seed).");
        AddToolButton(strip, EditTool.PlaceEvent, "Event (E)", "Add an event of the chosen type to the clicked cell.");
        AddToolButton(strip, EditTool.PartyStart, "Party (P)", "Place the party (NEWGAME/SAVEGAME). Click near a side to set the facing.");
        strip.Items.Add(new ToolStripSeparator());

        strip.Items.Add(new ToolStripLabel("Wall:"));
        _wallValueCombo.Items.AddRange(GameConstants.WallNames.Cast<object>().ToArray());
        _wallValueCombo.SelectedIndex = 2;
        _wallValueCombo.SelectedIndexChanged += (_, __) => _canvas.WallValue = Math.Max(0, _wallValueCombo.SelectedIndex);
        strip.Items.Add(_wallValueCombo);

        strip.Items.Add(new ToolStripLabel("Feature:"));
        _featureCombo.Items.AddRange(GameConstants.Features.Cast<object>().ToArray());
        _featureCombo.SelectedIndex = 3;
        _featureCombo.SelectedIndexChanged += (_, __) => _canvas.FeatureId = Math.Max(0, _featureCombo.SelectedIndex);
        strip.Items.Add(_featureCombo);

        strip.Items.Add(new ToolStripLabel("Facing:"));
        _facingCombo.Items.AddRange(Directions.All.Cast<object>().ToArray());
        _facingCombo.SelectedIndex = 0;
        _facingCombo.SelectedIndexChanged += (_, __) => _canvas.FeatureFacing = Math.Max(0, _facingCombo.SelectedIndex);
        strip.Items.Add(_facingCombo);

        strip.Items.Add(new ToolStripLabel("New event:"));
        _newEventCombo.Items.AddRange(EventSchema.All.Cast<object>().ToArray());
        _newEventCombo.SelectedItem = EventSchema.Get(0x10);
        strip.Items.Add(_newEventCombo);

        SetTool(EditTool.Select);
        return strip;
    }

    private void AddToolButton(ToolStrip strip, EditTool tool, string text, string tip)
    {
        var button = new ToolStripButton(text) { ToolTipText = tip, CheckOnClick = false, DisplayStyle = ToolStripItemDisplayStyle.Text };
        button.Click += (_, __) => SetTool(tool);
        _toolButtons[tool] = button;
        strip.Items.Add(button);
    }

    private void SetTool(EditTool tool)
    {
        _canvas.Tool = tool;
        foreach (var pair in _toolButtons)
        {
            pair.Value.Checked = pair.Key == tool;
        }

        _canvas.Invalidate();
    }

    private void ApplyStyle()
    {
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = Color.FromArgb(245, 247, 250);
        foreach (var grid in new[] { _encounterGrid, _eventGrid, _npcGrid, _effectsGrid })
        {
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(220, 236, 255);
            grid.DefaultCellStyle.SelectionForeColor = Color.Black;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 252);
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
            grid.EnableHeadersVisualStyles = false;
            grid.RowHeadersVisible = false;
        }
    }

    // ------------------------------------------------------------------ files

    private bool ConfirmDiscardChanges()
    {
        if (!_dirty)
        {
            return true;
        }

        var answer = MessageBox.Show(this, "Save changes before continuing?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        if (answer == DialogResult.Cancel)
        {
            return false;
        }

        return answer == DialogResult.No || Save(false);
    }

    private void OpenFileDialog()
    {
        if (!ConfirmDiscardChanges())
        {
            return;
        }

        using (var dialog = new OpenFileDialog
        {
            Title = "Open Wizardry 6 map file",
            Filter = "Wizardry 6 map files (NEWGAME.DBS;SAVEGAME.DBS;SCENARIO.DBS)|NEWGAME.DBS;SAVEGAME.DBS;SCENARIO.DBS;*.DBS|All files (*.*)|*.*",
        })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                OpenDocument(dialog.FileName);
            }
        }
    }

    private void OpenDocument(string path)
    {
        try
        {
            _document = MapDocument.Load(path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "Could not open file", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _undo.Clear();
        _redo.Clear();
        _dirty = false;
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder != null && (_gameText == null || _gameText.Folder != folder))
        {
            var text = GameText.Load(folder);
            if (text.HasScenario || text.MessageCount > 0)
            {
                SetGameText(text);
            }
        }

        var startMap = _document.Party != null && _document.Party.CurrentMap < MapDocument.MapCount ? _document.Party.CurrentMap : 0;
        SelectMap(startMap, recenter: true);
        var problems = _document.Validate().ToList();
        _statusLabel.Text = $"Opened {path} ({_document.Kind}, 0x{_document.Length:X} bytes)" + (problems.Count > 0 ? $" - {problems.Count} validation notes (F7)" : string.Empty);
    }

    private void NewBlankDocument()
    {
        if (!ConfirmDiscardChanges())
        {
            return;
        }

        _document = MapDocument.CreateBlankWorld();
        var map = _document.Maps[0];
        map.SetOriginColumn(0, 120);
        map.SetOriginRow(0, 110);
        map.WallBlockBorder(0, 2);
        map.RebuildFirstEventIndex();
        for (var i = 1; i < MapDocument.MapCount; i++)
        {
            _document.Maps[i].RebuildFirstEventIndex();
        }

        _document.Party!.PlaceParty(map, new CellLocation(0, 1, 1), 0);
        _undo.Clear();
        _redo.Clear();
        _dirty = true;
        SelectMap(0, recenter: true);
        _statusLabel.Text = "New blank NEWGAME.DBS. Note: the game expects all its maps; a blank file is a starting point for experiments.";
    }

    private void LoadNamesDialog()
    {
        using (var dialog = new FolderBrowserDialog { Description = "Choose the Wizardry 6 game folder (SCENARIO.DBS, MASTER.HDR, DISK.HDR, MSG.DBS, MSG.HDR, MISC.HDR)" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            var text = GameText.Load(dialog.SelectedPath);
            if (!text.HasScenario && text.MessageCount == 0)
            {
                MessageBox.Show(this, "No SCENARIO.DBS/MASTER.HDR/DISK.HDR or MSG.DBS/MSG.HDR/MISC.HDR were found in that folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetGameText(text);
            RefreshAll();
        }
    }

    private void SetGameText(GameText text)
    {
        _gameText = text;
        _canvas.Names = text;
        _eventEditor.Names = text;
        _eventEditor.GameText = text;
        _namesLabel.Text = $"Names: {(text.HasScenario ? "scenario" : "no scenario")}, {text.MessageCount} messages";
    }

    private bool Save(bool saveAs)
    {
        if (_document == null)
        {
            return false;
        }

        var path = _document.FilePath;
        if (saveAs || path == null)
        {
            using (var dialog = new SaveFileDialog
            {
                Title = "Save map file",
                Filter = "DBS files (*.DBS)|*.DBS|All files (*.*)|*.*",
                FileName = path != null ? Path.GetFileName(path) : "NEWGAME.DBS",
                InitialDirectory = path != null ? Path.GetDirectoryName(path) : null,
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return false;
                }

                path = dialog.FileName;
            }
        }

        var overlaps = _document.Maps.SelectMany(m => m.FindOverlappingBlocks().Select(o => $"map {m.MapIndex}: blocks {o.First} and {o.Second}")).ToList();
        if (overlaps.Count > 0)
        {
            var answer = MessageBox.Show(this, "Some live blocks overlap, which the game cannot resolve reliably:\n\n" + string.Join("\n", overlaps) + "\n\nSave anyway?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                return false;
            }
        }

        try
        {
            _document.Save(path!);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Could not save file", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        _dirty = false;
        RefreshAll();
        _statusLabel.Text = $"Saved {path}. The first save of a file keeps the original as {Path.GetFileName(path)}.bak.";
        return true;
    }

    private void ImportMap()
    {
        if (_document == null)
        {
            return;
        }

        using (var dialog = new OpenFileDialog { Title = "Import map record", Filter = "Map records (*.w6map)|*.w6map|DBS files (*.DBS)|*.DBS|All files (*.*)|*.*" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            try
            {
                byte[] record;
                var info = new FileInfo(dialog.FileName);
                if (info.Length == MapRecord.Size)
                {
                    record = File.ReadAllBytes(dialog.FileName);
                }
                else
                {
                    var source = MapDocument.Load(dialog.FileName);
                    var choice = AskNumber("Import map", $"Which map (0-15) of {info.Name}?", _mapIndex, 0, 15);
                    if (choice == null)
                    {
                        return;
                    }

                    record = source.ExportMap(choice.Value);
                }

                PushUndo();
                _document.ImportMap(_mapIndex, record);
                AfterEdit(recenter: true);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException)
            {
                MessageBox.Show(this, ex.Message, "Could not import", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private void ExportMap()
    {
        if (_document == null)
        {
            return;
        }

        using (var dialog = new SaveFileDialog { Title = "Export map record", Filter = "Map records (*.w6map)|*.w6map", FileName = $"map{_mapIndex:D2}.w6map" })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                CurrentMap!.NormalizeEvents();
                File.WriteAllBytes(dialog.FileName, _document.ExportMap(_mapIndex));
                _statusLabel.Text = $"Exported map {_mapIndex} to {dialog.FileName}.";
            }
        }
    }

    /// <summary>Writes the current map into the same slot of another file, e.g. from NEWGAME.DBS into SCENARIO.DBS.</summary>
    private void CopyMapToFile()
    {
        if (_document == null)
        {
            return;
        }

        using (var dialog = new OpenFileDialog { Title = $"Copy map {_mapIndex} into which file?", Filter = "DBS files (*.DBS)|*.DBS|All files (*.*)|*.*" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            try
            {
                var target = MapDocument.Load(dialog.FileName);
                CurrentMap!.NormalizeEvents();
                target.ImportMap(_mapIndex, _document.ExportMap(_mapIndex));
                target.Save(dialog.FileName);
                _statusLabel.Text = $"Copied map {_mapIndex} into {dialog.FileName} ({target.Kind}).";
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Could not copy map", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private int? AskNumber(string title, string prompt, int value, int min, int max)
    {
        using (var form = new Form { Text = title, Width = 340, Height = 150, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false })
        {
            var label = new Label { Text = prompt, Left = 12, Top = 12, Width = 300 };
            var numeric = new NumericUpDown { Left = 12, Top = 38, Width = 100, Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)) };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 150, Top = 70, Width = 75 };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 232, Top = 70, Width = 75 };
            form.Controls.AddRange(new Control[] { label, numeric, ok, cancel });
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            return form.ShowDialog(this) == DialogResult.OK ? (int)numeric.Value : (int?)null;
        }
    }

    // ------------------------------------------------------------------ undo and refresh

    private void PushUndo()
    {
        if (_document == null)
        {
            return;
        }

        _undo.Push(_document.CurrentBytes());
        if (_undo.Count > UndoLimit)
        {
            var keep = _undo.Take(UndoLimit).Reverse().ToList();
            _undo.Clear();
            foreach (var snapshot in keep)
            {
                _undo.Push(snapshot);
            }
        }

        _redo.Clear();
        _dirty = true;
    }

    private void Undo()
    {
        if (_document == null || _undo.Count == 0)
        {
            return;
        }

        _redo.Push(_document.CurrentBytes());
        _document.Restore(_undo.Pop());
        _dirty = true;
        AfterEdit();
    }

    private void Redo()
    {
        if (_document == null || _redo.Count == 0)
        {
            return;
        }

        _undo.Push(_document.CurrentBytes());
        _document.Restore(_redo.Pop());
        _dirty = true;
        AfterEdit();
    }

    private void AfterEdit(bool recenter = false)
    {
        _dirty = true;
        _canvas.RefreshMap(recenter);
        RefreshPanels();
        UpdateTitle();
        RefreshMapList();
        _maze3D?.SetMap(CurrentMap);
    }

    private void SelectMap(int index, bool recenter = true)
    {
        _mapIndex = index;

        _canvas.Party = _document?.Party;
        _canvas.SetMap(CurrentMap);
        if (_maze3D != null && CurrentMap != null && _maze3D.Map != CurrentMap)
        {
            var (cell, facing) = Start3DPosition();
            _maze3D.ShowAt(CurrentMap, cell, facing);
        }

        _canvas.Viewer = _maze3D != null && _maze3D.Map == CurrentMap ? (_maze3D.Cell, _maze3D.Facing) : ((CellLocation, int)?)null;
        _canvas.RefreshMap(recenter);
        _eventEditor.SetEvent(CurrentMap, -1);
        RefreshAll();
    }

    private void RefreshAll()
    {
        RefreshMapList();
        RefreshPanels();
        UpdateTitle();
        _maze3D?.SetMap(CurrentMap);
        _canvas.Invalidate();
    }

    // ------------------------------------------------------------------ 3D view

    private void Open3DView()
    {
        if (CurrentMap == null)
        {
            return;
        }

        if (_maze3D != null)
        {
            _maze3D.Activate();
            return;
        }

        var assets = LoadMazeAssets();
        if (assets == null)
        {
            return;
        }

        _maze3D = new Maze3DForm(assets) { Owner = this, StartPosition = FormStartPosition.Manual };
        _maze3D.Location = new Point(Right - _maze3D.Width - 40, Top + 80);
        _maze3D.ViewerMoved += (_, __) =>
        {
            if (_maze3D != null && _maze3D.Map == CurrentMap)
            {
                _canvas.Viewer = (_maze3D.Cell, _maze3D.Facing);
                _canvas.EnsureVisible(_maze3D.Cell);
                _canvas.Invalidate();
            }
        };
        _maze3D.FormClosed += (_, __) =>
        {
            _maze3D = null;
            _canvas.Viewer = null;
            _canvas.Invalidate();
        };
        var (cell, facing) = Start3DPosition();
        _maze3D.ShowAt(CurrentMap, cell, facing);
        _maze3D.Show();
    }

    private void Move3DViewToSelection()
    {
        if (_maze3D == null)
        {
            Open3DView();
            return;
        }

        if (CurrentMap != null && _canvas.SelectedCell != null)
        {
            _maze3D.ShowAt(CurrentMap, _canvas.SelectedCell.Value, _maze3D.Facing);
        }
    }

    /// <summary>Selected cell, else the party if it is on this map, else the first used block.</summary>
    private (CellLocation Cell, int Facing) Start3DPosition()
    {
        var map = CurrentMap!;
        var party = _document?.Party;
        var partyHere = party != null && party.CurrentMap == map.MapIndex && party.Block < MapRecord.BlockCount && party.LocalRow < 8 && party.LocalColumn < 8;
        var facing = partyHere ? party!.Facing & 3 : 0;
        if (_canvas.SelectedCell != null)
        {
            return (_canvas.SelectedCell.Value, facing);
        }

        if (partyHere)
        {
            return (new CellLocation(party!.Block, party.LocalRow, party.LocalColumn), facing);
        }

        for (var b = 0; b < MapRecord.BlockCount; b++)
        {
            if (map.BlockHasContent(b))
            {
                return (new CellLocation(b, 0, 0), 0);
            }
        }

        return (new CellLocation(0, 0, 0), 0);
    }

    /// <summary>MAZEDATA.EGA and the maze pictures, from the game folder (asks for it when the open file is not in one).</summary>
    private MazeAssets? LoadMazeAssets()
    {
        var candidates = new[] { _gameText?.Folder, _document?.FilePath != null ? Path.GetDirectoryName(Path.GetFullPath(_document.FilePath)) : null, _mazeAssetsFolder };
        var folder = candidates.FirstOrDefault(f => !string.IsNullOrEmpty(f) && GameText.FindFile(f!, "MAZEDATA.EGA") != null);
        if (folder == null)
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose the Wizardry 6 game folder (MAZEDATA.EGA, MON01.PIC, MON02.PIC, SCENARIO.DBS)" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return null;
                }

                folder = dialog.SelectedPath;
            }

            if (GameText.FindFile(folder, "MAZEDATA.EGA") == null)
            {
                MessageBox.Show(this, "MAZEDATA.EGA was not found in that folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
        }

        if (_mazeAssets != null && _mazeAssetsFolder == folder)
        {
            return _mazeAssets;
        }

        try
        {
            var text = _gameText != null && _gameText.Folder == folder ? _gameText : GameText.Load(folder!);
            _mazeAssets = MazeAssets.Load(folder!, text);
            _mazeAssetsFolder = folder;
            return _mazeAssets;
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Could not load the maze graphics", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return null;
        }
    }

    private void RefreshMapList()
    {
        _updatingMapList = true;
        try
        {
            _mapList.BeginUpdate();
            _mapList.Items.Clear();
            if (_document != null)
            {
                for (var i = 0; i < MapDocument.MapCount; i++)
                {
                    var map = _document.Maps[i];
                    var text = $"Map {i}";
                    if (!Enumerable.Range(0, MapRecord.BlockCount).Any(map.IsBlockLive))
                    {
                        text += " (empty)";
                    }
                    else
                    {
                        text += $"  [{Enumerable.Range(0, 12).Count(map.IsBlockLive)} blk, {map.UsedEventCount} ev]";
                    }

                    if (_document.Party != null && _document.Party.CurrentMap == i)
                    {
                        text += " *";
                    }

                    _mapList.Items.Add(text);
                }

                _mapList.SelectedIndex = _mapIndex;
            }

            _mapList.EndUpdate();
        }
        finally
        {
            _updatingMapList = false;
        }
    }

    private void RefreshPanels()
    {
        RefreshCellPanel();
        RefreshBlockPanel();
        RefreshEncounterGrid();
        RefreshEventGrid();
        RefreshHeaderPanel();
        RefreshPartyPanel();
    }

    private void UpdateTitle()
    {
        var name = _document?.FilePath != null ? Path.GetFileName(_document.FilePath) : _document != null ? "(new file)" : null;
        Text = "Wizardry 6 Map Editor" + (name != null ? $" - {name} [{_document!.Kind}] - map {_mapIndex}" : string.Empty) + (_dirty ? " *" : string.Empty);
    }

    private void UpdateStatus(MapHit? hit)
    {
        var map = CurrentMap;
        if (map == null || hit == null)
        {
            return;
        }

        var cell = hit.Value.Cell;
        var worldCol = map.GetOriginColumn(cell.Block) + cell.Col;
        var worldRow = map.GetOriginRow(cell.Block) + cell.Row;
        var walls = string.Join(" ", Enumerable.Range(0, 4).Select(d => $"{Directions.ShortName(d)}={map.GetWall(cell.Block, cell.Row, cell.Col, d)}"));
        var feature = map.GetFeature(cell.Block, cell.Row, cell.Col);
        var text = $"world ({worldCol},{worldRow})  block {cell.Block} local (col {cell.Col}, row {cell.Row})  walls {walls}";
        if (feature != 0)
        {
            text += $"  feature {GameConstants.Feature(feature).Label} facing {Directions.ShortName(map.GetFeatureFacing(cell.Block, cell.Row, cell.Col))}";
        }

        var events = map.EventsAt(cell.Block, cell.Row, cell.Col).ToList();
        if (events.Count > 0)
        {
            text += "  | " + string.Join("; ", events.Select(e => $"#{e.Index} {EventSchema.Describe(e, Names)}"));
        }

        _statusLabel.Text = text;
    }

    // ------------------------------------------------------------------ map-level commands

    private void ShowValidation()
    {
        if (_document == null)
        {
            return;
        }

        var problems = _document.Validate().ToList();
        var text = problems.Count == 0 ? "No problems found." : string.Join(Environment.NewLine, problems);
        using (var form = new Form { Text = "Validation", Width = 820, Height = 520, StartPosition = FormStartPosition.CenterParent })
        {
            form.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, Text = text, Font = new Font(FontFamily.GenericMonospace, 9f), WordWrap = false });
            form.ShowDialog(this);
        }
    }

    private void NormalizeEventTables()
    {
        if (_document == null)
        {
            return;
        }

        PushUndo();
        var changed = _document.Maps.Count(m => m.NormalizeEvents());
        AfterEdit();
        _statusLabel.Text = changed == 0 ? "All event tables were already in the game's layout." : $"Reordered the event tables of {changed} map(s).";
    }

    private void ClearMap()
    {
        if (CurrentMap == null)
        {
            return;
        }

        if (MessageBox.Show(this, $"Erase every field of map {_mapIndex}?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        PushUndo();
        Array.Clear(CurrentMap.Data, 0, MapRecord.Size);
        CurrentMap.RebuildFirstEventIndex();
        AfterEdit(recenter: true);
    }

    private void CopyBlock()
    {
        var map = CurrentMap;
        if (map == null)
        {
            return;
        }

        _blockClipboard = BlockClipboard.Copy(map, SelectedBlock);
        _statusLabel.Text = $"Copied the cells of block {SelectedBlock}.";
    }

    private void PasteBlock()
    {
        var map = CurrentMap;
        if (map == null || _blockClipboard == null)
        {
            return;
        }

        PushUndo();
        _blockClipboard.PasteInto(map, SelectedBlock);
        AfterEdit();
        _statusLabel.Text = $"Pasted cells into block {SelectedBlock}.";
    }

    private void ShowHelp()
    {
        const string text =
            "Map drawing: +row (direction 0) points up (\"N\") and +col (direction 1) points right (\"E\"), as in the game's 3D view. " +
            "View > Row 0 at Top flips the map to the older, mirrored layout.\r\n\r\n" +
            "Walls: white = solid (2), green dashed = doorway (1), orange with a brown leaf = door (3). Dotted grey edges have no neighbouring block; " +
            "the game reads them as solid (open on maps 10 and 12). Each edge is stored once, in the cell on its -row/-col side.\r\n\r\n" +
            "Features: wall-mounted features are bars on the side they face; floor features are squares; ceiling holes are circles.\r\n" +
            "Special A: dark = pit, blue = water, grey = no effect on this map. Special B: purple hatching.\r\n" +
            "Lairs: red tint = cells the game's flood fill marks from the lair seeds (red circles).\r\n" +
            "Events: letters in cells (T teleport, $ treasure, C combat, N NPC, D lock/secret, X trap, M message, ...). The party is the green arrow; the 3D view (F3) is the magenta arrow.\r\n\r\n" +
            "Tools: S select, W wall, F feature, A special A, B special B, L lair seed, E event, P party. Keys 0-3 pick a wall value.\r\n" +
            "Left-drag paints, right-drag erases. Middle-drag pans; Ctrl+wheel zooms; arrow keys move the selection.\r\n\r\n" +
            "Saving writes the map records back in place, keeps every other byte of the file, regroups the event tables the way the game " +
            "expects (entries grouped by block, per-block first-entry index), and keeps a .bak copy of the original on the first save.";
        MessageBox.Show(this, text, "Legend and Shortcuts", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}

/// <summary>The per-cell contents of one block, for copy and paste between blocks or maps.</summary>
internal sealed class BlockClipboard
{
    private readonly int[,] _cells = new int[64, 6];
    private readonly int[,] _seeds = new int[MapRecord.LairSeedsPerBlock, 2];

    public static BlockClipboard Copy(MapRecord map, int block)
    {
        var clip = new BlockClipboard();
        for (var i = 0; i < 64; i++)
        {
            int row = i / 8, col = i % 8;
            clip._cells[i, 0] = map.GetWallA(block, row, col);
            clip._cells[i, 1] = map.GetWallB(block, row, col);
            clip._cells[i, 2] = map.GetFeature(block, row, col);
            clip._cells[i, 3] = map.GetFeatureFacing(block, row, col);
            clip._cells[i, 4] = map.GetSpecialA(block, row, col) ? 1 : 0;
            clip._cells[i, 5] = map.GetSpecialB(block, row, col) ? 1 : 0;
        }

        for (var s = 0; s < MapRecord.LairSeedsPerBlock; s++)
        {
            clip._seeds[s, 0] = map.GetLairSeedColumn(block, s);
            clip._seeds[s, 1] = map.GetLairSeedRow(block, s);
        }

        return clip;
    }

    public void PasteInto(MapRecord map, int block)
    {
        for (var i = 0; i < 64; i++)
        {
            int row = i / 8, col = i % 8;
            map.SetWallA(block, row, col, _cells[i, 0]);
            map.SetWallB(block, row, col, _cells[i, 1]);
            map.SetFeature(block, row, col, _cells[i, 2]);
            map.SetFeatureFacing(block, row, col, _cells[i, 3]);
            map.SetSpecialA(block, row, col, _cells[i, 4] != 0);
            map.SetSpecialB(block, row, col, _cells[i, 5] != 0);
        }

        for (var s = 0; s < MapRecord.LairSeedsPerBlock; s++)
        {
            map.SetLairSeed(block, s, _seeds[s, 0], _seeds[s, 1]);
        }
    }
}
