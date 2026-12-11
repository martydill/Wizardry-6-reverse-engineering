using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace MapEditor;

internal sealed partial class MainForm
{
    // Cell tab
    private readonly Label _cellTitle = UiHelpers.Label("No cell selected", bold: true);
    private readonly ComboBox _cellFeature = UiHelpers.Combo(GameConstants.Features.Select(f => f.Label), 220);
    private readonly ComboBox _cellFacing = UiHelpers.Combo(Directions.All, 120);
    private readonly ComboBox[] _cellWalls = new ComboBox[4];
    private readonly Label[] _cellWallNotes = new Label[4];
    private readonly CheckBox _cellSpecialA = new CheckBox { AutoSize = true };
    private readonly CheckBox _cellSpecialB = new CheckBox { AutoSize = true };
    private readonly Label _cellLair = UiHelpers.Label(string.Empty);
    private readonly ListBox _cellEvents = new ListBox { Width = 420, Height = 140, HorizontalScrollbar = true };
    private bool _updatingCell;

    // Block tab
    private readonly ComboBox _blockCombo = UiHelpers.Combo(Enumerable.Range(0, MapRecord.BlockCount).Select(b => $"Block {b}"), 120);
    private readonly NumericUpDown _originCol = UiHelpers.Numeric(0, 255);
    private readonly NumericUpDown _originRow = UiHelpers.Numeric(0, 255);
    private readonly Label _blockInfo = new Label { AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(3, 6, 3, 6) };
    private readonly NumericUpDown _firstTable = UiHelpers.Numeric(0, 15, width: 60);
    private readonly NumericUpDown _secondTable = UiHelpers.Numeric(0, 15, width: 60);
    private readonly NumericUpDown _firstChance = UiHelpers.Numeric(0, 255, width: 60);
    private readonly NumericUpDown[] _seedCols = new NumericUpDown[MapRecord.LairSeedsPerBlock];
    private readonly NumericUpDown[] _seedRows = new NumericUpDown[MapRecord.LairSeedsPerBlock];
    private bool _updatingBlock;

    // Encounters tab
    private readonly DataGridView _encounterGrid = new DataGridView { Dock = DockStyle.Fill };
    private bool _updatingEncounters;

    // Events tab
    private readonly DataGridView _eventGrid = new DataGridView { Dock = DockStyle.Fill };
    private readonly EventEditorPanel _eventEditor = new EventEditorPanel();
    private readonly CheckBox _showEmptyEvents = new CheckBox { Text = "Show empty slots", AutoSize = true };
    private readonly CheckBox _onlyCellEvents = new CheckBox { Text = "Only selected cell", AutoSize = true };
    private bool _updatingEvents;

    // Header tab
    private readonly CheckedListBox _mapFlags = new CheckedListBox { Width = 520, Height = 220, CheckOnClick = true, IntegralHeight = false };
    private readonly CheckedListBox _globalFlags = new CheckedListBox { Width = 520, Height = 150, CheckOnClick = true, IntegralHeight = false, MultiColumn = true, ColumnWidth = 85 };
    private readonly DataGridView _npcGrid = new DataGridView { Width = 520, Height = 240 };
    private readonly TextBox _installPath = new TextBox { Width = 300 };
    private readonly TextBox _runtimePath = new TextBox { Width = 300 };
    private readonly NumericUpDown _startupFlag = UiHelpers.Numeric(0, 255, hex: true);
    private readonly NumericUpDown _startupValue = UiHelpers.Numeric(0, 0xFFFF, hex: true);
    private readonly NumericUpDown[] _configBytes = new NumericUpDown[GameHeader.ConfigBytesSize];
    private readonly Label _headerNote = new Label { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Color.DimGray };
    private Panel? _headerContent;
    private bool _updatingHeader;

    // Party tab
    private readonly NumericUpDown[] _partyWords = new NumericUpDown[14];
    private readonly NumericUpDown _clock = UiHelpers.Numeric(0, 0, width: 120);
    private readonly NumericUpDown _lastRest = UiHelpers.Numeric(0, 0, width: 120);
    private readonly NumericUpDown _awake = UiHelpers.Numeric(0, 0, width: 120);
    private readonly DataGridView _effectsGrid = new DataGridView { Width = 520, Height = 200 };
    private readonly Label _partySize = UiHelpers.Label(string.Empty);
    private readonly Label _partyNote = new Label { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Color.DimGray };
    private Panel? _partyContent;
    private bool _updatingParty;

    private int SelectedBlock => Math.Max(0, _blockCombo.SelectedIndex);

    /// <summary>Runs an edit with an undo snapshot, then refreshes the map and panels.</summary>
    private void Apply(Action edit)
    {
        if (_document == null)
        {
            return;
        }

        PushUndo();
        edit();
        AfterEdit();
    }

    // ================================================================== Cell

    private Control BuildCellTab()
    {
        var table = UiHelpers.FormTable(130);
        UiHelpers.AddFullRow(table, _cellTitle);
        UiHelpers.AddRow(table, "Feature", _cellFeature);
        UiHelpers.AddRow(table, "Feature facing", _cellFacing);
        for (var d = 0; d < 4; d++)
        {
            var dir = d;
            _cellWalls[d] = UiHelpers.Combo(GameConstants.WallNames, 120);
            _cellWallNotes[d] = UiHelpers.Label(string.Empty);
            _cellWallNotes[d].ForeColor = Color.DimGray;
            _cellWalls[d].SelectedIndexChanged += (_, __) => EditCell((map, c) => map.SetWall(c.Block, c.Row, c.Col, dir, _cellWalls[dir].SelectedIndex));
            UiHelpers.AddRow(table, $"Wall {Directions.Name(d)}", UiHelpers.Flow(_cellWalls[d], _cellWallNotes[d]));
        }

        UiHelpers.AddRow(table, "Special A", _cellSpecialA);
        UiHelpers.AddRow(table, "Special B", _cellSpecialB);
        UiHelpers.AddRow(table, "Lair", _cellLair);
        UiHelpers.AddFullRow(table, UiHelpers.Label("Events in this cell (run in table order)", bold: true));
        UiHelpers.AddFullRow(table, _cellEvents);
        UiHelpers.AddFullRow(table, UiHelpers.Flow(
            UiHelpers.Button("Add event here", (_, __) =>
            {
                if (_canvas.SelectedCell != null)
                {
                    AddEventAt(_canvas.SelectedCell.Value);
                }
            }),
            UiHelpers.Button("Edit selected", (_, __) => OpenCellEvent()),
            UiHelpers.Button("Delete selected", (_, __) =>
            {
                if (_cellEvents.SelectedItem is CellEventItem item)
                {
                    DeleteEvent(item.Index);
                }
            }),
            UiHelpers.Button("Set party here", (_, __) => PlacePartyAtSelection())));

        _cellFeature.SelectedIndexChanged += (_, __) => EditCell((map, c) => map.SetFeature(c.Block, c.Row, c.Col, Math.Max(0, _cellFeature.SelectedIndex)));
        _cellFacing.SelectedIndexChanged += (_, __) => EditCell((map, c) => map.SetFeatureFacing(c.Block, c.Row, c.Col, Math.Max(0, _cellFacing.SelectedIndex)));
        _cellSpecialA.CheckedChanged += (_, __) => EditCell((map, c) => map.SetSpecialA(c.Block, c.Row, c.Col, _cellSpecialA.Checked));
        _cellSpecialB.CheckedChanged += (_, __) => EditCell((map, c) => map.SetSpecialB(c.Block, c.Row, c.Col, _cellSpecialB.Checked));
        _cellEvents.DoubleClick += (_, __) => OpenCellEvent();

        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        panel.Controls.Add(table);
        return panel;
    }

    private void EditCell(Action<MapRecord, CellLocation> edit)
    {
        if (_updatingCell || CurrentMap == null || _canvas.SelectedCell == null)
        {
            return;
        }

        var map = CurrentMap;
        var cell = _canvas.SelectedCell.Value;
        Apply(() => edit(map, cell));
    }

    private void RefreshCellPanel()
    {
        _updatingCell = true;
        try
        {
            var map = CurrentMap;
            var cell = _canvas.SelectedCell;
            var enabled = map != null && cell != null;
            foreach (var control in new Control[] { _cellFeature, _cellFacing, _cellSpecialA, _cellSpecialB, _cellEvents }.Concat(_cellWalls.Where(w => w != null)))
            {
                control.Enabled = enabled;
            }

            if (!enabled)
            {
                _cellTitle.Text = map == null ? "No file open" : "Select a cell on the map (Select tool)";
                _cellEvents.Items.Clear();
                _cellLair.Text = string.Empty;
                return;
            }

            var c = cell!.Value;
            if (_blockCombo.SelectedIndex != c.Block)
            {
                _blockCombo.SelectedIndex = c.Block;
            }

            var worldCol = map!.GetOriginColumn(c.Block) + c.Col;
            var worldRow = map.GetOriginRow(c.Block) + c.Row;
            _cellTitle.Text = $"Map {map.MapIndex}, block {c.Block}, local col {c.Col} row {c.Row}  (world col {worldCol}, row {worldRow})";
            UiHelpers.SetIndex(_cellFeature, map.GetFeature(c.Block, c.Row, c.Col));
            UiHelpers.SetIndex(_cellFacing, map.GetFeatureFacing(c.Block, c.Row, c.Col));
            for (var d = 0; d < 4; d++)
            {
                var edge = map.ResolveEdge(c.Block, c.Row, c.Col, d);
                _cellWalls[d].Enabled = edge != null;
                UiHelpers.SetIndex(_cellWalls[d], map.GetWall(c.Block, c.Row, c.Col, d));
                _cellWallNotes[d].Text = edge == null
                    ? $"no neighbour block: reads as {map.OutOfBoundsWallValue}"
                    : d < 2 ? $"plane {(edge.Value.PlaneA ? "A" : "B")} of this cell"
                    : $"plane {(edge.Value.PlaneA ? "A" : "B")} of block {edge.Value.Block} ({edge.Value.Col},{edge.Value.Row})";
            }

            _cellSpecialA.Checked = map.GetSpecialA(c.Block, c.Row, c.Col);
            _cellSpecialA.Text = $"on this map: {GameConstants.SpecialAMeaning[map.MapIndex & 15]}";
            _cellSpecialB.Checked = map.GetSpecialB(c.Block, c.Row, c.Col);
            _cellSpecialB.Text = $"on this map: {GameConstants.SpecialBMeaning(map.MapIndex)}";

            var lair = map.ComputeLairCells()[MapRecord.CellIndex(c.Block, c.Row, c.Col)];
            var seeds = Enumerable.Range(0, MapRecord.LairSeedsPerBlock)
                .Where(s => map.IsLairSeedActive(c.Block, s) && map.GetLairSeedColumn(c.Block, s) == c.Col && map.GetLairSeedRow(c.Block, s) == c.Row)
                .ToList();
            _cellLair.Text = (lair ? $"in a lair: entering starts a fight from block {c.Block}'s tables" : "not a lair cell")
                + (seeds.Count > 0 ? $" (seed {string.Join(",", seeds)})" : string.Empty);

            _cellEvents.Items.Clear();
            foreach (var entry in map.EventsAt(c.Block, c.Row, c.Col))
            {
                _cellEvents.Items.Add(new CellEventItem(entry.Index, $"#{entry.Index} {EventSchema.NameOf(entry.Opcode)}: {EventSchema.Describe(entry, Names)}" + (entry.Flag != 0 ? $" [flag {entry.Flag}]" : string.Empty)));
            }
        }
        finally
        {
            _updatingCell = false;
        }

        if (_onlyCellEvents.Checked)
        {
            RefreshEventGrid();
        }
    }

    private void OpenCellEvent()
    {
        if (_cellEvents.SelectedItem is CellEventItem item)
        {
            SelectEvent(item.Index);
        }
    }

    private void PlacePartyAtSelection()
    {
        if (_document?.Party == null || CurrentMap == null || _canvas.SelectedCell == null)
        {
            MessageBox.Show(this, "The party position exists only in NEWGAME.DBS and SAVEGAME.DBS.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var map = CurrentMap;
        var cell = _canvas.SelectedCell.Value;
        Apply(() => _document.Party.PlaceParty(map, cell, _document.Party.Facing));
    }

    private sealed class CellEventItem
    {
        public CellEventItem(int index, string text)
        {
            Index = index;
            Text = text;
        }

        public int Index { get; }

        public string Text { get; }

        public override string ToString() => Text;
    }

    // ================================================================== Block

    private Control BuildBlockTab()
    {
        var table = UiHelpers.FormTable(150);
        UiHelpers.AddRow(table, "Block", _blockCombo);
        UiHelpers.AddRow(table, "World origin", UiHelpers.Flow(UiHelpers.Label("col"), _originCol, UiHelpers.Label("row"), _originRow));
        UiHelpers.AddFullRow(table, _blockInfo);
        UiHelpers.AddFullRow(table, UiHelpers.Label("Random encounters", bold: true));
        UiHelpers.AddRow(table, "First table", UiHelpers.Flow(_firstTable, UiHelpers.Label("used with chance (%)"), _firstChance));
        UiHelpers.AddRow(table, "Second table", _secondTable);
        UiHelpers.AddFullRow(table, UiHelpers.Label("Lair seeds (col,row); (0,0) = no seed", bold: true));
        for (var s = 0; s < MapRecord.LairSeedsPerBlock; s++)
        {
            var seed = s;
            _seedCols[s] = UiHelpers.Numeric(0, 7, width: 50);
            _seedRows[s] = UiHelpers.Numeric(0, 7, width: 50);
            _seedCols[s].ValueChanged += (_, __) => EditBlock((map, b) => map.SetLairSeed(b, seed, (int)_seedCols[seed].Value, map.GetLairSeedRow(b, seed)));
            _seedRows[s].ValueChanged += (_, __) => EditBlock((map, b) => map.SetLairSeed(b, seed, map.GetLairSeedColumn(b, seed), (int)_seedRows[seed].Value));
            UiHelpers.AddRow(table, $"Seed {s}", UiHelpers.Flow(UiHelpers.Label("col"), _seedCols[s], UiHelpers.Label("row"), _seedRows[s]));
        }

        UiHelpers.AddFullRow(table, UiHelpers.Label("Block commands", bold: true));
        UiHelpers.AddFullRow(table, UiHelpers.Flow(
            UiHelpers.Button("Go to block", (_, __) => _canvas.SelectCell(new CellLocation(SelectedBlock, 0, 0))),
            UiHelpers.Button("Solid +row/+col border", (_, __) => EditBlock((map, b) => map.WallBlockBorder(b, 2), force: true)),
            UiHelpers.Button("Clear cells", (_, __) => EditBlock((map, b) => map.ClearBlockCells(b), force: true))));
        UiHelpers.AddFullRow(table, UiHelpers.Flow(
            UiHelpers.Button("Copy cells", (_, __) => CopyBlock()),
            UiHelpers.Button("Paste cells", (_, __) => PasteBlock()),
            UiHelpers.Button("Place next to...", (_, __) => PlaceBlockNextTo())));

        _blockCombo.SelectedIndexChanged += (_, __) => RefreshBlockPanel();
        _originCol.ValueChanged += (_, __) => EditBlock((map, b) => map.SetOriginColumn(b, (byte)_originCol.Value));
        _originRow.ValueChanged += (_, __) => EditBlock((map, b) => map.SetOriginRow(b, (byte)_originRow.Value));
        _firstTable.ValueChanged += (_, __) => EditBlock((map, b) => map.SetBlockFirstTable(b, (int)_firstTable.Value));
        _secondTable.ValueChanged += (_, __) => EditBlock((map, b) => map.SetBlockSecondTable(b, (int)_secondTable.Value));
        _firstChance.ValueChanged += (_, __) => EditBlock((map, b) => map.SetBlockFirstTableChance(b, (byte)_firstChance.Value));
        _blockCombo.SelectedIndex = 0;

        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        panel.Controls.Add(table);
        return panel;
    }

    private void EditBlock(Action<MapRecord, int> edit, bool force = false)
    {
        if ((_updatingBlock && !force) || CurrentMap == null)
        {
            return;
        }

        var map = CurrentMap;
        var block = SelectedBlock;
        Apply(() => edit(map, block));
    }

    private void PlaceBlockNextTo()
    {
        var map = CurrentMap;
        if (map == null)
        {
            return;
        }

        var other = AskNumber("Place block", $"Place block {SelectedBlock} to the +col side (right) of which block?", SelectedBlock == 0 ? 1 : 0, 0, 11);
        if (other == null || other.Value == SelectedBlock)
        {
            return;
        }

        var block = SelectedBlock;
        var col = map.GetOriginColumn(other.Value) + 8;
        if (col > 255)
        {
            MessageBox.Show(this, "There is no room to the right of that block.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Apply(() =>
        {
            map.SetOriginColumn(block, (byte)col);
            map.SetOriginRow(block, map.GetOriginRow(other.Value));
        });
    }

    private void RefreshBlockPanel()
    {
        _updatingBlock = true;
        try
        {
            var map = CurrentMap;
            var block = SelectedBlock;
            if (map == null)
            {
                _blockInfo.Text = "No file open.";
                return;
            }

            UiHelpers.SetValue(_originCol, map.GetOriginColumn(block));
            UiHelpers.SetValue(_originRow, map.GetOriginRow(block));
            UiHelpers.SetValue(_firstTable, map.GetBlockFirstTable(block));
            UiHelpers.SetValue(_secondTable, map.GetBlockSecondTable(block));
            UiHelpers.SetValue(_firstChance, map.GetBlockFirstTableChance(block));
            for (var s = 0; s < MapRecord.LairSeedsPerBlock; s++)
            {
                UiHelpers.SetValue(_seedCols[s], map.GetLairSeedColumn(block, s));
                UiHelpers.SetValue(_seedRows[s], map.GetLairSeedRow(block, s));
            }

            var first = map.GetFirstEventIndex(block);
            var overlaps = map.FindOverlappingBlocks().Where(o => o.First == block || o.Second == block).Select(o => o.First == block ? o.Second : o.First).ToList();
            _blockInfo.Text = (map.IsBlockLive(block) ? "Live block." : "Unused block (origin 0,0 and no content). Set an origin or draw in it to use it; show it with View > Unused Blocks.")
                + $" Covers world cols {map.GetOriginColumn(block)}-{map.GetOriginColumn(block) + 7}, rows {map.GetOriginRow(block)}-{map.GetOriginRow(block) + 7}."
                + $" First event entry: {(first == MapRecord.NoFirstEvent ? "none" : "#" + first)}."
                + (overlaps.Count > 0 ? $" WARNING: overlaps block(s) {string.Join(", ", overlaps)}." : string.Empty);
        }
        finally
        {
            _updatingBlock = false;
        }
    }

    // ================================================================== Encounters

    private Control BuildEncounterTab()
    {
        _encounterGrid.AllowUserToAddRows = false;
        _encounterGrid.AllowUserToDeleteRows = false;
        _encounterGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _encounterGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Table", HeaderText = "Table", ReadOnly = true, Width = 50 });
        _encounterGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Row", HeaderText = "Row", ReadOnly = true, Width = 40 });
        _encounterGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Tier0", HeaderText = "Tier 0 (74%)", Width = 80 });
        _encounterGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Tier1", HeaderText = "Tier 1 (18%)", Width = 80 });
        _encounterGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Tier2", HeaderText = "Tier 2 (8%)", Width = 80 });
        _encounterGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Names", HeaderText = "Monsters", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _encounterGrid.CellValueChanged += OnEncounterCellChanged;
        _encounterGrid.CellDoubleClick += OnEncounterCellDoubleClick;

        var note = new Label
        {
            Dock = DockStyle.Top,
            Height = 54,
            Text = "8 tables x 4 rows x 3 tiers of monster IDs (0-255). A group picks row = random(100) % 4 and a tier (74/18/8%). "
                + "Each block uses its first table with the Block tab's chance, otherwise its second. Double-click a monster cell to pick by name.",
            Padding = new Padding(4),
        };
        var panel = new Panel { Dock = DockStyle.Fill };
        panel.Controls.Add(_encounterGrid);
        panel.Controls.Add(note);
        return panel;
    }

    private void RefreshEncounterGrid()
    {
        _updatingEncounters = true;
        try
        {
            var map = CurrentMap;
            if (map == null)
            {
                _encounterGrid.Rows.Clear();
                return;
            }

            if (_encounterGrid.Rows.Count != MapRecord.EncounterTableCount * MapRecord.EncounterRows)
            {
                _encounterGrid.Rows.Clear();
                for (var i = 0; i < MapRecord.EncounterTableCount * MapRecord.EncounterRows; i++)
                {
                    _encounterGrid.Rows.Add();
                }
            }

            for (var table = 0; table < MapRecord.EncounterTableCount; table++)
            {
                var users = Enumerable.Range(0, MapRecord.BlockCount).Where(b => map.IsBlockLive(b) && (map.GetBlockFirstTable(b) == table || map.GetBlockSecondTable(b) == table)).ToList();
                for (var row = 0; row < MapRecord.EncounterRows; row++)
                {
                    var gridRow = _encounterGrid.Rows[(table * 4) + row];
                    gridRow.Cells[0].Value = row == 0 ? table.ToString(CultureInfo.InvariantCulture) : string.Empty;
                    gridRow.Cells[1].Value = row;
                    var names = new List<string>();
                    for (var tier = 0; tier < MapRecord.EncounterTiers; tier++)
                    {
                        var monster = map.GetEncounterMonster(table, row, tier);
                        gridRow.Cells[2 + tier].Value = monster;
                        var name = Names.Monster(monster);
                        names.Add(EventSchema.IsPlaceholder(monster, name) ? "#" + monster : name);
                    }

                    gridRow.Cells[5].Value = string.Join(" / ", names) + (row == 0 && users.Count > 0 ? $"   (blocks {string.Join(",", users)})" : string.Empty);
                    gridRow.DefaultCellStyle.BackColor = table % 2 == 0 ? Color.White : Color.FromArgb(242, 246, 252);
                }
            }
        }
        finally
        {
            _updatingEncounters = false;
        }
    }

    private void OnEncounterCellChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (_updatingEncounters || CurrentMap == null || e.RowIndex < 0 || e.ColumnIndex < 2 || e.ColumnIndex > 4)
        {
            return;
        }

        var map = CurrentMap;
        var cellValue = Convert.ToString(_encounterGrid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value, CultureInfo.InvariantCulture);
        if (!byte.TryParse(cellValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var monster))
        {
            BeginInvoke(new Action(RefreshEncounterGrid));
            return;
        }

        var table = e.RowIndex / 4;
        var row = e.RowIndex % 4;
        var tier = e.ColumnIndex - 2;
        if (map.GetEncounterMonster(table, row, tier) == monster)
        {
            return;
        }

        BeginInvoke(new Action(() => Apply(() => map.SetEncounterMonster(table, row, tier, monster))));
    }

    private void OnEncounterCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (CurrentMap == null || _gameText == null || !_gameText.HasScenario || e.RowIndex < 0 || e.ColumnIndex < 2 || e.ColumnIndex > 4)
        {
            return;
        }

        var map = CurrentMap;
        int table = e.RowIndex / 4, row = e.RowIndex % 4, tier = e.ColumnIndex - 2;
        var entries = Enumerable.Range(0, Math.Min(256, _gameText.RecordCount(GameText.MonsterType)))
            .Select(id => new KeyValuePair<int, string>(id, _gameText.Monster(id)));
        using (var dialog = new PickerDialog("Choose monster", entries, map.GetEncounterMonster(table, row, tier)))
        {
            if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedId != null)
            {
                var id = (byte)dialog.SelectedId.Value;
                Apply(() => map.SetEncounterMonster(table, row, tier, id));
            }
        }
    }

    // ================================================================== Events

    private Control BuildEventsTab()
    {
        _eventGrid.AllowUserToAddRows = false;
        _eventGrid.AllowUserToDeleteRows = false;
        _eventGrid.ReadOnly = true;
        _eventGrid.MultiSelect = false;
        _eventGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "#", Width = 72 });
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Blk", Width = 34 });
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Col", Width = 34 });
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Row", Width = 34 });
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Opcode", Width = 130 });
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Flag", Width = 40 });
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Description", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _eventGrid.SelectionChanged += (_, __) =>
        {
            if (!_updatingEvents && _eventGrid.CurrentRow?.Tag is int index)
            {
                ShowEvent(index, moveMap: false);
            }
        };
        _eventGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _eventGrid.Rows[e.RowIndex].Tag is int index)
            {
                ShowEvent(index, moveMap: true);
            }
        };
        _showEmptyEvents.CheckedChanged += (_, __) => RefreshEventGrid();
        _onlyCellEvents.CheckedChanged += (_, __) => RefreshEventGrid();

        var buttons = UiHelpers.Flow(
            UiHelpers.Button("New at cell", (_, __) =>
            {
                if (_canvas.SelectedCell != null)
                {
                    AddEventAt(_canvas.SelectedCell.Value);
                }
                else
                {
                    MessageBox.Show(this, "Select a cell on the map first.", Text);
                }
            }),
            UiHelpers.Button("Duplicate", (_, __) => DuplicateEvent()),
            UiHelpers.Button("Delete", (_, __) => DeleteEvent(_eventEditor.EventIndex)),
            UiHelpers.Button("Up", (_, __) => MoveEvent(-1)),
            UiHelpers.Button("Down", (_, __) => MoveEvent(1)),
            UiHelpers.Button("Show on map", (_, __) => ShowEvent(_eventEditor.EventIndex, moveMap: true)),
            _showEmptyEvents,
            _onlyCellEvents);
        buttons.Dock = DockStyle.Top;
        buttons.WrapContents = true;

        var top = new Panel { Dock = DockStyle.Fill };
        top.Controls.Add(_eventGrid);
        top.Controls.Add(buttons);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        split.Panel1.Controls.Add(top);
        split.Panel2.Controls.Add(_eventEditor);
        split.HandleCreated += (_, __) => split.SplitterDistance = Math.Max(120, split.Height * 2 / 5);

        _eventEditor.BeforeChange += (_, __) => PushUndo();
        _eventEditor.Changed += (_, __) => OnEventEdited();
        return split;
    }

    private void RefreshEventGrid()
    {
        _updatingEvents = true;
        try
        {
            _eventGrid.Rows.Clear();
            var map = CurrentMap;
            if (map == null)
            {
                return;
            }

            var cell = _canvas.SelectedCell;
            foreach (var entry in map.AllEvents())
            {
                if (entry.IsEmpty && !_showEmptyEvents.Checked)
                {
                    continue;
                }

                if (_onlyCellEvents.Checked && (cell == null || entry.IsEmpty || entry.Block != cell.Value.Block || entry.Row != cell.Value.Row || entry.Column != cell.Value.Col))
                {
                    continue;
                }

                var rowIndex = _eventGrid.Rows.Add(entry.Index, entry.Block, entry.Column, entry.Row, EventSchema.NameOf(entry.Opcode), entry.Flag, EventSchema.Describe(entry, Names));
                var row = _eventGrid.Rows[rowIndex];
                row.Tag = entry.Index;
                if (entry.IsEmpty)
                {
                    row.DefaultCellStyle.ForeColor = Color.Gray;
                }

                if (entry.Index == _eventEditor.EventIndex)
                {
                    row.Selected = true;
                    _eventGrid.CurrentCell = row.Cells[0];
                }
            }

            _eventGrid.Columns[0].HeaderText = $"# ({map.UsedEventCount}/{MapRecord.EventCount})";
            _eventEditor.SetEvent(map, _eventEditor.EventIndex);
        }
        finally
        {
            _updatingEvents = false;
        }
    }

    private void ShowEvent(int index, bool moveMap)
    {
        var map = CurrentMap;
        if (map == null || index < 0)
        {
            return;
        }

        _eventEditor.SetEvent(map, index);
        _canvas.HighlightedEvent = index;
        var entry = map.GetEvent(index);
        if (moveMap && !entry.IsEmpty && entry.Block < MapRecord.BlockCount && entry.Row < 8 && entry.Column < 8)
        {
            _canvas.SelectCell(new CellLocation(entry.Block, entry.Row, entry.Column));
        }

        _canvas.Invalidate();
    }

    private void SelectEvent(int index)
    {
        _tabs.SelectedIndex = 3;
        ShowEvent(index, moveMap: false);
        RefreshEventGrid();
    }

    /// <summary>After an edit in the event editor the table may need regrouping; keep the edited entry selected.</summary>
    private void OnEventEdited()
    {
        var map = CurrentMap;
        if (map == null)
        {
            return;
        }

        var index = _eventEditor.EventIndex;
        if (index >= 0 && !map.IsEventLayoutValid(out _))
        {
            var data = map.GetEvent(index).Read();
            if (data.Opcode == 0 || data.Block >= MapRecord.BlockCount)
            {
                map.NormalizeEvents();
                index = -1;
            }
            else
            {
                // The entry changed block: move it to the end of its new block's group.
                map.DeleteEvent(index);
                index = map.AddEvent(data);
            }

            _eventEditor.SetEvent(map, index);
        }

        _canvas.HighlightedEvent = index;
        AfterEdit();
    }

    private void AddEventAt(CellLocation cell)
    {
        var map = CurrentMap;
        if (map == null)
        {
            return;
        }

        var opcode = _newEventCombo.SelectedItem is OpcodeInfo info ? info.Opcode : (byte)0x10;
        var data = new EventData(0, 0, 0, opcode, (byte)cell.Col, (byte)cell.Row, (byte)cell.Block, 0, 0);
        PushUndo();
        var index = map.AddEvent(data);
        if (index < 0)
        {
            Undo();
            _redo.Clear();
            MessageBox.Show(this, $"The event table of map {map.MapIndex} is full ({MapRecord.EventCount} entries).", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        AfterEdit();
        SelectEvent(index);
    }

    private void DuplicateEvent()
    {
        var map = CurrentMap;
        var index = _eventEditor.EventIndex;
        if (map == null || index < 0 || map.GetEvent(index).IsEmpty)
        {
            return;
        }

        PushUndo();
        var newIndex = map.AddEvent(map.GetEvent(index).Read());
        if (newIndex < 0)
        {
            Undo();
            _redo.Clear();
            MessageBox.Show(this, "The event table is full.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        AfterEdit();
        SelectEvent(newIndex);
    }

    private void DeleteEvent(int index)
    {
        var map = CurrentMap;
        if (map == null || index < 0 || map.GetEvent(index).IsEmpty)
        {
            return;
        }

        Apply(() => map.DeleteEvent(index));
        _eventEditor.SetEvent(map, -1);
        _canvas.HighlightedEvent = -1;
        RefreshEventGrid();
    }

    private void MoveEvent(int delta)
    {
        var map = CurrentMap;
        var index = _eventEditor.EventIndex;
        if (map == null || index < 0)
        {
            return;
        }

        PushUndo();
        var newIndex = map.MoveEventWithinBlock(index, delta);
        if (newIndex == index)
        {
            _undo.Pop();
            _statusLabel.Text = "Entries can only move within their block's group (the game runs them in table order).";
            return;
        }

        _eventEditor.SetEvent(map, newIndex);
        AfterEdit();
    }

    // ================================================================== Header

    private Control BuildHeaderTab()
    {
        var table = UiHelpers.FormTable(150);
        UiHelpers.AddFullRow(table, _headerNote);
        UiHelpers.AddFullRow(table, UiHelpers.Label("Persistent event flags of the current map (80 bits)", bold: true));
        UiHelpers.AddFullRow(table, _mapFlags);
        UiHelpers.AddFullRow(table, UiHelpers.Label("Global flags (event opcode 0x18)", bold: true));
        UiHelpers.AddFullRow(table, _globalFlags);
        UiHelpers.AddFullRow(table, UiHelpers.Label("NPC state words", bold: true));
        UiHelpers.AddFullRow(table, _npcGrid);
        UiHelpers.AddFullRow(table, UiHelpers.Label("Paths and configuration", bold: true));
        UiHelpers.AddRow(table, "Install path (0x148)", _installPath);
        UiHelpers.AddRow(table, "Runtime path (0x184)", _runtimePath);
        UiHelpers.AddRow(table, "Start-up flag (0x170)", _startupFlag);
        UiHelpers.AddRow(table, "Start-up value (0x171)", _startupValue);
        var configFlow = UiHelpers.Flow();
        for (var i = 0; i < _configBytes.Length; i++)
        {
            var index = i;
            _configBytes[i] = UiHelpers.Numeric(0, 255, hex: true, width: 50);
            _configBytes[i].ValueChanged += (_, __) => EditHeader(h => h.SetConfigByte(index, (byte)_configBytes[index].Value));
            configFlow.Controls.Add(_configBytes[i]);
        }

        UiHelpers.AddRow(table, "Config bytes (0x198)", configFlow);

        for (var flag = 0; flag < GameHeader.MapFlagCount; flag++)
        {
            _mapFlags.Items.Add($"Flag {flag}");
        }

        for (var flag = 0; flag < GameHeader.GlobalFlagCount; flag++)
        {
            _globalFlags.Items.Add($"Global {flag}");
        }

        _mapFlags.ItemCheck += (_, e) =>
        {
            var map = _mapIndex;
            EditHeader(h => h.SetMapFlag(map, e.Index, e.NewValue == CheckState.Checked), deferred: true);
        };
        _globalFlags.ItemCheck += (_, e) => EditHeader(h => h.SetGlobalFlag(e.Index, e.NewValue == CheckState.Checked), deferred: true);

        _npcGrid.AllowUserToAddRows = false;
        _npcGrid.AllowUserToDeleteRows = false;
        _npcGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "NPC", ReadOnly = true, Width = 50 });
        _npcGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Name", ReadOnly = true, Width = 200 });
        _npcGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "State (0-65535)", Width = 120 });
        for (var npc = 0; npc < GameHeader.NpcStateCount; npc++)
        {
            _npcGrid.Rows.Add(npc, string.Empty, 0);
        }

        _npcGrid.CellValueChanged += (_, e) =>
        {
            if (_updatingHeader || e.RowIndex < 0 || e.ColumnIndex != 2)
            {
                return;
            }

            var text = Convert.ToString(_npcGrid.Rows[e.RowIndex].Cells[2].Value, CultureInfo.InvariantCulture);
            var npc = e.RowIndex;
            if (ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                EditHeader(h => h.SetNpcState(npc, value), deferred: true);
            }
            else
            {
                BeginInvoke(new Action(RefreshHeaderPanel));
            }
        };

        _installPath.Leave += (_, __) => EditHeader(h => h.InstallPath = Truncate(_installPath.Text, GameHeader.InstallPathSize - 1));
        _runtimePath.Leave += (_, __) => EditHeader(h => h.RuntimePath = Truncate(_runtimePath.Text, GameHeader.RuntimePathSize - 1));
        _startupFlag.ValueChanged += (_, __) => EditHeader(h => h.StartupFlag = (byte)_startupFlag.Value);
        _startupValue.ValueChanged += (_, __) => EditHeader(h => h.StartupValue = (ushort)_startupValue.Value);

        _headerContent = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        _headerContent.Controls.Add(table);
        return _headerContent;
    }

    private static string Truncate(string text, int length) => text.Length <= length ? text : text.Substring(0, length);

    private void EditHeader(Action<GameHeader> edit, bool deferred = false)
    {
        if (_updatingHeader || _document?.Header == null)
        {
            return;
        }

        var header = _document.Header;
        if (deferred)
        {
            // Item-check and cell-edit events fire mid-update; apply after the control settles.
            BeginInvoke(new Action(() => Apply(() => edit(header))));
        }
        else
        {
            Apply(() => edit(header));
        }
    }

    private void RefreshHeaderPanel()
    {
        _updatingHeader = true;
        try
        {
            var header = _document?.Header;
            if (_headerContent != null)
            {
                foreach (Control control in _headerContent.Controls[0].Controls)
                {
                    control.Enabled = header != null || control == _headerNote;
                }
            }

            if (header == null)
            {
                _headerNote.Text = _document == null ? "No file open." : "SCENARIO.DBS holds only the maps; flags and the header exist in NEWGAME.DBS and SAVEGAME.DBS.";
                return;
            }

            _headerNote.Text = $"Header of {_document!.Kind} file (raw copy of DS:0x33F8-0x3595). Map flags: an event whose flag is set is skipped; flag 0 is never set.";
            var map = CurrentMap!;
            var usage = new Dictionary<int, List<string>>();
            foreach (var entry in map.UsedEvents())
            {
                if (entry.Flag != 0)
                {
                    if (!usage.TryGetValue(entry.Flag, out var list))
                    {
                        usage[entry.Flag] = list = new List<string>();
                    }

                    list.Add($"#{entry.Index} {EventSchema.NameOf(entry.Opcode)}");
                }
            }

            for (var flag = 0; flag < GameHeader.MapFlagCount; flag++)
            {
                _mapFlags.Items[flag] = $"Map {_mapIndex} flag {flag}" + (usage.TryGetValue(flag, out var users) ? $" - run-once flag of {string.Join(", ", users)}" : string.Empty);
                _mapFlags.SetItemChecked(flag, header.GetMapFlag(_mapIndex, flag));
            }

            for (var flag = 0; flag < GameHeader.GlobalFlagCount; flag++)
            {
                _globalFlags.SetItemChecked(flag, header.GetGlobalFlag(flag));
            }

            for (var npc = 0; npc < GameHeader.NpcStateCount; npc++)
            {
                _npcGrid.Rows[npc].Cells[1].Value = Names.Npc(npc);
                _npcGrid.Rows[npc].Cells[2].Value = header.GetNpcState(npc);
            }

            _installPath.Text = header.InstallPath;
            _runtimePath.Text = header.RuntimePath;
            UiHelpers.SetValue(_startupFlag, header.StartupFlag);
            UiHelpers.SetValue(_startupValue, header.StartupValue);
            for (var i = 0; i < _configBytes.Length; i++)
            {
                UiHelpers.SetValue(_configBytes[i], header.GetConfigByte(i));
            }
        }
        finally
        {
            _updatingHeader = false;
        }
    }

    // ================================================================== Party

    private static readonly string[] PartyWordNames =
    {
        "Current map", "World column", "World row", "Local column", "Local row", "Block", "Facing (0-3)",
        "Previous map", "Prev. world column", "Prev. world row", "Prev. local column", "Prev. local row", "Prev. block", "Prev. facing",
    };

    private Control BuildPartyTab()
    {
        var table = UiHelpers.FormTable(160);
        UiHelpers.AddFullRow(table, _partyNote);
        UiHelpers.AddFullRow(table, UiHelpers.Button("Place party at selected cell", (_, __) => PlacePartyAtSelection()));
        for (var i = 0; i < _partyWords.Length; i++)
        {
            var word = i;
            _partyWords[i] = UiHelpers.Numeric(0, 0xFFFF);
            _partyWords[i].ValueChanged += (_, __) => EditParty(p => p.SetWord(word, (ushort)_partyWords[word].Value));
            UiHelpers.AddRow(table, $"w{i}: {PartyWordNames[i]}", _partyWords[i]);
        }

        foreach (var numeric in new[] { _clock, _lastRest, _awake })
        {
            numeric.Maximum = uint.MaxValue;
        }

        UiHelpers.AddRow(table, "w14-15: Game clock (turns)", _clock);
        UiHelpers.AddRow(table, "w16-17: Last rest clock", _lastRest);
        UiHelpers.AddRow(table, "w18-19: Awake time (turns)", _awake);
        _clock.ValueChanged += (_, __) => EditParty(p => p.GameClock = (uint)_clock.Value);
        _lastRest.ValueChanged += (_, __) => EditParty(p => p.LastRestClock = (uint)_lastRest.Value);
        _awake.ValueChanged += (_, __) => EditParty(p => p.AwakeTime = (uint)_awake.Value);

        UiHelpers.AddFullRow(table, UiHelpers.Label("w20-31: Party spell effects (duration, power)", bold: true));
        _effectsGrid.AllowUserToAddRows = false;
        _effectsGrid.AllowUserToDeleteRows = false;
        _effectsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Effect", ReadOnly = true, Width = 230 });
        _effectsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Duration", Width = 90 });
        _effectsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Power", Width = 90 });
        for (var slot = 0; slot < PartyState.EffectCount; slot++)
        {
            _effectsGrid.Rows.Add(PartyState.EffectNames[slot], 0, 0);
        }

        _effectsGrid.CellValueChanged += (_, e) =>
        {
            if (_updatingParty || e.RowIndex < 0 || e.ColumnIndex < 1)
            {
                return;
            }

            var slot = e.RowIndex;
            var column = e.ColumnIndex;
            var text = Convert.ToString(_effectsGrid.Rows[slot].Cells[column].Value, CultureInfo.InvariantCulture);
            if (ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                EditParty(p =>
                {
                    if (column == 1)
                    {
                        p.SetEffectDuration(slot, value);
                    }
                    else
                    {
                        p.SetEffectPower(slot, value);
                    }
                }, deferred: true);
            }
            else
            {
                BeginInvoke(new Action(RefreshPartyPanel));
            }
        };
        UiHelpers.AddFullRow(table, _effectsGrid);
        UiHelpers.AddRow(table, "w32: Party size", _partySize);

        _partyContent = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        _partyContent.Controls.Add(table);
        return _partyContent;
    }

    private void EditParty(Action<PartyState> edit, bool deferred = false)
    {
        if (_updatingParty || _document?.Party == null)
        {
            return;
        }

        var party = _document.Party;
        if (deferred)
        {
            BeginInvoke(new Action(() => Apply(() => edit(party))));
        }
        else
        {
            Apply(() => edit(party));
        }
    }

    private void RefreshPartyPanel()
    {
        _updatingParty = true;
        try
        {
            var party = _document?.Party;
            if (_partyContent != null)
            {
                foreach (Control control in _partyContent.Controls[0].Controls)
                {
                    control.Enabled = party != null || control == _partyNote;
                }
            }

            if (party == null)
            {
                _partyNote.Text = _document == null ? "No file open." : "SCENARIO.DBS has no party state.";
                return;
            }

            _partyNote.Text = "Party-state blob after the map records. NEWGAME start: map 0, world (127,117), local (7,1), block 0, facing 0. "
                + "World position must equal the block origin plus the local position; use the Party tool or the button to set them together.";
            for (var i = 0; i < _partyWords.Length; i++)
            {
                UiHelpers.SetValue(_partyWords[i], party.GetWord(i));
            }

            UiHelpers.SetValue(_clock, party.GameClock);
            UiHelpers.SetValue(_lastRest, party.LastRestClock);
            UiHelpers.SetValue(_awake, party.AwakeTime);
            for (var slot = 0; slot < PartyState.EffectCount; slot++)
            {
                _effectsGrid.Rows[slot].Cells[1].Value = party.GetEffectDuration(slot);
                _effectsGrid.Rows[slot].Cells[2].Value = party.GetEffectPower(slot);
            }

            _partySize.Text = $"{party.PartySize} (read-only: {_document!.TrailingCharacterRecords} character records follow the blob)";
        }
        finally
        {
            _updatingParty = false;
        }
    }
}
