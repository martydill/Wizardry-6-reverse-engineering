using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CharacterRosterEditor;

/// <summary>Searchable list of SCENARIO.DBS items for choosing an inventory item by name.</summary>
internal sealed class ItemPickerDialog : Form
{
    private readonly TextBox _filterTextBox = new TextBox();
    private readonly ListBox _itemsList = new ListBox();
    private readonly ItemMetadata[] _allItems;

    private ItemPickerDialog(ScenarioDatabase database, ushort currentItemId)
    {
        Text = "Pick Item";
        Width = 460;
        Height = 560;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        _allItems = database.ItemsById.Values.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), RowCount = 3, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _filterTextBox.Dock = DockStyle.Fill;
        _filterTextBox.TextChanged += (_, __) => ApplyFilter();

        _itemsList.Dock = DockStyle.Fill;
        _itemsList.IntegralHeight = false;
        _itemsList.FormattingEnabled = true; // required for the Format event below to be raised
        _itemsList.Format += (_, e) =>
        {
            if (e.ListItem is ItemMetadata item)
            {
                e.Value = $"{item.Name}  (id {item.ItemId}, wt {item.WeightTenths / 10.0:0.0})";
            }
        };
        _itemsList.DoubleClick += (_, __) => AcceptSelection();

        var okButton = new Button { Text = "OK", AutoSize = true };
        okButton.Click += (_, __) => AcceptSelection();
        var clearButton = new Button { Text = "Empty Slot", AutoSize = true };
        clearButton.Click += (_, __) =>
        {
            SelectedItemId = 0;
            DialogResult = DialogResult.OK;
        };
        var cancelButton = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(okButton);
        buttons.Controls.Add(clearButton);

        layout.Controls.Add(_filterTextBox, 0, 0);
        layout.Controls.Add(_itemsList, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        Controls.Add(layout);

        AcceptButton = okButton;
        CancelButton = cancelButton;

        ApplyFilter();
        var current = _allItems.FirstOrDefault(item => item.ItemId == currentItemId);
        if (current != null)
        {
            _itemsList.SelectedItem = current;
        }
    }

    public ushort? SelectedItemId { get; private set; }

    public static ushort? Show(IWin32Window owner, ScenarioDatabase database, ushort currentItemId)
    {
        using (var dialog = new ItemPickerDialog(database, currentItemId))
        {
            return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedItemId : null;
        }
    }

    private void ApplyFilter()
    {
        var filter = _filterTextBox.Text.Trim();
        var selected = _itemsList.SelectedItem;
        _itemsList.BeginUpdate();
        _itemsList.Items.Clear();
        foreach (var item in _allItems)
        {
            if (filter.Length == 0
                || item.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                || item.ItemId.ToString() == filter)
            {
                _itemsList.Items.Add(item);
            }
        }

        _itemsList.EndUpdate();
        if (selected != null && _itemsList.Items.Contains(selected))
        {
            _itemsList.SelectedItem = selected;
        }
    }

    private void AcceptSelection()
    {
        if (_itemsList.SelectedItem is ItemMetadata item)
        {
            SelectedItemId = item.ItemId;
            DialogResult = DialogResult.OK;
        }
    }
}
