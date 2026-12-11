using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MapEditor;

/// <summary>Edits one event entry: its cell, flag and raw words, plus every decoded field of its opcode.</summary>
internal sealed class EventEditorPanel : Panel
{
    private readonly Label _title = UiHelpers.Label("No event selected", bold: true);
    private readonly ComboBox _opcode = UiHelpers.Combo(Array.Empty<string>(), 260);
    private readonly NumericUpDown _block = UiHelpers.Numeric(0, MapRecord.BlockCount - 1, width: 60);
    private readonly NumericUpDown _row = UiHelpers.Numeric(0, 7, width: 60);
    private readonly NumericUpDown _col = UiHelpers.Numeric(0, 7, width: 60);
    private readonly NumericUpDown _flag = UiHelpers.Numeric(0, 255, width: 60);
    private readonly NumericUpDown _w0 = UiHelpers.Numeric(0, 0xFFFF, hex: true);
    private readonly NumericUpDown _w1 = UiHelpers.Numeric(0, 0xFFFF, hex: true);
    private readonly NumericUpDown _w2 = UiHelpers.Numeric(0, 0xFFFF, hex: true);
    private readonly NumericUpDown _param = UiHelpers.Numeric(0, 0xFF, hex: true);
    private readonly Label _description = new Label { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Color.FromArgb(20, 70, 140), Margin = new Padding(3, 6, 3, 6) };
    private readonly Label _summary = new Label { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Color.DimGray, Margin = new Padding(3, 3, 3, 6) };
    private readonly TableLayoutPanel _fieldsTable = UiHelpers.FormTable(210);
    private readonly List<(EventField Field, Control Editor, Label Value)> _fieldEditors = new List<(EventField, Control, Label)>();
    private readonly TableLayoutPanel _commonTable;

    private MapRecord? _map;
    private int _index = -1;
    private bool _updating;
    private byte _fieldsBuiltFor = 0xFF;

    public EventEditorPanel()
    {
        AutoScroll = true;
        Dock = DockStyle.Fill;

        _opcode.Items.Add("0x00 (empty slot)");
        foreach (var info in EventSchema.All)
        {
            _opcode.Items.Add(info);
        }

        _commonTable = UiHelpers.FormTable(110);
        UiHelpers.AddFullRow(_commonTable, _title);
        UiHelpers.AddRow(_commonTable, "Opcode", _opcode);
        UiHelpers.AddRow(_commonTable, "Cell", UiHelpers.Flow(UiHelpers.Label("block"), _block, UiHelpers.Label("row"), _row, UiHelpers.Label("col"), _col));
        UiHelpers.AddRow(_commonTable, "Run-once flag", UiHelpers.Flow(_flag, UiHelpers.Label("(0 = always runs; set by the completion mode)")));
        UiHelpers.AddRow(_commonTable, "Raw words (hex)", UiHelpers.Flow(UiHelpers.Label("w0"), _w0, UiHelpers.Label("w1"), _w1, UiHelpers.Label("w2"), _w2, UiHelpers.Label("param"), _param));
        UiHelpers.AddFullRow(_commonTable, _summary);
        UiHelpers.AddFullRow(_commonTable, _description);

        Controls.Add(_fieldsTable);
        Controls.Add(_commonTable);

        _opcode.SelectedIndexChanged += (_, __) => Edit(e => e.Opcode = _opcode.SelectedItem is OpcodeInfo info ? info.Opcode : (byte)0);
        _block.ValueChanged += (_, __) => Edit(e => e.Block = (byte)_block.Value);
        _row.ValueChanged += (_, __) => Edit(e => e.Row = (byte)_row.Value);
        _col.ValueChanged += (_, __) => Edit(e => e.Column = (byte)_col.Value);
        _flag.ValueChanged += (_, __) => Edit(e => e.Flag = (byte)_flag.Value);
        _w0.ValueChanged += (_, __) => Edit(e => e.W0 = (ushort)_w0.Value);
        _w1.ValueChanged += (_, __) => Edit(e => e.W1 = (ushort)_w1.Value);
        _w2.ValueChanged += (_, __) => Edit(e => e.W2 = (ushort)_w2.Value);
        _param.ValueChanged += (_, __) => Edit(e => e.Param = (byte)_param.Value);
        SetEvent(null, -1);
    }

    /// <summary>Raised before a value is written, so the owner can take an undo snapshot.</summary>
    public event EventHandler? BeforeChange;

    public event EventHandler? Changed;

    public INameLookup Names { get; set; } = NullNameLookup.Instance;

    public GameText? GameText { get; set; }

    public int EventIndex => _index;

    public void SetEvent(MapRecord? map, int index)
    {
        _map = map;
        _index = map == null ? -1 : index;
        RefreshValues();
    }

    public void RefreshValues()
    {
        _updating = true;
        try
        {
            var enabled = _map != null && _index >= 0;
            foreach (Control control in _commonTable.Controls)
            {
                control.Enabled = enabled;
            }

            _title.Enabled = true;
            if (!enabled)
            {
                _title.Text = "No event selected";
                _description.Text = "Select an event in the list, or use the Event tool on the map.";
                _summary.Text = string.Empty;
                BuildFields(null);
                return;
            }

            var entry = _map!.GetEvent(_index);
            _title.Text = $"Event #{_index} on map {_map.MapIndex}";
            var info = EventSchema.Get(entry.Opcode);
            _opcode.SelectedIndex = entry.Opcode == 0 ? 0 : info == null ? -1 : _opcode.Items.IndexOf(info);
            if (info == null && entry.Opcode != 0)
            {
                _opcode.Text = $"0x{entry.Opcode:X2} (no-op)";
            }

            UiHelpers.SetValue(_block, entry.Block);
            UiHelpers.SetValue(_row, entry.Row);
            UiHelpers.SetValue(_col, entry.Column);
            UiHelpers.SetValue(_flag, entry.Flag);
            UiHelpers.SetValue(_w0, entry.W0);
            UiHelpers.SetValue(_w1, entry.W1);
            UiHelpers.SetValue(_w2, entry.W2);
            UiHelpers.SetValue(_param, entry.Param);
            _summary.Text = info?.Summary ?? (entry.Opcode == 0 ? "Empty slot. Choose an opcode to use it." : "This opcode is a no-op in the game.");
            _description.Text = EventSchema.Describe(entry, Names);

            if (_fieldsBuiltFor != entry.Opcode)
            {
                BuildFields(info);
                _fieldsBuiltFor = entry.Opcode;
            }

            foreach (var (field, editor, valueLabel) in _fieldEditors)
            {
                var value = field.Get(entry);
                switch (editor)
                {
                    case CheckBox check: check.Checked = value != 0; break;
                    case ComboBox combo: UiHelpers.SetIndex(combo, value); break;
                    case NumericUpDown numeric: UiHelpers.SetValue(numeric, value); break;
                    case FlowLayoutPanel flow when flow.Controls[0] is NumericUpDown inner: UiHelpers.SetValue(inner, value); break;
                }

                valueLabel.Text = ValueText(field, value);
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private string ValueText(EventField field, int value)
    {
        switch (field.Kind)
        {
            case FieldKind.Message:
            case FieldKind.Item:
            case FieldKind.Monster:
            case FieldKind.Npc:
            case FieldKind.Treasure:
            case FieldKind.Map:
                return EventSchema.FormatValue(field, value, Names);
            case FieldKind.Direction when field.MaxValue > 3:
                return value <= 3 ? Directions.Name(value) : "(not a direction)";
            default:
                return string.Empty;
        }
    }

    private void BuildFields(OpcodeInfo? info)
    {
        _fieldsTable.SuspendLayout();
        _fieldsTable.Controls.Clear();
        _fieldsTable.RowStyles.Clear();
        _fieldsTable.RowCount = 0;
        _fieldEditors.Clear();
        _fieldsBuiltFor = 0xFF;
        if (info != null)
        {
            UiHelpers.AddFullRow(_fieldsTable, UiHelpers.Label("Decoded fields", bold: true));
            foreach (var field in info.Fields)
            {
                var editor = CreateEditor(field);
                var valueLabel = new Label { AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = Color.FromArgb(20, 70, 140), Margin = new Padding(3, 6, 3, 3) };
                var row = _fieldsTable.RowCount++;
                _fieldsTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var label = UiHelpers.Label($"{field.Name}\n[{field.Location}]");
                _fieldsTable.Controls.Add(label, 0, row);
                _fieldsTable.Controls.Add(UiHelpers.Flow(editor, valueLabel), 1, row);
                if (!string.IsNullOrEmpty(field.Help))
                {
                    var tip = new ToolTip();
                    tip.SetToolTip(label, field.Help);
                    tip.SetToolTip(editor, field.Help);
                }

                _fieldEditors.Add((field, editor, valueLabel));
            }
        }

        _fieldsTable.ResumeLayout();
    }

    private Control CreateEditor(EventField field)
    {
        switch (field.Kind)
        {
            case FieldKind.Bool:
            {
                var check = new CheckBox { AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
                check.CheckedChanged += (_, __) => SetField(field, check.Checked ? 1 : 0);
                return check;
            }

            case FieldKind.Choice:
            case FieldKind.Completion:
            case FieldKind.Wall:
            case FieldKind.Feature:
            case FieldKind.Direction when field.MaxValue == 3:
            {
                IEnumerable<string> choices;
                switch (field.Kind)
                {
                    case FieldKind.Completion: choices = GameConstants.CompletionModes; break;
                    case FieldKind.Wall: choices = GameConstants.WallNames; break;
                    case FieldKind.Feature: choices = GameConstants.Features.Select(f => f.Label); break;
                    case FieldKind.Direction: choices = Enumerable.Range(0, 4).Select(d => $"{d}: {Directions.Name(d)}"); break;
                    default: choices = field.Choices ?? Array.Empty<string>(); break;
                }

                var list = choices.ToList();
                for (var v = list.Count; v <= field.MaxValue && v < 64; v++)
                {
                    list.Add($"{v}");
                }

                var combo = UiHelpers.Combo(list, 230);
                combo.SelectedIndexChanged += (_, __) =>
                {
                    if (combo.SelectedIndex >= 0)
                    {
                        SetField(field, combo.SelectedIndex);
                    }
                };
                return combo;
            }

            default:
            {
                var numeric = UiHelpers.Numeric(0, field.MaxValue, hex: field.Kind == FieldKind.Hex, width: 80);
                numeric.ValueChanged += (_, __) => SetField(field, (int)numeric.Value);
                var picker = PickerFor(field);
                if (picker == null)
                {
                    return numeric;
                }

                var pick = new Button { Text = "...", Width = 28, Height = 24, Margin = new Padding(1) };
                pick.Click += (_, __) =>
                {
                    var entries = picker();
                    if (entries.Count == 0)
                    {
                        MessageBox.Show(this, "Load names from a game folder first (File > Load Names From Game Folder).", "Map Editor", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    using (var dialog = new PickerDialog($"Choose {field.Name}", entries, (int)numeric.Value))
                    {
                        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedId != null && dialog.SelectedId.Value <= field.MaxValue)
                        {
                            numeric.Value = dialog.SelectedId.Value;
                        }
                    }
                };
                return UiHelpers.Flow(numeric, pick);
            }
        }
    }

    private Func<List<KeyValuePair<int, string>>>? PickerFor(EventField field)
    {
        switch (field.Kind)
        {
            case FieldKind.Message:
                return () => GameText?.Messages.OrderBy(p => p.Key).ToList() ?? new List<KeyValuePair<int, string>>();
            case FieldKind.Item:
                return () => Records(GameText.ItemType, id => GameText!.Item(id));
            case FieldKind.Monster:
                return () => Records(GameText.MonsterType, id => GameText!.Monster(id));
            case FieldKind.Npc:
                return () => Records(GameText.NpcType, id => GameText!.Npc(id));
            case FieldKind.Treasure:
                return () => Records(GameText.TreasureType, id => GameText!.Treasure(id));
            default:
                return null;
        }
    }

    private List<KeyValuePair<int, string>> Records(int type, Func<int, string> name)
    {
        if (GameText == null)
        {
            return new List<KeyValuePair<int, string>>();
        }

        return Enumerable.Range(0, GameText.RecordCount(type)).Select(id => new KeyValuePair<int, string>(id, name(id))).ToList();
    }

    private void SetField(EventField field, int value)
    {
        Edit(e => field.Set(e, Math.Min(value, field.MaxValue)));
    }

    private void Edit(Action<MapEvent> change)
    {
        if (_updating || _map == null || _index < 0)
        {
            return;
        }

        BeforeChange?.Invoke(this, EventArgs.Empty);
        change(_map.GetEvent(_index));
        RefreshValues();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
