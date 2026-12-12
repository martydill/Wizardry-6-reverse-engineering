using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace CharacterRosterEditor;

internal sealed class MainForm : Form
{
    private const string CharacterFileFilter = "Wizardry 6 character (*.w6char)|*.w6char|All files (*.*)|*.*";
    private static readonly int[] VisibleSkillIndices = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 11, 12, 13, 14, 15, 16, 22, 23, 24, 25, 26, 27, 28, 29 };

    private readonly BindingList<CharacterRecord> _records = new BindingList<CharacterRecord>();

    private readonly DataGridView _grid = new DataGridView();
    private readonly TabControl _editorTabs = new TabControl();
    private readonly Label _statusLabel = new Label();
    private readonly TextBox _nameTextBox = new TextBox();
    private readonly NumericUpDown _levelNumeric = new NumericUpDown();
    private readonly NumericUpDown _rankNumeric = new NumericUpDown();
    private readonly NumericUpDown _ageNumeric = new NumericUpDown();
    private readonly NumericUpDown _hpCurNumeric = new NumericUpDown();
    private readonly NumericUpDown _hpMaxNumeric = new NumericUpDown();
    private readonly NumericUpDown _staminaCurNumeric = new NumericUpDown();
    private readonly NumericUpDown _staminaMaxNumeric = new NumericUpDown();
    private readonly NumericUpDown _loadCurNumeric = new NumericUpDown();
    private readonly NumericUpDown _loadMaxNumeric = new NumericUpDown();
    private readonly NumericUpDown _inventoryPage1Numeric = new NumericUpDown();
    private readonly NumericUpDown _inventoryPage2Numeric = new NumericUpDown();
    private readonly ComboBox _raceCombo = new ComboBox();
    private readonly ComboBox _genderCombo = new ComboBox();
    private readonly ComboBox _classCombo = new ComboBox();
    private readonly TableLayoutPanel _statsPanel = new TableLayoutPanel();
    private readonly NumericUpDown[] _statEditors = new NumericUpDown[8];
    private readonly PictureBox _portraitPictureBox = new PictureBox();
    private readonly Button _portraitPrevButton = new Button();
    private readonly Button _portraitNextButton = new Button();
    private readonly DataGridView _spellPointsGrid = new DataGridView();
    private readonly DataGridView _skillsGrid = new DataGridView();
    private readonly DataGridView _inventoryGrid = new DataGridView();
    private readonly DataGridView _rawBytesGrid = new DataGridView();
    private readonly Label _scenarioStatusLabel = new Label();
    private readonly Button _pickItemButton = new Button();
    private readonly TextBox _knownSpellsHexTextBox = new TextBox();
    private readonly CheckedListBox _knownSpellsList = new CheckedListBox();

    private string? _currentPath;
    private PcfileDocument? _document;
    private ScenarioDatabase? _scenarioDatabase;
    private bool _isUpdatingUi;
    private bool _hasUnsavedChanges;
    private bool _slotMoveConfirmed;
    private readonly Dictionary<string, Bitmap[]> _portraitFramesByFile = new Dictionary<string, Bitmap[]>(StringComparer.OrdinalIgnoreCase);

    public MainForm()
    {
        Width = 1500;
        Height = 900;
        StartPosition = FormStartPosition.CenterScreen;

        BuildUi();
        ApplyStyle();
        UpdateTitle();
        UpdateSlotState(null);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!e.Cancel && !ConfirmCloseWithUnsavedChanges())
        {
            e.Cancel = true;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        SetPortraitImage(null);
        DisposePortraitFrames();
        base.OnFormClosed(e);
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(12),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 4, 0, 0),
        };

        buttonPanel.Controls.Add(CreateButton("Open PCFILE.DBS", (_, __) => OpenFile()));
        buttonPanel.Controls.Add(CreateButton("Save", (_, __) => SaveFile(false, true)));
        buttonPanel.Controls.Add(CreateButton("Save As", (_, __) => SaveFile(true, true)));
        buttonPanel.Controls.Add(CreateButton("Delete", (_, __) => DeleteSelectedCharacter()));
        buttonPanel.Controls.Add(CreateButton("Duplicate", (_, __) => DuplicateSelectedCharacter()));
        buttonPanel.Controls.Add(CreateButton("Move Up", (_, __) => MoveSelectedCharacter(-1)));
        buttonPanel.Controls.Add(CreateButton("Move Down", (_, __) => MoveSelectedCharacter(1)));
        buttonPanel.Controls.Add(CreateButton("Import...", (_, __) => ImportCharacter()));
        buttonPanel.Controls.Add(CreateButton("Export...", (_, __) => ExportCharacter()));

        _statusLabel.AutoSize = true;
        _statusLabel.Margin = new Padding(8, 8, 0, 0);
        buttonPanel.Controls.Add(_statusLabel);

        root.Controls.Add(buttonPanel, 0, 0);
        root.SetColumnSpan(buttonPanel, 2);

        BuildRosterGrid();
        root.Controls.Add(_grid, 0, 1);

        _editorTabs.Dock = DockStyle.Fill;
        _editorTabs.TabPages.Add(new TabPage("Core") { Controls = { BuildCoreEditorPanel() } });
        _editorTabs.TabPages.Add(new TabPage("Spell Points") { Controls = { BuildSpellPointsPanel() } });
        _editorTabs.TabPages.Add(new TabPage("Skills") { Controls = { BuildSkillsPanel() } });
        _editorTabs.TabPages.Add(new TabPage("Inventory") { Controls = { BuildInventoryPanel() } });
        _editorTabs.TabPages.Add(new TabPage("Known Spells") { Controls = { BuildKnownSpellsPanel() } });
        _editorTabs.TabPages.Add(new TabPage("Raw Bytes") { Controls = { BuildRawBytesPanel() } });

        root.Controls.Add(_editorTabs, 1, 1);
    }

    private void BuildRosterGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.AutoGenerateColumns = false;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.ReadOnly = true;
        _grid.DataSource = _records;
        _grid.RowHeadersVisible = false;
        _grid.SelectionChanged += (_, __) => LoadSelectionIntoEditor();

        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(CharacterRecord.SlotIndex), HeaderText = "Slot", Width = 50 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(CharacterRecord.Name), HeaderText = "Name", Width = 140 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(CharacterRecord.Level), HeaderText = "Level", Width = 60 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(CharacterRecord.Rank), HeaderText = "Rank", Width = 60 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Race", Width = 110, Name = "RaceDisplay" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Class", Width = 110, Name = "ClassDisplay" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(CharacterRecord.HitPointsCurrent), HeaderText = "HP", Width = 60 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(CharacterRecord.StaminaCurrent), HeaderText = "STM", Width = 60 });
        _grid.CellFormatting += GridOnCellFormatting;
    }

    private Control BuildCoreEditorPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        ConfigureNumeric(_ageNumeric, 0, uint.MaxValue / 365u);
        ConfigureNumeric(_levelNumeric, 0, ushort.MaxValue);
        ConfigureNumeric(_rankNumeric, 0, ushort.MaxValue);

        _nameTextBox.MaxLength = CharacterRecord.MaxNameLength;
        _nameTextBox.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !CharacterRecord.IsValidNameCharacter(e.KeyChar))
            {
                e.Handled = true;
            }
        };

        BuildStatsEditor();

        var identityAndStats = BuildIdentityAndStatsSection();
        layout.Controls.Add(identityAndStats, 0, 0);
        layout.SetColumnSpan(identityAndStats, 2);

        PopulateCombo(_raceCombo, LookupTables.Races);
        PopulateCombo(_genderCombo, LookupTables.Genders);
        PopulateCombo(_classCombo, LookupTables.Classes);

        WireEditorEvents();
        panel.Controls.Add(layout);
        return panel;
    }

    private Control BuildIdentityAndStatsSection()
    {
        var section = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 2,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
        };
        section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        section.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var identity = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Anchor = AnchorStyles.Top | AnchorStyles.Left };
        identity.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        identity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddEditorRow(identity, 0, "Name", _nameTextBox);
        AddEditorRow(identity, 1, "Age (Years)", _ageNumeric);
        AddEditorRow(identity, 2, "Level", _levelNumeric);
        AddEditorRow(identity, 3, "Rank", _rankNumeric);
        AddEditorRow(identity, 4, "HP Current", ConfigureNumeric(_hpCurNumeric, 0, ushort.MaxValue));
        AddEditorRow(identity, 5, "HP Max", ConfigureNumeric(_hpMaxNumeric, 0, ushort.MaxValue));
        AddEditorRow(identity, 6, "Stamina Cur", ConfigureNumeric(_staminaCurNumeric, 0, ushort.MaxValue));
        AddEditorRow(identity, 7, "Stamina Max", ConfigureNumeric(_staminaMaxNumeric, 0, ushort.MaxValue));
        AddEditorRow(identity, 8, "Load Cur (x10)", ConfigureNumeric(_loadCurNumeric, 0, ushort.MaxValue));
        AddEditorRow(identity, 9, "Load Max (x10)", ConfigureNumeric(_loadMaxNumeric, 0, ushort.MaxValue));
        AddEditorRow(identity, 10, "Race", _raceCombo);
        AddEditorRow(identity, 11, "Gender", _genderCombo);
        AddEditorRow(identity, 12, "Class", _classCombo);
        AddEditorRow(identity, 13, "Inv Page1 Cnt", ConfigureNumeric(_inventoryPage1Numeric, 0, 255));
        AddEditorRow(identity, 14, "Inv Page2 Cnt", ConfigureNumeric(_inventoryPage2Numeric, 0, 255));

        var rightColumn = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
        };
        rightColumn.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightColumn.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _statsPanel.Dock = DockStyle.Top;
        rightColumn.Controls.Add(_statsPanel, 0, 0);

        var portraitPanel = BuildPortraitPreviewPanel();
        portraitPanel.Dock = DockStyle.Top;
        rightColumn.Controls.Add(portraitPanel, 0, 1);

        section.Controls.Add(identity, 0, 0);
        section.Controls.Add(rightColumn, 1, 0);
        return section;
    }

    private void BuildStatsEditor()
    {
        _statsPanel.Controls.Clear();
        _statsPanel.Dock = DockStyle.Top;
        _statsPanel.AutoSize = true;
        _statsPanel.ColumnCount = 2;
        _statsPanel.RowCount = 8;
        _statsPanel.GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
        _statsPanel.AutoScroll = false;
        _statsPanel.ColumnStyles.Clear();
        _statsPanel.RowStyles.Clear();
        _statsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        _statsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));

        var statNames = new[] { "STR", "INT", "PIE", "VIT", "DEX", "SPD", "PER", "KAR" };
        for (var i = 0; i < statNames.Length; i++)
        {
            _statsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            var numeric = new NumericUpDown { Name = $"Stat{i}", Minimum = 0, Maximum = 255 };
            ConfigureNumeric(numeric, 0, 255);
            numeric.Anchor = AnchorStyles.Left;
            numeric.Margin = new Padding(0, 4, 0, 4);
            numeric.ValueChanged += (_, __) => ApplyEditorValues();
            _statEditors[i] = numeric;

            var label = new Label
            {
                Text = statNames[i],
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 8, 0),
            };

            _statsPanel.Controls.Add(label, 0, i);
            _statsPanel.Controls.Add(numeric, 1, i);
        }
    }

    private Control BuildSpellPointsPanel()
    {
        ConfigureTableGrid(_spellPointsGrid);
        _spellPointsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "School", ReadOnly = true, Width = 120 });
        _spellPointsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Current", Width = 90 });
        _spellPointsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Max", Width = 90 });
        AttachValidation(_spellPointsGrid, column => column == 1 || column == 2 ? NumberRule(ushort.MaxValue) : null);
        _spellPointsGrid.CellEndEdit += (_, __) => ApplySpellPointGrid();

        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        panel.Controls.Add(_spellPointsGrid);
        return panel;
    }

    private Control BuildSkillsPanel()
    {
        ConfigureTableGrid(_skillsGrid);
        _skillsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Index", ReadOnly = true, Width = 60 });
        _skillsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Label", ReadOnly = true, Width = 180 });
        _skillsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value", Width = 80 });
        AttachValidation(_skillsGrid, column => column == 2 ? NumberRule(byte.MaxValue) : null);
        _skillsGrid.CellEndEdit += (_, __) => ApplySkillsGrid();

        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        panel.Controls.Add(_skillsGrid);
        return panel;
    }

    private Control BuildInventoryPanel()
    {
        ConfigureTableGrid(_inventoryGrid);
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Slot", ReadOnly = true, Width = 50 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ItemId", Width = 80 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Name", ReadOnly = true, Width = 160 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Price", ReadOnly = true, Width = 80 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Damage", ReadOnly = true, Width = 80 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ToHit", ReadOnly = true, Width = 60 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "AC", ReadOnly = true, Width = 50 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Wt", ReadOnly = true, Width = 50 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Skill", ReadOnly = true, Width = 60 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Equip", ReadOnly = true, Width = 60 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Load(x10)", Width = 80 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "B4", Width = 60 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "B5", Width = 60 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "B6", Width = 60 });
        _inventoryGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "B7", Width = 60 });
        AttachValidation(_inventoryGrid, column => column switch
        {
            1 or 10 => NumberRule(ushort.MaxValue),
            >= 11 and <= 14 => NumberRule(byte.MaxValue),
            _ => null,
        });
        _inventoryGrid.CellEndEdit += (_, e) => ApplyInventoryGrid(e.RowIndex, e.ColumnIndex);

        _pickItemButton.Text = "Pick Item...";
        _pickItemButton.AutoSize = true;
        _pickItemButton.Enabled = false;
        _pickItemButton.Click += (_, __) => PickItemForCurrentInventoryRow();

        var recalcButton = new Button { Text = "Recalculate Load && Page Counts", AutoSize = true };
        recalcButton.Click += (_, __) => RecalculateInventoryTotals();

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        _scenarioStatusLabel.AutoSize = true;
        _scenarioStatusLabel.Margin = new Padding(8, 8, 0, 0);
        _scenarioStatusLabel.Text = "No scenario.dbs loaded.";
        toolbar.Controls.Add(_pickItemButton);
        toolbar.Controls.Add(recalcButton);
        toolbar.Controls.Add(_scenarioStatusLabel);

        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), RowCount = 2, ColumnCount = 1 };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.Controls.Add(toolbar, 0, 0);
        panel.Controls.Add(_inventoryGrid, 0, 1);
        return panel;
    }

    private Control BuildKnownSpellsPanel()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), RowCount = 3, ColumnCount = 1 };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var label = new Label
        {
            AutoSize = true,
            Text = "Known spells: tick spells below, or edit the raw 12-byte bitset (24 hex chars, spell id = bit index). "
                + $"Bits {SpellCatalog.SpellCount}..95 are not real spells and are only editable as hex.",
            MaximumSize = new Size(700, 0),
        };

        _knownSpellsHexTextBox.Dock = DockStyle.Fill;
        _knownSpellsHexTextBox.TextChanged += (_, __) => ApplyKnownSpellsHex();

        _knownSpellsList.Dock = DockStyle.Fill;
        _knownSpellsList.CheckOnClick = true;
        _knownSpellsList.MultiColumn = true;
        _knownSpellsList.ColumnWidth = 260;
        _knownSpellsList.IntegralHeight = false;
        foreach (var spell in SpellCatalog.Spells)
        {
            _knownSpellsList.Items.Add(spell);
        }

        _knownSpellsList.ItemCheck += KnownSpellsListOnItemCheck;

        panel.Controls.Add(label, 0, 0);
        panel.Controls.Add(_knownSpellsHexTextBox, 0, 1);
        panel.Controls.Add(_knownSpellsList, 0, 2);
        return panel;
    }

    private Control BuildRawBytesPanel()
    {
        ConfigureTableGrid(_rawBytesGrid);
        _rawBytesGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Offset", ReadOnly = true, Width = 70 });
        _rawBytesGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Len", ReadOnly = true, Width = 50 });
        _rawBytesGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Region", ReadOnly = true, Width = 260 });
        _rawBytesGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Bytes (hex)",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            DefaultCellStyle = { WrapMode = DataGridViewTriState.True, Font = new Font(FontFamily.GenericMonospace, 9F) },
        });
        _rawBytesGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        AttachValidation(_rawBytesGrid, column => column == 3 ? HexRule : null);
        _rawBytesGrid.CellEndEdit += (_, e) => ApplyRawBytesRow(e.RowIndex);

        var label = new Label
        {
            Dock = DockStyle.Top,
            Height = 40,
            Text = "Undecoded record regions. Edits are written back verbatim; change these only for reverse-engineering experiments.",
        };

        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        panel.Controls.Add(_rawBytesGrid);
        panel.Controls.Add(label);
        return panel;
    }

    private void WireEditorEvents()
    {
        _nameTextBox.TextChanged += (_, __) => ApplyEditorValues();
        _levelNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _rankNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _ageNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _hpCurNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _hpMaxNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _staminaCurNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _staminaMaxNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _loadCurNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _loadMaxNumeric.ValueChanged += (_, __) => ApplyEditorValues();
        _raceCombo.SelectedIndexChanged += (_, __) => ApplyEditorValues();
        _genderCombo.SelectedIndexChanged += (_, __) => ApplyEditorValues();
        _classCombo.SelectedIndexChanged += (_, __) => ApplyEditorValues();
        _inventoryPage1Numeric.ValueChanged += (_, __) => ApplyEditorValues();
        _inventoryPage2Numeric.ValueChanged += (_, __) => ApplyEditorValues();
    }

    private Control BuildPortraitPreviewPanel()
    {
        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Width = 220,
        };

        _portraitPictureBox.Width = 96;
        _portraitPictureBox.Height = 96;
        _portraitPictureBox.SizeMode = PictureBoxSizeMode.Zoom;
        _portraitPictureBox.BorderStyle = BorderStyle.FixedSingle;

        _portraitPrevButton.Text = "<";
        _portraitPrevButton.AutoSize = true;
        _portraitPrevButton.Click += (_, __) => CyclePortraitIndex(-1);

        _portraitNextButton.Text = ">";
        _portraitNextButton.AutoSize = true;
        _portraitNextButton.Click += (_, __) => CyclePortraitIndex(1);

        var navPanel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
        };
        navPanel.Controls.Add(_portraitPrevButton);
        navPanel.Controls.Add(_portraitNextButton);

        panel.Controls.Add(_portraitPictureBox);
        panel.Controls.Add(navPanel);
        return panel;
    }

    private void ApplyEditorValues()
    {
        if (_isUpdatingUi)
        {
            return;
        }

        var selected = GetSelectedRecord();
        if (selected == null)
        {
            return;
        }

        selected.Name = _nameTextBox.Text;
        selected.Level = (ushort)_levelNumeric.Value;
        selected.Rank = (ushort)_rankNumeric.Value;
        var targetAgeYears = (uint)_ageNumeric.Value;
        if ((selected.AgeDays / 365u) != targetAgeYears)
        {
            selected.AgeDays = targetAgeYears * 365u;
        }

        selected.HitPointsCurrent = (ushort)_hpCurNumeric.Value;
        selected.HitPointsMax = (ushort)_hpMaxNumeric.Value;
        selected.StaminaCurrent = (ushort)_staminaCurNumeric.Value;
        selected.StaminaMax = (ushort)_staminaMaxNumeric.Value;
        selected.LoadCurrentTenths = (ushort)_loadCurNumeric.Value;
        selected.LoadMaxTenths = (ushort)_loadMaxNumeric.Value;
        selected.InventoryPage1Count = (byte)_inventoryPage1Numeric.Value;
        selected.InventoryPage2Count = (byte)_inventoryPage2Numeric.Value;

        if (_raceCombo.SelectedItem is ComboItem raceItem)
        {
            selected.RaceId = raceItem.Key;
        }

        if (_genderCombo.SelectedItem is ComboItem genderItem)
        {
            selected.GenderId = genderItem.Key;
        }

        if (_classCombo.SelectedItem is ComboItem classItem)
        {
            selected.ClassId = classItem.Key;
        }

        for (var i = 0; i < 8; i++)
        {
            selected.Stats[i] = (byte)_statEditors[i].Value;
        }

        MarkDirty();
        _grid.Refresh();
    }

    private void LoadSelectionIntoEditor()
    {
        var selected = GetSelectedRecord();
        UpdateSlotState(selected);
        if (selected == null)
        {
            SetPortraitImage(null);
            return;
        }

        _isUpdatingUi = true;
        try
        {
            _nameTextBox.Text = selected.Name;
            SetNumericValue(_levelNumeric, selected.Level);
            SetNumericValue(_rankNumeric, selected.Rank);
            SetNumericValue(_ageNumeric, selected.AgeYears);
            SetNumericValue(_hpCurNumeric, selected.HitPointsCurrent);
            SetNumericValue(_hpMaxNumeric, selected.HitPointsMax);
            SetNumericValue(_staminaCurNumeric, selected.StaminaCurrent);
            SetNumericValue(_staminaMaxNumeric, selected.StaminaMax);
            SetNumericValue(_loadCurNumeric, selected.LoadCurrentTenths);
            SetNumericValue(_loadMaxNumeric, selected.LoadMaxTenths);
            SetNumericValue(_inventoryPage1Numeric, selected.InventoryPage1Count);
            SetNumericValue(_inventoryPage2Numeric, selected.InventoryPage2Count);

            SelectComboByKey(_raceCombo, selected.RaceId);
            SelectComboByKey(_genderCombo, selected.GenderId);
            SelectComboByKey(_classCombo, selected.ClassId);

            for (var i = 0; i < 8; i++)
            {
                _statEditors[i].Value = selected.Stats[i];
            }

            RefreshSpellPointsGrid(selected);
            RefreshSkillsGrid(selected);
            RefreshInventoryGrid(selected);
            RefreshKnownSpells(selected, updateHexText: true);
            RefreshRawBytesGrid(selected);
            RefreshPortraitPreview(selected);
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void UpdateSlotState(CharacterRecord? selected)
    {
        var active = selected?.IsActive == true;
        _editorTabs.Enabled = active;
        _portraitPrevButton.Enabled = active;
        _portraitNextButton.Enabled = active;

        if (_document == null)
        {
            _statusLabel.Text = "Open a PCFILE.DBS to begin.";
        }
        else if (selected == null)
        {
            _statusLabel.Text = string.Empty;
        }
        else if (!active)
        {
            _statusLabel.Text = $"Slot {selected.SlotIndex} is empty. Use Duplicate or Import to fill it.";
        }
        else
        {
            _statusLabel.Text = string.Empty;
        }
    }

    private void RefreshPortraitPreview(CharacterRecord selected)
    {
        var portrait = ResolvePortraitReference(selected.PortraitIndex, selected.PortraitFileSelector, selected.PortraitFrameSelector);
        if (portrait == null
            || !_portraitFramesByFile.TryGetValue(portrait.Value.FileName, out var frames)
            || portrait.Value.FrameIndex < 0
            || portrait.Value.FrameIndex >= frames.Length)
        {
            SetPortraitImage(null);
            return;
        }

        SetPortraitImage(ScaleNearest(frames[portrait.Value.FrameIndex], 4));
    }

    private void SetPortraitImage(Image? image)
    {
        var previous = _portraitPictureBox.Image;
        _portraitPictureBox.Image = image;
        previous?.Dispose();
    }

    private void CyclePortraitIndex(int delta)
    {
        var selected = GetSelectedRecord();
        if (selected == null || !selected.IsActive)
        {
            return;
        }

        const int portraitCount = CharacterRecord.PortraitCount;
        int nextIndex;
        if (selected.PortraitIndex >= portraitCount)
        {
            nextIndex = delta > 0 ? 0 : portraitCount - 1;
        }
        else
        {
            nextIndex = (selected.PortraitIndex + delta + portraitCount) % portraitCount;
        }

        selected.PortraitIndex = (byte)nextIndex;
        MarkDirty();
        RefreshPortraitPreview(selected);
        _grid.Refresh();
    }

    private void RefreshSpellPointsGrid(CharacterRecord selected)
    {
        _spellPointsGrid.Rows.Clear();
        for (var i = 0; i < 6; i++)
        {
            _spellPointsGrid.Rows.Add(SpellCatalog.SchoolNames[i], selected.SpellPointsCurrent[i], selected.SpellPointsMax[i]);
        }
    }

    private void RefreshSkillsGrid(CharacterRecord selected)
    {
        _skillsGrid.Rows.Clear();
        foreach (var skillIndex in VisibleSkillIndices)
        {
            _skillsGrid.Rows.Add(skillIndex, GetSkillLabel(skillIndex), selected.Skills[skillIndex]);
        }
    }

    private void RefreshInventoryGrid(CharacterRecord selected)
    {
        _inventoryGrid.Rows.Clear();
        for (var i = 0; i < selected.Inventory.Length; i++)
        {
            var entry = selected.Inventory[i];
            _inventoryGrid.Rows.Add(i, entry.ItemId, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, entry.LoadTenths, entry.Byte4, entry.Byte5, entry.Byte6, entry.Byte7);
            RefreshInventoryMetadataCells(_inventoryGrid.Rows[_inventoryGrid.Rows.Count - 1], entry.ItemId);
        }
    }

    private void RefreshInventoryMetadataCells(DataGridViewRow row, ushort itemId)
    {
        if (itemId == 0)
        {
            ClearInventoryMetadataCells(row);
            return;
        }

        if (_scenarioDatabase == null || !_scenarioDatabase.TryGetItem(itemId, out var item))
        {
            ClearInventoryMetadataCells(row);
            row.Cells[2].Value = _scenarioDatabase == null ? string.Empty : "(unknown)";
            return;
        }

        row.Cells[2].Value = item.Name;
        row.Cells[3].Value = item.Price;
        row.Cells[4].Value = item.DamageRange;
        row.Cells[5].Value = item.ToHitBonus;
        row.Cells[6].Value = item.AcBonus;
        row.Cells[7].Value = item.WeightTenths;
        row.Cells[8].Value = item.WeaponSkill;
        row.Cells[9].Value = item.EquipSlot;
    }

    private static void ClearInventoryMetadataCells(DataGridViewRow row)
    {
        for (var cellIndex = 2; cellIndex <= 9; cellIndex++)
        {
            row.Cells[cellIndex].Value = string.Empty;
        }
    }

    private void RefreshKnownSpells(CharacterRecord selected, bool updateHexText)
    {
        var previous = _isUpdatingUi;
        _isUpdatingUi = true;
        try
        {
            for (var i = 0; i < _knownSpellsList.Items.Count; i++)
            {
                _knownSpellsList.SetItemChecked(i, selected.IsSpellKnown(i));
            }

            if (updateHexText)
            {
                _knownSpellsHexTextBox.Text = EditorParsing.ToHex(selected.KnownSpellsBitset);
                _knownSpellsHexTextBox.BackColor = Color.White;
            }
        }
        finally
        {
            _isUpdatingUi = previous;
        }
    }

    private void RefreshRawBytesGrid(CharacterRecord selected)
    {
        _rawBytesGrid.Rows.Clear();
        foreach (var region in CharacterRecord.UnknownRegions)
        {
            var index = _rawBytesGrid.Rows.Add($"0x{region.Offset:X3}", region.Length, region.Label, EditorParsing.ToHex(selected.ReadBytes(region.Offset, region.Length), spaced: true));
            _rawBytesGrid.Rows[index].Tag = region;
        }
    }

    // ---- Grid validation -------------------------------------------------------------------

    private static Func<object?, string?> NumberRule(uint max)
    {
        return value => EditorParsing.TryParseUnsigned(value, max, out _) ? null : $"Enter a whole number from 0 to {max}.";
    }

    private string? HexRule(object? value)
    {
        var row = _rawBytesGrid.CurrentRow;
        if (row?.Tag is not RecordRegion region)
        {
            return null;
        }

        return EditorParsing.TryParseHexBytes(value?.ToString(), region.Length, out _)
            ? null
            : $"Enter exactly {region.Length} bytes as hex ({region.Length * 2} hex digits).";
    }

    private static void AttachValidation(DataGridView grid, Func<int, Func<object?, string?>?> ruleForColumn)
    {
        grid.CellValidating += (_, e) =>
        {
            if (!grid.IsCurrentCellInEditMode)
            {
                return;
            }

            var rule = ruleForColumn(e.ColumnIndex);
            var error = rule?.Invoke(e.FormattedValue);
            grid.Rows[e.RowIndex].ErrorText = error ?? string.Empty;
            if (error != null)
            {
                e.Cancel = true;
            }
        };
        grid.CellEndEdit += (_, e) => grid.Rows[e.RowIndex].ErrorText = string.Empty;
    }

    // ---- Applying grid edits ---------------------------------------------------------------

    private void ApplySpellPointGrid()
    {
        if (_isUpdatingUi)
        {
            return;
        }

        var selected = GetSelectedRecord();
        if (selected == null)
        {
            return;
        }

        for (var i = 0; i < 6 && i < _spellPointsGrid.Rows.Count; i++)
        {
            var row = _spellPointsGrid.Rows[i];
            if (EditorParsing.TryParseUnsigned(row.Cells[1].Value, ushort.MaxValue, out var current))
            {
                selected.SpellPointsCurrent[i] = (ushort)current;
            }

            if (EditorParsing.TryParseUnsigned(row.Cells[2].Value, ushort.MaxValue, out var max))
            {
                selected.SpellPointsMax[i] = (ushort)max;
            }
        }

        MarkDirty();
    }

    private void ApplySkillsGrid()
    {
        if (_isUpdatingUi)
        {
            return;
        }

        var selected = GetSelectedRecord();
        if (selected == null)
        {
            return;
        }

        foreach (DataGridViewRow row in _skillsGrid.Rows)
        {
            if (!EditorParsing.TryParseUnsigned(row.Cells[0].Value, (uint)selected.Skills.Length - 1, out var skillIndex))
            {
                continue;
            }

            if (EditorParsing.TryParseUnsigned(row.Cells[2].Value, byte.MaxValue, out var value))
            {
                selected.Skills[skillIndex] = (byte)value;
            }
        }

        MarkDirty();
    }

    private void ApplyInventoryGrid(int rowIndex, int columnIndex)
    {
        if (_isUpdatingUi || rowIndex < 0)
        {
            return;
        }

        var selected = GetSelectedRecord();
        if (selected == null || rowIndex >= selected.Inventory.Length)
        {
            return;
        }

        var row = _inventoryGrid.Rows[rowIndex];
        var entry = selected.Inventory[rowIndex];

        if (columnIndex == 1)
        {
            if (EditorParsing.TryParseUnsigned(row.Cells[1].Value, ushort.MaxValue, out var itemId) && itemId != entry.ItemId)
            {
                SetInventoryItem(selected, rowIndex, (ushort)itemId);
            }

            return;
        }

        if (EditorParsing.TryParseUnsigned(row.Cells[10].Value, ushort.MaxValue, out var load))
        {
            entry.LoadTenths = (ushort)load;
        }

        if (columnIndex == 10)
        {
            SetLoadCellNeedsReview(row, false);
        }

        if (EditorParsing.TryParseUnsigned(row.Cells[11].Value, byte.MaxValue, out var b4))
        {
            entry.Byte4 = (byte)b4;
        }

        if (EditorParsing.TryParseUnsigned(row.Cells[12].Value, byte.MaxValue, out var b5))
        {
            entry.Byte5 = (byte)b5;
        }

        if (EditorParsing.TryParseUnsigned(row.Cells[13].Value, byte.MaxValue, out var b6))
        {
            entry.Byte6 = (byte)b6;
        }

        if (EditorParsing.TryParseUnsigned(row.Cells[14].Value, byte.MaxValue, out var b7))
        {
            entry.Byte7 = (byte)b7;
        }

        MarkDirty();
    }

    /// <summary>Sets an inventory entry's item and fills in its load from SCENARIO.DBS when known.</summary>
    private void SetInventoryItem(CharacterRecord selected, int slot, ushort itemId)
    {
        var entry = selected.Inventory[slot];
        entry.ItemId = itemId;
        var weightKnown = true;
        if (itemId == 0)
        {
            entry.LoadTenths = 0;
        }
        else if (_scenarioDatabase != null && _scenarioDatabase.TryGetItem(itemId, out var item))
        {
            entry.LoadTenths = item.WeightTenths;
        }
        else
        {
            weightKnown = false;
        }

        var row = _inventoryGrid.Rows[slot];
        SetLoadCellNeedsReview(row, !weightKnown);
        if (!weightKnown)
        {
            _statusLabel.Text = _scenarioDatabase == null
                ? $"No SCENARIO.DBS loaded, so slot {slot}'s load was left at {entry.LoadTenths}. Check it."
                : $"Item {itemId} is not in SCENARIO.DBS, so slot {slot}'s load was left at {entry.LoadTenths}. Check it.";
        }

        var previous = _isUpdatingUi;
        _isUpdatingUi = true;
        try
        {
            row.Cells[1].Value = entry.ItemId;
            row.Cells[10].Value = entry.LoadTenths;
            RefreshInventoryMetadataCells(row, entry.ItemId);
        }
        finally
        {
            _isUpdatingUi = previous;
        }

        MarkDirty();
    }

    private static void SetLoadCellNeedsReview(DataGridViewRow row, bool needsReview)
    {
        var cell = row.Cells[10];
        cell.Style.BackColor = needsReview ? Color.FromArgb(255, 243, 205) : Color.Empty;
        cell.ToolTipText = needsReview ? "Weight unknown for this item id: check the load value." : string.Empty;
    }

    private void PickItemForCurrentInventoryRow()
    {
        var selected = GetSelectedRecord();
        var rowIndex = _inventoryGrid.CurrentRow?.Index ?? -1;
        if (selected == null || _scenarioDatabase == null || rowIndex < 0 || rowIndex >= selected.Inventory.Length)
        {
            MessageBox.Show(this, "Select an inventory row first.", "No row selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var itemId = ItemPickerDialog.Show(this, _scenarioDatabase, selected.Inventory[rowIndex].ItemId);
        if (itemId.HasValue)
        {
            SetInventoryItem(selected, rowIndex, itemId.Value);
        }
    }

    private void RecalculateInventoryTotals()
    {
        var selected = GetSelectedRecord();
        if (selected == null)
        {
            return;
        }

        selected.RecalculateInventoryPageCounts();
        selected.LoadCurrentTenths = (ushort)Math.Min(ushort.MaxValue, selected.ComputeInventoryLoadTenths());
        MarkDirty();
        LoadSelectionIntoEditor();
        _statusLabel.Text = "Load and page counts recalculated (stack quantities are not applied).";
    }

    private void KnownSpellsListOnItemCheck(object? sender, ItemCheckEventArgs e)
    {
        if (_isUpdatingUi)
        {
            return;
        }

        var selected = GetSelectedRecord();
        if (selected == null)
        {
            return;
        }

        selected.SetSpellKnown(e.Index, e.NewValue == CheckState.Checked);
        var previous = _isUpdatingUi;
        _isUpdatingUi = true;
        try
        {
            _knownSpellsHexTextBox.Text = EditorParsing.ToHex(selected.KnownSpellsBitset);
            _knownSpellsHexTextBox.BackColor = Color.White;
        }
        finally
        {
            _isUpdatingUi = previous;
        }

        MarkDirty();
    }

    private void ApplyKnownSpellsHex()
    {
        if (_isUpdatingUi)
        {
            return;
        }

        var selected = GetSelectedRecord();
        if (selected == null)
        {
            return;
        }

        // Parse into a separate buffer first so a typo never half-applies.
        if (!EditorParsing.TryParseHexBytes(_knownSpellsHexTextBox.Text, selected.KnownSpellsBitset.Length, out var parsed))
        {
            _knownSpellsHexTextBox.BackColor = Color.FromArgb(255, 228, 228);
            return;
        }

        _knownSpellsHexTextBox.BackColor = Color.White;
        if (parsed.SequenceEqual(selected.KnownSpellsBitset))
        {
            return;
        }

        Buffer.BlockCopy(parsed, 0, selected.KnownSpellsBitset, 0, parsed.Length);
        RefreshKnownSpells(selected, updateHexText: false);
        MarkDirty();
    }

    private void ApplyRawBytesRow(int rowIndex)
    {
        if (_isUpdatingUi || rowIndex < 0)
        {
            return;
        }

        var selected = GetSelectedRecord();
        var row = _rawBytesGrid.Rows[rowIndex];
        if (selected == null || row.Tag is not RecordRegion region)
        {
            return;
        }

        if (!EditorParsing.TryParseHexBytes(row.Cells[3].Value?.ToString(), region.Length, out var bytes))
        {
            return;
        }

        if (!bytes.SequenceEqual(selected.ReadBytes(region.Offset, region.Length)))
        {
            selected.WriteUnknownBytes(region.Offset, bytes);
            MarkDirty();
        }

        row.Cells[3].Value = EditorParsing.ToHex(bytes, spaced: true);
    }

    private CharacterRecord? GetSelectedRecord()
    {
        if (_grid.CurrentRow?.DataBoundItem is CharacterRecord record)
        {
            return record;
        }

        return null;
    }

    // ---- File handling ---------------------------------------------------------------------

    private void OpenFile()
    {
        if (!ConfirmCloseWithUnsavedChanges())
        {
            return;
        }

        using (var dialog = new OpenFileDialog())
        {
            dialog.Filter = "Wizardry PCFILE (*.dbs)|*.dbs|All files (*.*)|*.*";
            dialog.Title = "Open PCFILE.DBS";

            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            PcfileDocument document;
            try
            {
                document = PcfileDocument.Load(dialog.FileName);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                MessageBox.Show(this, $"Could not open {Path.GetFileName(dialog.FileName)}:\n\n{ex.Message}", "Open failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _document = document;
            _currentPath = dialog.FileName;
            var directory = Path.GetDirectoryName(dialog.FileName);
            LoadPortraitFiles(directory);

            _scenarioDatabase = null;
            _scenarioStatusLabel.Text = "No scenario.dbs found next to this roster.";
            _pickItemButton.Enabled = false;
            TryLoadScenarioFromRosterDirectory(directory);

            _records.Clear();
            foreach (var record in _document.Records)
            {
                _records.Add(record);
            }

            _hasUnsavedChanges = false;
            UpdateTitle();
            if (_records.Count > 0)
            {
                _grid.CurrentCell = _grid.Rows[0].Cells[0];
            }

            LoadSelectionIntoEditor();

            if (_document.IsTruncated)
            {
                MessageBox.Show(
                    this,
                    $"The header declares {_document.SlotCount} slots but the file only holds {_document.Records.Count} complete records. "
                    + "The incomplete data will be written back unchanged.",
                    "Truncated roster",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
    }

    private void TryLoadScenarioFromRosterDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        foreach (var candidateDir in CandidateDataDirectories(directory!))
        {
            var path = FindFileCaseInsensitive(candidateDir, "SCENARIO.DBS");
            if (path == null)
            {
                continue;
            }

            try
            {
                _scenarioDatabase = ScenarioDatabase.Load(path);
                _scenarioStatusLabel.Text = $"Loaded {Path.GetFileName(path)} ({_scenarioDatabase.ItemsById.Count} items).";
                _pickItemButton.Enabled = true;
                return;
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                _scenarioStatusLabel.Text = $"Could not read {Path.GetFileName(path)}: {ex.Message}";
            }
        }
    }

    private static IEnumerable<string> CandidateDataDirectories(string baseDirectory)
    {
        yield return baseDirectory;
        yield return Path.Combine(baseDirectory, "gamedata");

        if (Directory.GetParent(baseDirectory)?.FullName is string parent && !string.IsNullOrWhiteSpace(parent))
        {
            yield return parent;
            yield return Path.Combine(parent, "gamedata");
        }
    }

    private static string? FindFileCaseInsensitive(string directory, string fileName)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return null;
            }

            var exactPath = Path.Combine(directory, fileName);
            if (File.Exists(exactPath))
            {
                return exactPath;
            }

            return Directory
                .EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(path => string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return null;
        }
    }

    private void LoadPortraitFiles(string? directory)
    {
        SetPortraitImage(null);
        DisposePortraitFrames();
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        foreach (var fileName in new[] { "WPORT1.EGA", "WPORT2.EGA", "WPORT3.EGA" })
        {
            LoadPortraitFile(directory!, fileName);
        }
    }

    private void DisposePortraitFrames()
    {
        foreach (var frames in _portraitFramesByFile.Values)
        {
            foreach (var frame in frames)
            {
                frame.Dispose();
            }
        }

        _portraitFramesByFile.Clear();
    }

    private void LoadPortraitFile(string directory, string fileName)
    {
        var path = CandidateDataDirectories(directory)
            .Select(candidate => FindFileCaseInsensitive(candidate, fileName))
            .FirstOrDefault(found => found != null);
        if (path == null)
        {
            return;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            return;
        }

        if (bytes.Length < 14 * 288)
        {
            return;
        }

        var frames = new Bitmap[14];
        for (var i = 0; i < 14; i++)
        {
            frames[i] = DecodePortraitFrame(bytes, i * 288);
        }

        _portraitFramesByFile[fileName] = frames;
    }

    private static bool IsFileError(Exception ex)
    {
        return ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException
            || ex is NotSupportedException || ex is ArgumentException || ex is System.Security.SecurityException;
    }

    private bool SaveFile(bool forceChoosePath, bool showSuccessMessage)
    {
        if (_document == null)
        {
            MessageBox.Show(this, "Load a file first.", "No document", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        if (!CommitPendingEdits())
        {
            MessageBox.Show(this, "Fix the highlighted cell before saving.", "Invalid value", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        if (!ConfirmValidationWarnings())
        {
            return false;
        }

        var outputPath = _currentPath;
        if (forceChoosePath || string.IsNullOrWhiteSpace(outputPath))
        {
            using (var dialog = new SaveFileDialog())
            {
                dialog.Filter = "Wizardry PCFILE (*.dbs)|*.dbs|All files (*.*)|*.*";
                dialog.Title = "Save PCFILE.DBS";
                dialog.FileName = Path.GetFileName(outputPath) ?? "PCFILE.DBS";

                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return false;
                }

                outputPath = dialog.FileName;
            }
        }

        _document.Records.Clear();
        _document.Records.AddRange(_records);

        var backupPath = outputPath + ".bak";
        var replacedExistingFile = File.Exists(outputPath);
        try
        {
            _document.Save(outputPath!, backupPath);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            MessageBox.Show(
                this,
                $"Could not save {Path.GetFileName(outputPath)}:\n\n{ex.Message}\n\nThe original file was not changed.",
                "Save failed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return false;
        }

        _currentPath = outputPath;
        _hasUnsavedChanges = false;
        UpdateTitle();

        if (showSuccessMessage)
        {
            _statusLabel.Text = replacedExistingFile
                ? $"Saved. Previous version kept as {Path.GetFileName(backupPath)}."
                : "Saved.";
        }

        return true;
    }

    private bool CommitPendingEdits()
    {
        foreach (var grid in new[] { _spellPointsGrid, _skillsGrid, _inventoryGrid, _rawBytesGrid })
        {
            if (grid.IsCurrentCellInEditMode && !grid.EndEdit())
            {
                return false;
            }
        }

        return true;
    }

    private bool ConfirmValidationWarnings()
    {
        var warnings = _records
            .Where(record => record.IsActive)
            .SelectMany(record => record.GetNewValidationWarnings().Select(warning => $"Slot {record.SlotIndex} ({record.Name}): {warning}"))
            .ToList();
        if (warnings.Count == 0)
        {
            return true;
        }

        var text = new StringBuilder("These values look unusual for the game:\n\n");
        foreach (var warning in warnings.Take(20))
        {
            text.AppendLine("- " + warning);
        }

        if (warnings.Count > 20)
        {
            text.AppendLine($"... and {warnings.Count - 20} more.");
        }

        text.AppendLine();
        text.Append("Save anyway?");
        return MessageBox.Show(this, text.ToString(), "Check values", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    // ---- Slot operations -------------------------------------------------------------------

    private void DeleteSelectedCharacter()
    {
        var selected = GetSelectedRecord();
        if (selected == null)
        {
            MessageBox.Show(this, "Select a character slot first.", "No selection", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!selected.IsActive)
        {
            MessageBox.Show(this, "This slot is already empty.", "Nothing to delete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var confirmation = MessageBox.Show(
            this,
            $"Delete character in slot {selected.SlotIndex} ({selected.Name})?",
            "Confirm deletion",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirmation != DialogResult.Yes)
        {
            return;
        }

        selected.Clear();
        MarkDirty();
        LoadSelectionIntoEditor();
        _grid.Refresh();
    }

    private void DuplicateSelectedCharacter()
    {
        var selected = GetSelectedRecord();
        if (selected == null || !selected.IsActive)
        {
            MessageBox.Show(this, "Select a character to duplicate.", "No character selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var targetIndex = -1;
        for (var i = 0; i < _records.Count; i++)
        {
            if (!_records[i].IsActive)
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex < 0)
        {
            MessageBox.Show(this, "There is no empty slot. Delete a character first.", "Roster full", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _records[targetIndex] = selected.CloneToSlot(targetIndex);
        MarkDirty();
        SelectSlot(targetIndex);
        _statusLabel.Text = $"Copied {selected.Name} to slot {targetIndex}. Rename the copy before using it in the game.";
    }

    private void MoveSelectedCharacter(int delta)
    {
        var selected = GetSelectedRecord();
        if (selected == null)
        {
            return;
        }

        var index = _records.IndexOf(selected);
        var targetIndex = index + delta;
        if (index < 0 || targetIndex < 0 || targetIndex >= _records.Count)
        {
            return;
        }

        if (!_slotMoveConfirmed)
        {
            var answer = MessageBox.Show(
                this,
                "Moving characters changes their slot numbers. Saved games may refer to party members by slot, "
                + "so only reorder a roster that is not part of an active party.\n\nContinue?",
                "Reorder slots",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                return;
            }

            _slotMoveConfirmed = true;
        }

        var other = _records[targetIndex];
        other.SlotIndex = index;
        selected.SlotIndex = targetIndex;
        _records[index] = other;
        _records[targetIndex] = selected;
        MarkDirty();
        SelectSlot(targetIndex);
    }

    private void ImportCharacter()
    {
        var selected = GetSelectedRecord();
        if (selected == null || _document == null)
        {
            MessageBox.Show(this, "Open a roster and select the slot to import into.", "No slot selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (selected.IsActive
            && MessageBox.Show(this, $"Replace {selected.Name} in slot {selected.SlotIndex}?", "Replace character", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        using (var dialog = new OpenFileDialog { Filter = CharacterFileFilter, Title = "Import character" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            CharacterRecord imported;
            try
            {
                var bytes = File.ReadAllBytes(dialog.FileName);
                if (bytes.Length != CharacterRecord.RecordSize && bytes.Length != _document.RecordSize)
                {
                    throw new InvalidDataException($"A character file must be exactly {CharacterRecord.RecordSize} bytes (this one is {bytes.Length}).");
                }

                if (bytes.Length < _document.RecordSize)
                {
                    Array.Resize(ref bytes, _document.RecordSize);
                }

                imported = CharacterRecord.FromBytes(selected.SlotIndex, bytes);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                MessageBox.Show(this, $"Could not import character:\n\n{ex.Message}", "Import failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var index = _records.IndexOf(selected);
            _records[index] = imported;
            MarkDirty();
            SelectSlot(index);
        }
    }

    private void ExportCharacter()
    {
        var selected = GetSelectedRecord();
        if (selected == null || !selected.IsActive || _document == null)
        {
            MessageBox.Show(this, "Select a character to export.", "No character selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using (var dialog = new SaveFileDialog { Filter = CharacterFileFilter, Title = "Export character", FileName = ToSafeFileName(selected.Name) + ".w6char" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            try
            {
                File.WriteAllBytes(dialog.FileName, selected.ToBytes(_document.RecordSize));
                _statusLabel.Text = $"Exported {selected.Name} to {Path.GetFileName(dialog.FileName)}.";
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                MessageBox.Show(this, $"Could not export character:\n\n{ex.Message}", "Export failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private static string ToSafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return safe.Length == 0 ? "character" : safe;
    }

    private void SelectSlot(int index)
    {
        _grid.Refresh();
        if (index >= 0 && index < _grid.Rows.Count)
        {
            _grid.CurrentCell = _grid.Rows[index].Cells[0];
        }

        LoadSelectionIntoEditor();
    }

    // ---- Dirty state -----------------------------------------------------------------------

    private void MarkDirty()
    {
        if (!_hasUnsavedChanges)
        {
            _hasUnsavedChanges = true;
            UpdateTitle();
        }
    }

    private void UpdateTitle()
    {
        const string appName = "Wizardry 6 Character Roster Editor";
        Text = _currentPath == null
            ? appName
            : $"{appName} - {Path.GetFileName(_currentPath)}{(_hasUnsavedChanges ? " *" : string.Empty)}";
    }

    private bool ConfirmCloseWithUnsavedChanges()
    {
        if (!_hasUnsavedChanges)
        {
            return true;
        }

        var result = MessageBox.Show(
            this,
            "You have unsaved changes. Save before closing?",
            "Unsaved changes",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Warning);

        if (result == DialogResult.Cancel)
        {
            return false;
        }

        if (result == DialogResult.Yes)
        {
            return SaveFile(false, false);
        }

        return true;
    }

    // ---- UI helpers ------------------------------------------------------------------------

    private Button CreateButton(string text, EventHandler onClick)
    {
        var button = new Button
        {
            Text = text,
            Height = 34,
            AutoSize = true,
            MinimumSize = new Size(90, 34),
            Padding = new Padding(6, 0, 6, 0),
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 8, 0),
        };
        button.FlatAppearance.BorderSize = 1;
        button.Click += onClick;
        return button;
    }

    private NumericUpDown ConfigureNumeric(NumericUpDown control, decimal min, decimal max)
    {
        control.Minimum = min;
        control.Maximum = max;
        control.Width = 180;
        return control;
    }

    private void AddEditorRow(TableLayoutPanel layout, int row, string labelText, Control control)
    {
        if (layout.RowStyles.Count <= row)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var label = new Label { Text = labelText, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 6, 8, 6) };

        control.Dock = DockStyle.Left;
        control.Margin = new Padding(0, 4, 0, 4);

        layout.Controls.Add(label, 0, row);
        layout.Controls.Add(control, 1, row);
    }

    private void PopulateCombo(ComboBox combo, IReadOnlyDictionary<byte, string> values)
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.Width = 180;
        combo.Items.Clear();

        foreach (var kvp in values.OrderBy(k => k.Key))
        {
            combo.Items.Add(new ComboItem(kvp.Key, kvp.Value, isUnknown: false));
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private static void SelectComboByKey(ComboBox combo, byte key)
    {
        // Drop "Unknown (n)" placeholders left over from other characters so they cannot be picked for this one.
        for (var i = combo.Items.Count - 1; i >= 0; i--)
        {
            if (combo.Items[i] is ComboItem stale && stale.IsUnknown && stale.Key != key)
            {
                combo.Items.RemoveAt(i);
            }
        }

        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboItem item && item.Key == key)
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.Items.Add(new ComboItem(key, $"Unknown ({key})", isUnknown: true));
        combo.SelectedIndex = combo.Items.Count - 1;
    }

    private static void SetNumericValue(NumericUpDown numeric, decimal value)
    {
        if (value < numeric.Minimum)
        {
            numeric.Value = numeric.Minimum;
            return;
        }

        if (value > numeric.Maximum)
        {
            numeric.Value = numeric.Maximum;
            return;
        }

        numeric.Value = value;
    }

    private static string GetSkillLabel(int index)
    {
        switch (index)
        {
            case 0: return "wand_and_dagger";
            case 1: return "sword";
            case 2: return "axe";
            case 3: return "mace_and_flail";
            case 4: return "pole_and_staff";
            case 5: return "throwing";
            case 6: return "sling";
            case 7: return "bow";
            case 8: return "shield";
            case 9: return "hands_and_feet";
            case 11: return "artifacts";
            case 12: return "music";
            case 13: return "oratory";
            case 14: return "legerdemain";
            case 15: return "skulduggery";
            case 16: return "ninjutsu";
            case 22: return "scouting";
            case 23: return "mythology";
            case 24: return "scribe";
            case 25: return "alchemy";
            case 26: return "theology";
            case 27: return "theosophy";
            case 28: return "thaumaturgy";
            case 29: return "kirijutsu";
            default: return "unknown";
        }
    }

    private void GridOnCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (_grid.Rows[e.RowIndex].DataBoundItem is not CharacterRecord record)
        {
            return;
        }

        if (_grid.Columns[e.ColumnIndex].Name == "RaceDisplay")
        {
            e.Value = record.GetRaceDisplayName();
            e.FormattingApplied = true;
        }
        else if (_grid.Columns[e.ColumnIndex].Name == "ClassDisplay")
        {
            e.Value = record.GetClassDisplayName();
            e.FormattingApplied = true;
        }
    }

    private static void ConfigureTableGrid(DataGridView grid)
    {
        grid.Dock = DockStyle.Fill;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.RowHeadersVisible = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
    }

    private void ApplyStyle()
    {
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = Color.FromArgb(245, 247, 250);
        ForeColor = Color.FromArgb(33, 37, 41);
        ApplyControlStyle(Controls);

        StyleGrid(_grid);
        StyleGrid(_spellPointsGrid);
        StyleGrid(_skillsGrid);
        StyleGrid(_inventoryGrid);
        StyleGrid(_rawBytesGrid);
    }

    private void StyleGrid(DataGridView grid)
    {
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.DefaultCellStyle.BackColor = Color.White;
        grid.DefaultCellStyle.ForeColor = ForeColor;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(220, 236, 255);
        grid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(20, 52, 100);
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 252);
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 240, 246);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(47, 62, 79);
        grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
        grid.ColumnHeadersHeight = 34;
        grid.EnableHeadersVisualStyles = false;
        grid.GridColor = Color.FromArgb(220, 227, 234);
    }

    private void ApplyControlStyle(Control.ControlCollection controls)
    {
        foreach (Control control in controls)
        {
            switch (control)
            {
                case Button button:
                    button.BackColor = Color.FromArgb(42, 120, 228);
                    button.ForeColor = Color.White;
                    button.FlatAppearance.BorderColor = Color.FromArgb(29, 95, 184);
                    break;
                case TextBox textBox:
                    textBox.BackColor = Color.White;
                    textBox.ForeColor = Color.FromArgb(33, 37, 41);
                    textBox.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case NumericUpDown numeric:
                    numeric.BackColor = Color.White;
                    numeric.ForeColor = Color.FromArgb(33, 37, 41);
                    break;
                case ComboBox combo:
                    combo.BackColor = Color.White;
                    combo.ForeColor = Color.FromArgb(33, 37, 41);
                    break;
                case TabControl tabs:
                    tabs.BackColor = Color.FromArgb(245, 247, 250);
                    tabs.ForeColor = Color.FromArgb(33, 37, 41);
                    break;
                case TabPage page:
                    page.BackColor = Color.FromArgb(245, 247, 250);
                    page.ForeColor = Color.FromArgb(33, 37, 41);
                    break;
                case FlowLayoutPanel flowPanel:
                    flowPanel.BackColor = Color.FromArgb(245, 247, 250);
                    flowPanel.ForeColor = Color.FromArgb(33, 37, 41);
                    break;
                case Panel panel:
                    panel.BackColor = Color.FromArgb(245, 247, 250);
                    break;
                case Label label:
                    label.ForeColor = Color.FromArgb(52, 58, 64);
                    break;
            }

            ApplyControlStyle(control.Controls);
        }
    }

    private static Bitmap DecodePortraitFrame(byte[] bytes, int offset)
    {
        var bitmap = new Bitmap(24, 24, PixelFormat.Format24bppRgb);

        for (var tileY = 0; tileY < 3; tileY++)
        {
            for (var tileX = 0; tileX < 3; tileX++)
            {
                var tileIndex = tileY * 3 + tileX;
                var tileOffset = offset + tileIndex * 32;

                for (var row = 0; row < 8; row++)
                {
                    for (var col = 0; col < 8; col++)
                    {
                        var mask = 0x80 >> col;
                        var colorIndex = 0;
                        for (var plane = 0; plane < 4; plane++)
                        {
                            if ((bytes[tileOffset + row + (plane * 8)] & mask) != 0)
                            {
                                colorIndex |= (1 << plane);
                            }
                        }

                        var x = tileX * 8 + col;
                        var y = tileY * 8 + row;
                        bitmap.SetPixel(x, y, PortraitPalette[colorIndex]);
                    }
                }
            }
        }

        return bitmap;
    }

    private static Bitmap ScaleNearest(Bitmap source, int factor)
    {
        var output = new Bitmap(source.Width * factor, source.Height * factor, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(output))
        {
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(source, new Rectangle(0, 0, output.Width, output.Height));
        }

        return output;
    }

    private static (string FileName, int FrameIndex, string Source)? ResolvePortraitReference(byte portraitIndex, byte raw1A9, byte raw1AA)
    {
        if (portraitIndex < 42)
        {
            var fileIndex = portraitIndex / 14;
            var frameIndex = portraitIndex % 14;
            var fileName = fileIndex switch
            {
                0 => "WPORT1.EGA",
                1 => "WPORT2.EGA",
                2 => "WPORT3.EGA",
                _ => "WPORT1.EGA"
            };
            return (fileName, frameIndex, "0x19C portrait index");
        }

        if (raw1A9 <= 2)
        {
            if (raw1AA < 14)
            {
                var fileName = raw1A9 switch
                {
                    0 => "WPORT1.EGA",
                    1 => "WPORT2.EGA",
                    2 => "WPORT3.EGA",
                    _ => "WPORT1.EGA"
                };
                return (fileName, raw1AA, "0x1A9+0x1AA (0-based)");
            }

            if (raw1AA is >= 1 and <= 14)
            {
                var fileName = raw1A9 switch
                {
                    0 => "WPORT1.EGA",
                    1 => "WPORT2.EGA",
                    2 => "WPORT3.EGA",
                    _ => "WPORT1.EGA"
                };
                return (fileName, raw1AA - 1, "0x1A9+0x1AA (1-based)");
            }
        }

        if (raw1A9 < 42)
        {
            var fileIndex = raw1A9 / 14;
            var frameIndex = raw1A9 % 14;
            var fileName = fileIndex switch
            {
                0 => "WPORT1.EGA",
                1 => "WPORT2.EGA",
                2 => "WPORT3.EGA",
                _ => "WPORT1.EGA"
            };
            return (fileName, frameIndex, "0x1A9 absolute");
        }

        return null;
    }

    private sealed class ComboItem
    {
        public ComboItem(byte key, string value, bool isUnknown)
        {
            Key = key;
            Value = value;
            IsUnknown = isUnknown;
        }

        public byte Key { get; }

        public string Value { get; }

        public bool IsUnknown { get; }

        public override string ToString() => Value;
    }

    private static readonly Color[] PortraitPalette =
    {
        Color.FromArgb(0, 0, 0),
        Color.FromArgb(255, 255, 255),
        Color.FromArgb(85, 85, 255),
        Color.FromArgb(255, 85, 255),
        Color.FromArgb(255, 85, 85),
        Color.FromArgb(255, 255, 85),
        Color.FromArgb(85, 255, 85),
        Color.FromArgb(85, 255, 255),
        Color.FromArgb(85, 85, 85),
        Color.FromArgb(170, 170, 170),
        Color.FromArgb(0, 0, 170),
        Color.FromArgb(170, 0, 170),
        Color.FromArgb(170, 0, 0),
        Color.FromArgb(170, 85, 0),
        Color.FromArgb(0, 170, 0),
        Color.FromArgb(0, 170, 170),
    };
}
