using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MapEditor;

internal static class UiHelpers
{
    public static NumericUpDown Numeric(int min, int max, bool hex = false, int width = 80)
    {
        return new NumericUpDown
        {
            Minimum = min,
            Maximum = max,
            Hexadecimal = hex,
            Width = width,
            Anchor = AnchorStyles.Left,
        };
    }

    public static ComboBox Combo(IEnumerable<string> items, int width = 200)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, Anchor = AnchorStyles.Left };
        combo.Items.AddRange(items.Cast<object>().ToArray());
        return combo;
    }

    public static Label Label(string text, bool bold = false)
    {
        var label = new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
        if (bold)
        {
            label.Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold);
        }

        return label;
    }

    public static Button Button(string text, EventHandler onClick, int width = 0)
    {
        var button = new Button { Text = text, AutoSize = width == 0, Height = 28, Margin = new Padding(3) };
        if (width > 0)
        {
            button.Width = width;
        }

        button.Click += onClick;
        return button;
    }

    public static void SetValue(NumericUpDown numeric, decimal value)
    {
        numeric.Value = Math.Max(numeric.Minimum, Math.Min(numeric.Maximum, value));
    }

    public static void SetIndex(ComboBox combo, int index)
    {
        combo.SelectedIndex = index >= 0 && index < combo.Items.Count ? index : -1;
    }

    /// <summary>A two-column label/editor table that grows downward.</summary>
    public static TableLayoutPanel FormTable(int labelWidth = 170)
    {
        var table = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            Padding = new Padding(4),
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelWidth));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return table;
    }

    public static void AddRow(TableLayoutPanel table, string label, Control editor)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(Label(label), 0, row);
        table.Controls.Add(editor, 1, row);
    }

    public static void AddFullRow(TableLayoutPanel table, Control control)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(control, 0, row);
        table.SetColumnSpan(control, 2);
    }

    public static FlowLayoutPanel Flow(params Control[] controls)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
        flow.Controls.AddRange(controls);
        return flow;
    }
}

/// <summary>Searchable list of (id, name) pairs, used to pick messages, items, monsters and NPCs.</summary>
internal sealed class PickerDialog : Form
{
    private readonly List<KeyValuePair<int, string>> _entries;
    private readonly TextBox _filter = new TextBox { Dock = DockStyle.Top };
    private readonly ListBox _list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };

    public PickerDialog(string title, IEnumerable<KeyValuePair<int, string>> entries, int current)
    {
        Text = title;
        Width = 640;
        Height = 560;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        _entries = entries.ToList();

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 38 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(_list);
        Controls.Add(_filter);
        Controls.Add(buttons);

        _filter.TextChanged += (_, __) => Populate(SelectedId ?? current);
        _list.DoubleClick += (_, __) =>
        {
            if (SelectedId != null)
            {
                DialogResult = DialogResult.OK;
            }
        };
        Populate(current);
    }

    public int? SelectedId => _list.SelectedItem is Entry entry ? entry.Id : (int?)null;

    private void Populate(int select)
    {
        var filter = _filter.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var pair in _entries)
        {
            var text = $"{pair.Key}: {pair.Value}";
            if (filter.Length == 0 || text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var index = _list.Items.Add(new Entry(pair.Key, text));
                if (pair.Key == select)
                {
                    _list.SelectedIndex = index;
                }
            }
        }

        _list.EndUpdate();
    }

    private sealed class Entry
    {
        public Entry(int id, string text)
        {
            Id = id;
            Text = text;
        }

        public int Id { get; }

        public string Text { get; }

        public override string ToString() => Text;
    }
}
