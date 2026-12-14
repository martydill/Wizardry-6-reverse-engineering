using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace PicEditor;

internal sealed class MainForm : Form
{
    private readonly DomainUpDown _frameList = new DomainUpDown();
    private readonly FlowLayoutPanel _frameStrip = new FlowLayoutPanel();
    private readonly PictureBox _canvas = new PictureBox();
    private readonly PictureBox _nativePreview = new PictureBox();
    private readonly FlowLayoutPanel _palettePanel = new FlowLayoutPanel();
    private readonly NumericUpDown _zoomNumeric = new NumericUpDown();
    private readonly CheckBox _showGridCheckBox = new CheckBox();
    private readonly Label _statusLabel = new Label();

    // Whole-frame snapshots (size, pixels and empty-slot flag): a paste into an empty slot changes its size.
    private readonly List<Stack<IndexedFrame>> _undoStacks = new List<Stack<IndexedFrame>>();
    private readonly List<Stack<IndexedFrame>> _redoStacks = new List<Stack<IndexedFrame>>();

    private SpriteDocument? _document;
    private int _currentFrameIndex;
    private int _zoom = 6;
    private int _selectedColorIndex = 1;
    private bool _dragging;
    private IndexedFrame? _copiedFrame;

    public MainForm()
    {
        Text = "Wizardry 6 PIC/WPORT Pixel Editor";
        Width = 1400;
        Height = 900;
        StartPosition = FormStartPosition.CenterScreen;
        BuildUi();
        ApplyStyle();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 10, Padding = new Padding(8) };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(left, 0, 0);

        left.Controls.Add(CreateButton("Open", (_, __) => OpenFile()), 0, 0);
        left.Controls.Add(CreateButton("Save", (_, __) => SaveFile(false)), 0, 1);
        left.Controls.Add(CreateButton("Save As", (_, __) => SaveFile(true)), 0, 2);

        var zoomPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 36 };
        zoomPanel.Controls.Add(new Label { Text = "Zoom", Width = 60, TextAlign = ContentAlignment.MiddleLeft });
        _zoomNumeric.Minimum = 4;
        _zoomNumeric.Maximum = 32;
        _zoomNumeric.Value = 6;
        _zoomNumeric.ValueChanged += (_, __) =>
        {
            _zoom = (int)_zoomNumeric.Value;
            Redraw();
        };
        zoomPanel.Controls.Add(_zoomNumeric);
        left.Controls.Add(zoomPanel, 0, 3);

        _showGridCheckBox.Text = "Show Grid";
        _showGridCheckBox.AutoSize = true;
        _showGridCheckBox.Checked = true;
        _showGridCheckBox.CheckedChanged += (_, __) => Redraw();
        left.Controls.Add(_showGridCheckBox, 0, 4);

        left.Controls.Add(new Label { Text = "Frames", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft }, 0, 5);
        _frameList.Height = 44;
        _frameList.ReadOnly = true;
        _frameList.Wrap = false;
        _frameList.TextAlign = HorizontalAlignment.Left;
        _frameList.Dock = DockStyle.Fill;
        _frameList.SelectedItemChanged += (_, __) =>
        {
            var selectedIndex = _frameList.Items.IndexOf(_frameList.SelectedItem);
            if (selectedIndex >= 0 && selectedIndex != _currentFrameIndex)
            {
                SelectFrameInStrip(selectedIndex);
                Redraw();
            }
        };
        left.Controls.Add(_frameList, 0, 6);

        var frameEditPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 72, WrapContents = true };
        frameEditPanel.Controls.Add(CreateButton("Copy Frame", (_, __) => CopyFrame()));
        frameEditPanel.Controls.Add(CreateButton("Paste Frame", (_, __) => PasteFrame()));
        frameEditPanel.Controls.Add(CreateButton("Duplicate", (_, __) => DuplicateFrame()));
        frameEditPanel.Controls.Add(CreateButton("Insert Blank", (_, __) => InsertBlankFrameAfter()));
        frameEditPanel.Controls.Add(CreateButton("Delete Frame", (_, __) => DeleteFrame()));
        left.Controls.Add(frameEditPanel, 0, 7);

        var undoPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 36 };
        undoPanel.Controls.Add(CreateButton("Undo", (_, __) => Undo()));
        undoPanel.Controls.Add(CreateButton("Redo", (_, __) => Redo()));
        left.Controls.Add(undoPanel, 0, 8);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, Padding = new Padding(8) };
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 116));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(right, 1, 0);

        _statusLabel.Text = "Open WPORT*.EGA or *.PIC to begin.";
        _statusLabel.Dock = DockStyle.Fill;
        _statusLabel.Height = 24;
        right.Controls.Add(_statusLabel, 0, 0);

        _frameStrip.Dock = DockStyle.Fill;
        _frameStrip.AutoScroll = true;
        _frameStrip.WrapContents = false;
        _frameStrip.FlowDirection = FlowDirection.LeftToRight;
        _frameStrip.Padding = new Padding(4);
        right.Controls.Add(_frameStrip, 0, 1);

        var editorAndPreview = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterDistance = 880,
        };
        right.Controls.Add(editorAndPreview, 0, 2);

        _canvas.Dock = DockStyle.Fill;
        _canvas.SizeMode = PictureBoxSizeMode.Normal;
        _canvas.TabStop = true;
        _canvas.MouseDown += CanvasOnMouseDown;
        _canvas.MouseMove += CanvasOnMouseMove;
        _canvas.MouseUp += (_, __) => _dragging = false;
        _canvas.MouseEnter += (_, __) => _canvas.Focus();
        _canvas.MouseWheel += CanvasOnMouseWheel;
        editorAndPreview.Panel1.AutoScroll = true;
        editorAndPreview.Panel1.Controls.Add(_canvas);

        var previewPanel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, Padding = new Padding(8) };
        previewPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        previewPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        previewPanel.Controls.Add(
            new Label { Text = "1x Preview", Dock = DockStyle.Fill, Height = 20, TextAlign = ContentAlignment.MiddleLeft },
            0,
            0);
        _nativePreview.Dock = DockStyle.Top;
        _nativePreview.SizeMode = PictureBoxSizeMode.Normal;
        previewPanel.Controls.Add(_nativePreview, 0, 1);
        editorAndPreview.Panel2.Controls.Add(previewPanel);

        _palettePanel.Dock = DockStyle.Fill;
        _palettePanel.WrapContents = true;
        _palettePanel.Height = 80;
        right.Controls.Add(_palettePanel, 0, 3);

        KeyPreview = true;
        KeyDown += MainFormOnKeyDown;
    }

    private Button CreateButton(string text, EventHandler onClick)
    {
        var b = new Button
        {
            Text = text,
            Width = 120,
            Height = 30,
            Margin = new Padding(0, 0, 8, 8),
        };
        b.Click += onClick;
        return b;
    }

    private void MainFormOnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Control && e.KeyCode == Keys.O)
        {
            OpenFile();
            e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.S && !e.Shift)
        {
            SaveFile(false);
            e.SuppressKeyPress = true;
        }
        else if (e.Control && e.Shift && e.KeyCode == Keys.S)
        {
            SaveFile(true);
            e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.Z)
        {
            Undo();
            e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.Y)
        {
            Redo();
            e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.Left)
        {
            StepFrame(-1);
        }
        else if (e.KeyCode == Keys.Right)
        {
            StepFrame(1);
        }
        else if (e.Control && e.KeyCode == Keys.C)
        {
            CopyFrame();
            e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.V)
        {
            PasteFrame();
            e.SuppressKeyPress = true;
        }
    }

    private void OpenFile()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Wizardry art (*.ega;*.pic)|*.ega;*.pic|All files (*.*)|*.*",
            Title = "Open WPORT or PIC",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            _document = ImageFormats.Load(dialog.FileName);
            _currentFrameIndex = 0;
            _undoStacks.Clear();
            _redoStacks.Clear();
            foreach (var _ in _document.Frames)
            {
                _undoStacks.Add(new Stack<IndexedFrame>());
                _redoStacks.Add(new Stack<IndexedFrame>());
            }

            ReloadFrameList();
            ReloadFrameStrip();
            BuildPalette();
            Redraw();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Open failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveFile(bool saveAs)
    {
        if (_document == null)
        {
            return;
        }

        var targetPath = _document.SourcePath ?? string.Empty;
        if (saveAs || string.IsNullOrWhiteSpace(targetPath))
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "Wizardry art (*.ega;*.pic)|*.ega;*.pic|All files (*.*)|*.*",
                FileName = Path.GetFileName(targetPath),
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            targetPath = dialog.FileName;
        }

        try
        {
            if (_document.Kind == "wport")
            {
                ImageFormats.SaveWport(targetPath, _document);
                _statusLabel.Text = $"Saved WPORT: {targetPath}";
            }
            else
            {
                ImageFormats.SavePic(targetPath, _document);
                _statusLabel.Text = $"Saved PIC: {targetPath}";
            }

            _document.SourcePath = targetPath;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Save failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ReloadFrameList()
    {
        _frameList.Items.Clear();
        if (_document == null)
        {
            return;
        }

        for (var i = 0; i < _document.Frames.Count; i++)
        {
            _frameList.Items.Add(FrameLabel(i, _document.Frames[i]));
        }

        if (_frameList.Items.Count > 0)
        {
            _frameList.SelectedItem = _frameList.Items[_currentFrameIndex];
        }
    }

    // 1-based, as the game numbers PIC frames (frame N = record N-1).
    private static string FrameLabel(int index, IndexedFrame frame) => frame.IsEmptySlot
        ? $"Frame {index + 1} (empty)"
        : $"Frame {index + 1} ({frame.Width}x{frame.Height})";

    /// <summary>
    /// Redraws after the current frame's content changed; when its list label changed too (an empty
    /// slot filled or emptied, or a new size), rebuilds the frame list and strip as well.
    /// </summary>
    private void RefreshAfterFrameChange(string labelBefore)
    {
        var frame = CurrentFrame();
        if (frame != null && FrameLabel(_currentFrameIndex, frame) != labelBefore)
        {
            ReloadFrameList();
            ReloadFrameStrip();
        }

        Redraw();
    }

    private void ReloadFrameStrip()
    {
        foreach (Control control in _frameStrip.Controls)
        {
            if (control is Panel panel)
            {
                foreach (Control child in panel.Controls)
                {
                    if (child is PictureBox pictureBox)
                    {
                        pictureBox.Image?.Dispose();
                    }
                }
            }
        }

        _frameStrip.Controls.Clear();
        if (_document == null)
        {
            return;
        }

        for (var i = 0; i < _document.Frames.Count; i++)
        {
            var frameIndex = i;
            var frame = _document.Frames[i];
            var card = new Panel
            {
                Width = 86,
                Height = 86,
                Padding = new Padding(2),
                Margin = new Padding(2),
                BackColor = frameIndex == _currentFrameIndex ? SelectedCardColor : CardColor,
                Cursor = Cursors.Hand,
            };

            var thumbnail = new PictureBox
            {
                Width = 80,
                Height = 64,
                Top = 2,
                Left = 2,
                SizeMode = PictureBoxSizeMode.Normal,
                Image = RenderFrameThumbnail(frame, 80, 64),
                Cursor = Cursors.Hand,
            };
            var label = new Label
            {
                Text = $"#{frameIndex + 1}",
                AutoSize = false,
                Width = 80,
                Height = 16,
                Top = 68,
                Left = 2,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
            };

            void SelectFrame(object? _, EventArgs __)
            {
                if (frameIndex == _currentFrameIndex)
                {
                    return;
                }

                SelectFrameInStrip(frameIndex);
                _frameList.SelectedItem = _frameList.Items[frameIndex];
                Redraw();
            }

            card.Click += SelectFrame;
            thumbnail.Click += SelectFrame;
            label.Click += SelectFrame;

            card.Controls.Add(thumbnail);
            card.Controls.Add(label);
            _frameStrip.Controls.Add(card);
        }
    }

    private static readonly Color SelectedCardColor = Color.FromArgb(180, 210, 255);
    private static readonly Color CardColor = Color.FromArgb(233, 236, 239);

    /// <summary>
    /// Makes <paramref name="newIndex"/> the current frame without rebuilding the strip, which made
    /// every thumbnail flicker: only the two cards involved are touched. The frame being left gets a
    /// fresh thumbnail, since it may have been drawn on while it was selected.
    /// </summary>
    private void SelectFrameInStrip(int newIndex)
    {
        var previousIndex = _currentFrameIndex;
        _currentFrameIndex = newIndex;
        if (_document == null || _frameStrip.Controls.Count != _document.Frames.Count)
        {
            ReloadFrameStrip();
            return;
        }

        if (previousIndex >= 0 && previousIndex < _frameStrip.Controls.Count && previousIndex != newIndex)
        {
            var previousCard = _frameStrip.Controls[previousIndex];
            previousCard.BackColor = CardColor;
            foreach (Control child in previousCard.Controls)
            {
                if (child is PictureBox pictureBox)
                {
                    var oldImage = pictureBox.Image;
                    pictureBox.Image = RenderFrameThumbnail(_document.Frames[previousIndex], 80, 64);
                    oldImage?.Dispose();
                }
            }
        }

        if (newIndex >= 0 && newIndex < _frameStrip.Controls.Count)
        {
            var card = _frameStrip.Controls[newIndex];
            card.BackColor = SelectedCardColor;
            _frameStrip.ScrollControlIntoView(card);
        }
    }

    private void BuildPalette()
    {
        _palettePanel.Controls.Clear();
        if (_document == null)
        {
            return;
        }

        for (var i = 0; i < 16; i++)
        {
            var index = i;
            var button = new Button
            {
                Width = 36,
                Height = 36,
                BackColor = _document.Palette[i],
                Margin = new Padding(2),
                FlatStyle = FlatStyle.Flat,
            };
            button.FlatAppearance.BorderColor = i == _selectedColorIndex ? Color.White : Color.Black;
            button.FlatAppearance.BorderSize = i == _selectedColorIndex ? 3 : 1;
            button.Click += (_, __) =>
            {
                _selectedColorIndex = index;
                BuildPalette();
            };
            _palettePanel.Controls.Add(button);
        }
    }

    private bool CanModifyFrameCount() => _document != null && _document.Kind == "pic";

    private bool CanAddFrame()
    {
        if (_document == null || _document.Frames.Count < ImageFormats.MaxPicFrames)
        {
            return true;
        }

        MessageBox.Show(this, $"A PIC file holds at most {ImageFormats.MaxPicFrames} frames.", "Frame limit", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

    private void CopyFrame()
    {
        var frame = CurrentFrame();
        if (frame == null)
        {
            return;
        }

        _copiedFrame = FrameEditingService.Copy(frame);
        _statusLabel.Text = $"Copied frame {_currentFrameIndex + 1}.";
    }

    private void PasteFrame()
    {
        var frame = CurrentFrame();
        if (frame == null || _copiedFrame == null)
        {
            return;
        }

        // Snapshot before pasting so Undo restores the frame the paste replaced.
        var before = frame.Clone();
        var labelBefore = FrameLabel(_currentFrameIndex, frame);
        if (!FrameEditingService.Paste(frame, _copiedFrame))
        {
            MessageBox.Show(this, "Copied frame dimensions do not match current frame.", "Paste failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _undoStacks[_currentFrameIndex].Push(before);
        _redoStacks[_currentFrameIndex].Clear();
        RefreshAfterFrameChange(labelBefore);
    }

    private void DuplicateFrame()
    {
        var frame = CurrentFrame();
        if (frame == null || _document == null || !CanModifyFrameCount() || !CanAddFrame())
        {
            return;
        }

        var insertIndex = FrameEditingService.Duplicate(_document.Frames, _currentFrameIndex);
        _undoStacks.Insert(insertIndex, new Stack<IndexedFrame>());
        _redoStacks.Insert(insertIndex, new Stack<IndexedFrame>());
        _currentFrameIndex = insertIndex;
        ReloadFrameList();
        ReloadFrameStrip();
        Redraw();
    }

    private void InsertBlankFrameAfter()
    {
        var frame = CurrentFrame();
        if (frame == null || _document == null || !CanModifyFrameCount() || !CanAddFrame())
        {
            return;
        }

        var insertIndex = FrameEditingService.InsertBlankAfter(_document.Frames, _currentFrameIndex);
        _undoStacks.Insert(insertIndex, new Stack<IndexedFrame>());
        _redoStacks.Insert(insertIndex, new Stack<IndexedFrame>());
        _currentFrameIndex = insertIndex;
        ReloadFrameList();
        ReloadFrameStrip();
        Redraw();
    }

    private void DeleteFrame()
    {
        if (_document == null || !CanModifyFrameCount())
        {
            return;
        }

        if (_document.Frames.Count <= 1)
        {
            MessageBox.Show(this, "PIC document must contain at least one frame.", "Delete blocked", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var removedIndex = _currentFrameIndex;
        _currentFrameIndex = FrameEditingService.DeleteAt(_document.Frames, removedIndex);
        _undoStacks.RemoveAt(removedIndex);
        _redoStacks.RemoveAt(removedIndex);
        ReloadFrameList();
        ReloadFrameStrip();
        Redraw();
    }

    private void CanvasOnMouseDown(object? sender, MouseEventArgs e)
    {
        if (_document == null)
        {
            return;
        }

        _canvas.Focus();
        _dragging = true;
        PushUndo();
        PaintAt(e.X, e.Y);
    }

    private void CanvasOnMouseMove(object? sender, MouseEventArgs e)
    {
        if (_dragging)
        {
            PaintAt(e.X, e.Y);
        }
    }

    private void CanvasOnMouseWheel(object? sender, MouseEventArgs e)
    {
        if (e.Delta == 0)
        {
            return;
        }

        SetZoom(_zoom + (e.Delta > 0 ? 1 : -1));
    }

    private void PaintAt(int x, int y)
    {
        var frame = CurrentFrame();
        if (frame == null)
        {
            return;
        }

        var px = x / _zoom;
        var py = y / _zoom;
        if (px < 0 || py < 0 || px >= frame.Width || py >= frame.Height)
        {
            return;
        }

        var pixelIndex = (py * frame.Width) + px;
        var selectedColor = (byte)_selectedColorIndex;
        if (frame.Pixels[pixelIndex] == selectedColor)
        {
            return;
        }

        frame.Pixels[pixelIndex] = selectedColor;
        if (frame.IsEmptySlot)
        {
            // Painting an empty slot makes it a real frame; its list label changes.
            var labelBefore = FrameLabel(_currentFrameIndex, frame);
            frame.IsEmptySlot = false;
            RefreshAfterFrameChange(labelBefore);
            return;
        }

        if (!TryUpdatePaintedPixel(frame, px, py, selectedColor))
        {
            Redraw();
        }
    }

    private void PushUndo()
    {
        var frame = CurrentFrame();
        if (frame == null)
        {
            return;
        }

        _undoStacks[_currentFrameIndex].Push(frame.Clone());
        _redoStacks[_currentFrameIndex].Clear();
    }

    private void Undo()
    {
        var frame = CurrentFrame();
        if (frame == null || _undoStacks[_currentFrameIndex].Count == 0)
        {
            return;
        }

        var labelBefore = FrameLabel(_currentFrameIndex, frame);
        _redoStacks[_currentFrameIndex].Push(frame.Clone());
        frame.CopyFrom(_undoStacks[_currentFrameIndex].Pop());
        RefreshAfterFrameChange(labelBefore);
    }

    private void Redo()
    {
        var frame = CurrentFrame();
        if (frame == null || _redoStacks[_currentFrameIndex].Count == 0)
        {
            return;
        }

        var labelBefore = FrameLabel(_currentFrameIndex, frame);
        _undoStacks[_currentFrameIndex].Push(frame.Clone());
        frame.CopyFrom(_redoStacks[_currentFrameIndex].Pop());
        RefreshAfterFrameChange(labelBefore);
    }

    private void StepFrame(int delta)
    {
        if (_document == null)
        {
            return;
        }

        var next = _currentFrameIndex + delta;
        if (next < 0 || next >= _document.Frames.Count)
        {
            return;
        }

        SelectFrameInStrip(next);
        _frameList.SelectedItem = _frameList.Items[next];
        Redraw();
    }

    private void SetZoom(int zoom)
    {
        var clampedZoom = Math.Max((int)_zoomNumeric.Minimum, Math.Min((int)_zoomNumeric.Maximum, zoom));
        if (_zoomNumeric.Value != clampedZoom)
        {
            _zoomNumeric.Value = clampedZoom;
        }
    }

    private IndexedFrame? CurrentFrame()
    {
        if (_document == null || _currentFrameIndex < 0 || _currentFrameIndex >= _document.Frames.Count)
        {
            return null;
        }

        return _document.Frames[_currentFrameIndex];
    }

    private void Redraw()
    {
        var frame = CurrentFrame();
        if (_document == null || frame == null)
        {
            return;
        }

        var bmp = RenderFrameBitmap(frame, _zoom, _showGridCheckBox.Checked);
        var native = RenderFrameBitmap(frame, 1, false);

        _canvas.Image?.Dispose();
        _canvas.Image = bmp;
        _canvas.Width = bmp.Width;
        _canvas.Height = bmp.Height;
        _nativePreview.Image?.Dispose();
        _nativePreview.Image = native;
        _nativePreview.Width = native.Width;
        _nativePreview.Height = native.Height;
        _statusLabel.Text = $"{Path.GetFileName(_document.SourcePath)} | {_document.Kind.ToUpperInvariant()} | Frame {_currentFrameIndex + 1}/{_document.Frames.Count} | Zoom {_zoom}x";
    }

    private bool TryUpdatePaintedPixel(IndexedFrame frame, int px, int py, byte colorIndex)
    {
        if (_document == null || _canvas.Image is not Bitmap canvasBitmap || _nativePreview.Image is not Bitmap nativeBitmap)
        {
            return false;
        }

        if (canvasBitmap.Width != frame.Width * _zoom || canvasBitmap.Height != frame.Height * _zoom)
        {
            return false;
        }

        if (nativeBitmap.Width != frame.Width || nativeBitmap.Height != frame.Height)
        {
            return false;
        }

        var color = _document.Palette[colorIndex & 0x0F];
        using (var g = Graphics.FromImage(canvasBitmap))
        using (var brush = new SolidBrush(color))
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.FillRectangle(brush, px * _zoom, py * _zoom, _zoom, _zoom);

            if (_showGridCheckBox.Checked)
            {
                using var pen = new Pen(Color.FromArgb(50, 50, 50));
                var left = px * _zoom;
                var top = py * _zoom;
                var right = left + _zoom;
                var bottom = top + _zoom;
                g.DrawLine(pen, left, top, right, top);
                g.DrawLine(pen, left, top, left, bottom);
                g.DrawLine(pen, right, top, right, bottom);
                g.DrawLine(pen, left, bottom, right, bottom);
            }
        }

        nativeBitmap.SetPixel(px, py, color);
        _canvas.Invalidate(new Rectangle(px * _zoom, py * _zoom, _zoom + 1, _zoom + 1));
        _nativePreview.Invalidate(new Rectangle(px, py, 1, 1));
        return true;
    }

    private Bitmap RenderFrameBitmap(IndexedFrame frame, int scale, bool drawGrid)
    {
        var safeScale = Math.Max(1, scale);
        var bmp = new Bitmap(frame.Width * safeScale, frame.Height * safeScale);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.Clear(Color.Black);
        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var colorIndex = frame.Pixels[(y * frame.Width) + x] & 0x0F;
                using var brush = new SolidBrush(_document!.Palette[colorIndex]);
                g.FillRectangle(brush, x * safeScale, y * safeScale, safeScale, safeScale);
            }
        }

        if (drawGrid)
        {
            using var pen = new Pen(Color.FromArgb(50, 50, 50));
            for (var x = 0; x <= frame.Width; x++)
            {
                g.DrawLine(pen, x * safeScale, 0, x * safeScale, frame.Height * safeScale);
            }

            for (var y = 0; y <= frame.Height; y++)
            {
                g.DrawLine(pen, 0, y * safeScale, frame.Width * safeScale, y * safeScale);
            }
        }

        return bmp;
    }

    private Bitmap RenderFrameThumbnail(IndexedFrame frame, int maxWidth, int maxHeight)
    {
        var source = RenderFrameBitmap(frame, 1, false);
        var thumbnail = new Bitmap(maxWidth, maxHeight);
        using var g = Graphics.FromImage(thumbnail);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.Clear(Color.Black);

        var scale = Math.Min((float)maxWidth / source.Width, (float)maxHeight / source.Height);
        var scaledWidth = Math.Max(1, (int)Math.Floor(source.Width * scale));
        var scaledHeight = Math.Max(1, (int)Math.Floor(source.Height * scale));
        var offsetX = (maxWidth - scaledWidth) / 2;
        var offsetY = (maxHeight - scaledHeight) / 2;
        g.DrawImage(source, new Rectangle(offsetX, offsetY, scaledWidth, scaledHeight));
        source.Dispose();
        return thumbnail;
    }

    private void ApplyStyle()
    {
        BackColor = Color.FromArgb(245, 247, 250);
        ForeColor = Color.FromArgb(33, 37, 41);
    }
}
