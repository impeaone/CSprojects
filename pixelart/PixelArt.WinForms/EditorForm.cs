using PixelArt.Core;

namespace PixelArt.WinForms;

internal sealed partial class EditorForm : Form
{
    private static readonly (ToolKind Tool, string Label, Keys Key)[] Tools =
    [
        (ToolKind.Pencil, "Карандаш", Keys.B), (ToolKind.Eraser, "Ластик", Keys.E),
        (ToolKind.Fill, "Заливка", Keys.F), (ToolKind.Picker, "Пипетка", Keys.I),
        (ToolKind.Line, "Линия", Keys.L), (ToolKind.Rectangle, "Прямоугольник", Keys.R),
        (ToolKind.FilledRectangle, "Закрашенный прямоугольник", Keys.None),
        (ToolKind.Ellipse, "Эллипс / окружность", Keys.O), (ToolKind.FilledEllipse, "Закрашенный эллипс", Keys.None),
        (ToolKind.Grid, "Рисуемая сетка 4×4", Keys.T),
        (ToolKind.Move, "Сдвиг рисунка", Keys.M), (ToolKind.Hand, "Рука", Keys.H)
    ];

    private readonly CanvasView _canvas = new() { Dock = DockStyle.Fill };
    private readonly HistoryManager _history = new();
    private readonly ToolStripLabel _inkLabel = new();
    private readonly ToolStripStatusLabel _sizeLabel = new();
    private readonly ToolStripStatusLabel _toolLabel = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ListBox _swatches = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, AccessibleName = "Цвета палитры" };
    private readonly Label _paletteLabel = new() { Dock = DockStyle.Top, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _addColor = new() { Text = "+", AccessibleName = "Добавить цвет" };
    private readonly Button _editColor = new() { Text = "Изменить" };
    private readonly Button _removeColor = new() { Text = "−", AccessibleName = "Удалить цвет" };
    private readonly ToolTip _tips = new();
    private readonly Dictionary<ToolKind, ToolStripItem> _toolItems = new();
    private readonly List<ToolStripItem> _undoItems = [], _redoItems = [];
    private ToolStripMenuItem _gridItem = null!;
    private ToolStripButton _gridButton = null!;
    private ToolStripDropDownButton _shapes = null!;
    private Palette _palette = PalettePresets.Default.CreatePalette();
    private PixelBuffer? _savedBuffer;
    private Palette? _savedPalette;
    private string _name = "Без названия";
    private string? _path;
    private bool _dirty, _syncingSwatches;
    private PixelBuffer Buffer => _canvas.Buffer;

    public EditorForm(string? initialPath)
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1100, 740);
        MinimumSize = new Size(850, 520);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        var menu = BuildMenu();
        var toolbar = BuildToolbar();
        var status = new StatusStrip();
        status.Items.AddRange([_sizeLabel, _toolLabel]);
        Controls.Add(_canvas);
        Controls.Add(BuildPalettePanel());
        Controls.Add(status);
        Controls.Add(toolbar);
        Controls.Add(menu);
        MainMenuStrip = menu;
        _canvas.Edited += RecordEdit;
        _canvas.ViewChanged += UpdateStatus;
        _canvas.ColorPicked += SelectInk;
        DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths && ConfirmDiscard())
                Guard(() => OpenPath(paths[0]));
        };
        FormClosing += (_, e) => { if (!ConfirmDiscard()) e.Cancel = true; };
        Shown += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(initialPath)) Guard(() => OpenPath(initialPath));
            _canvas.Fit();
            _canvas.Focus();
        };
        SetDocument(Buffer, _palette, _name);
        SelectTool(ToolKind.Pencil);
    }

    private MenuStrip BuildMenu()
    {
        var file = new ToolStripMenuItem("&Файл");
        file.DropDownItems.AddRange([
            Item("Новый холст…", NewCanvas, Keys.Control | Keys.N),
            Item("Открыть / импортировать файл…", BrowseOpen, Keys.Control | Keys.O),
            Item("Импорт из буфера обмена", PasteImage, Keys.Control | Keys.V), new ToolStripSeparator(),
            Item("Сохранить", () => SaveDocument(), Keys.Control | Keys.S),
            Item("Сохранить как…", () => SaveDocument(saveAs: true), Keys.Control | Keys.Shift | Keys.S),
            Item("Экспорт PNG…", ExportPng, Keys.Control | Keys.E), new ToolStripSeparator(), Item("Выход", Close)
        ]);
        var edit = new ToolStripMenuItem("&Правка");
        var undo = Item("Отменить", () => StepHistory(false), Keys.Control | Keys.Z);
        var redo = Item("Повторить", () => StepHistory(true), Keys.Control | Keys.Y);
        _undoItems.Add(undo);
        _redoItems.Add(redo);
        edit.DropDownItems.AddRange([undo, redo, new ToolStripSeparator(),
            Item("Поворот −90°", () => Rotate(false)), Item("Поворот +90°", () => Rotate(true)),
            Item("Сдвинуть влево", () => Shift(-1, 0), Keys.Control | Keys.Left),
            Item("Сдвинуть вправо", () => Shift(1, 0), Keys.Control | Keys.Right),
            Item("Сдвинуть вверх", () => Shift(0, -1), Keys.Control | Keys.Up),
            Item("Сдвинуть вниз", () => Shift(0, 1), Keys.Control | Keys.Down)
        ]);
        var view = new ToolStripMenuItem("&Вид");
        _gridItem = Item("Пиксельная сетка", ToggleGrid);
        _gridItem.ShortcutKeyDisplayString = "G";
        view.DropDownItems.AddRange([_gridItem, Item("Увеличить", () => _canvas.ZoomBy(1.25)),
            Item("Уменьшить", () => _canvas.ZoomBy(0.8)), Item("Вписать в окно", _canvas.Fit, Keys.F4)]);
        var help = new ToolStripMenuItem("&Справка");
        help.DropDownItems.Add(Item("Управление", ShowHelp, Keys.F1));
        var menu = new MenuStrip();
        menu.Items.AddRange([file, edit, view, help]);
        return menu;
    }

    private ToolStrip BuildToolbar()
    {
        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2) };
        _shapes = new ToolStripDropDownButton("Фигуры") { ToolTipText = "Линия, прямоугольник, эллипс и рисуемая сетка" };
        bar.Items.Add(ButtonItem("Новый", "Новый холст (Ctrl+N)", NewCanvas));
        bar.Items.Add(ButtonItem("Открыть", "Открыть или импортировать (Ctrl+O)", BrowseOpen));
        bar.Items.Add(ButtonItem("Сохранить", "Сохранить проект (Ctrl+S)", () => SaveDocument()));
        var undo = ButtonItem("↶", "Отменить (Ctrl+Z)", () => StepHistory(false));
        var redo = ButtonItem("↷", "Повторить (Ctrl+Y)", () => StepHistory(true));
        _undoItems.Add(undo);
        _redoItems.Add(redo);
        bar.Items.AddRange([undo, redo, new ToolStripSeparator()]);
        foreach (var (tool, label, key) in Tools)
        {
            var hint = key == Keys.None ? label : $"{label} ({key})";
            ToolStripItem item;
            if (tool.IsShape())
            {
                var shape = Item(label, () => SelectTool(tool));
                if (key != Keys.None) shape.ShortcutKeyDisplayString = key.ToString();
                _shapes.DropDownItems.Add(shape);
                item = shape;
            }
            else
            {
                if (tool == ToolKind.Move) bar.Items.Add(_shapes);
                item = ButtonItem(tool == ToolKind.Move ? "Сдвиг" : label, hint, () => SelectTool(tool));
                bar.Items.Add(item);
            }
            _toolItems[tool] = item;
        }
        _gridButton = ButtonItem("Сетка", "Сетка отображения (G), не экспортируется", ToggleGrid);
        bar.Items.AddRange([new ToolStripSeparator(), _gridButton,
            ButtonItem("Вписать", "Вписать холст в окно (F4)", _canvas.Fit), _inkLabel]);
        _gridItem.Checked = _gridButton.Checked = _canvas.ShowGrid;
        return bar;
    }

    private Control BuildPalettePanel()
    {
        var panel = new Panel { Dock = DockStyle.Right, Width = 218, Padding = new Padding(10), BackColor = Color.FromArgb(238, 241, 238) };
        var preset = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Пресеты палитры" };
        preset.Items.Add("Выбрать пресет…");
        preset.Items.AddRange(PalettePresets.All.Cast<object>().ToArray());
        preset.SelectedIndex = 0;
        preset.SelectionChangeCommitted += (_, _) =>
        {
            if (preset.SelectedItem is PalettePreset value) ChangePalette(value.CreatePalette(), value.Colors[0]);
            preset.SelectedIndex = 0;
        };
        var actions = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 34, ColumnCount = 3, RowCount = 1 };
        foreach (int percent in new[] { 22, 56, 22 }) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, percent));
        actions.Controls.Add(_addColor, 0, 0);
        actions.Controls.Add(_editColor, 1, 0);
        actions.Controls.Add(_removeColor, 2, 0);
        foreach (Control control in actions.Controls) control.Dock = DockStyle.Fill;
        _addColor.Click += (_, _) => EditColor(add: true);
        _editColor.Click += (_, _) => EditColor(add: false);
        _removeColor.Click += (_, _) => RemoveColor();
        _tips.SetToolTip(_addColor, "Добавить свой цвет (до 256)");
        _tips.SetToolTip(_editColor, "Изменить выбранный цвет; рисунок не перекрашивается");
        _tips.SetToolTip(_removeColor, "Удалить выбранный цвет из палитры");
        _swatches.ItemHeight = Math.Max(22, Font.Height + 7);
        _swatches.DrawItem += DrawSwatch;
        _swatches.DoubleClick += (_, _) => EditColor(add: false);
        _swatches.SelectedIndexChanged += (_, _) =>
        {
            if (!_syncingSwatches && _swatches.SelectedItem is Argb color) SelectInk(color);
        };
        _paletteLabel.Height = Font.Height + 12;
        panel.Controls.Add(_swatches);
        panel.Controls.Add(actions);
        panel.Controls.Add(preset);
        panel.Controls.Add(_paletteLabel);
        return panel;
    }

    private static ToolStripMenuItem Item(string label, Action action, Keys shortcut = Keys.None)
    {
        var item = new ToolStripMenuItem(label) { ShortcutKeys = shortcut };
        item.Click += (_, _) => action();
        return item;
    }

    private static ToolStripButton ButtonItem(string label, string hint, Action action)
    {
        var item = new ToolStripButton(label) { ToolTipText = hint, AccessibleName = hint };
        item.Click += (_, _) => action();
        return item;
    }

    private void SelectTool(ToolKind tool)
    {
        _canvas.CancelGesture();
        _canvas.Tool = tool;
        foreach (var (kind, item) in _toolItems)
        {
            if (item is ToolStripButton button) button.Checked = kind == tool;
            if (item is ToolStripMenuItem menu) menu.Checked = kind == tool;
        }
        _canvas.Cursor = tool == ToolKind.Hand ? Cursors.Hand : tool == ToolKind.Move ? Cursors.SizeAll : Cursors.Cross;
        _canvas.Focus();
        UpdateStatus();
    }

    private void ToggleGrid()
    {
        _canvas.ShowGrid = !_canvas.ShowGrid;
        _gridItem.Checked = _gridButton.Checked = _canvas.ShowGrid;
        _canvas.Invalidate();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var position = _canvas.HoverPixel is { } p ? $"   x: {p.X}  y: {p.Y}" : "";
        _sizeLabel.Text = $"{Buffer.Width} × {Buffer.Height}  |  {_canvas.Zoom * 100:0}%{position}";
        var label = Tools.First(t => t.Tool == _canvas.Tool).Label;
        var hint = _canvas.Tool switch
        {
            ToolKind.Ellipse or ToolKind.FilledEllipse => "Shift: окружность",
            ToolKind.Grid => "ЛКМ: протянуть рамку; линии попадут в PNG",
            ToolKind.Move => "ЛКМ: сдвиг с переносом через край",
            _ => "Колесо: масштаб  •  СКМ: панорама  •  F1: справка"
        };
        _toolLabel.Text = $"  {label}  —  {hint}";
    }

    private void SelectInk(Argb ink)
    {
        _canvas.Ink = ink;
        _syncingSwatches = true;
        _swatches.SelectedIndex = _palette.IndexOf(ink);
        _syncingSwatches = false;
        _inkLabel.Text = ink.IsTransparent ? "Прозрачный" : ink.ToHex();
        _addColor.Enabled = !_palette.IsFull;
        _editColor.Enabled = _swatches.SelectedIndex >= 0;
        _removeColor.Enabled = _editColor.Enabled && _palette.Count > 1;
    }

    private void SetPalette(Palette palette, Argb ink)
    {
        _palette = palette;
        _syncingSwatches = true;
        _swatches.BeginUpdate();
        _swatches.Items.Clear();
        _swatches.Items.AddRange(palette.Colors.Cast<object>().ToArray());
        _swatches.EndUpdate();
        _paletteLabel.Text = $"{palette.Name} · {palette.Count}/{Palette.MaxColors}";
        SelectInk(ink);
    }

    private static void DrawSwatch(object? sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (sender is not ListBox list || e.Index < 0 || list.Items[e.Index] is not Argb color) return;
        var sample = new Rectangle(e.Bounds.X + 5, e.Bounds.Y + 3, 29, e.Bounds.Height - 6);
        using var brush = new SolidBrush(Color.FromArgb(unchecked((int)color.Value)));
        e.Graphics.FillRectangle(Brushes.White, sample);
        e.Graphics.FillRectangle(brush, sample);
        e.Graphics.DrawRectangle(Pens.Gray, sample);
        var caption = new Rectangle(sample.Right + 7, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 48), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, color.ToHex(), e.Font, caption, e.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        e.DrawFocusRectangle();
    }

    private void EditColor(bool add)
    {
        int index = _swatches.SelectedIndex;
        if (add ? _palette.IsFull : index < 0) return;
        var initial = add ? _canvas.Ink : _palette[index];
        using var dialog = new ColorDialog { FullOpen = true, Color = Color.FromArgb(initial.R, initial.G, initial.B) };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var c = dialog.Color;
        var color = new Argb(add ? (byte)255 : initial.A, c.R, c.G, c.B);
        if (!add && color == initial) return;
        if (_palette.Contains(color))
        {
            MessageBox.Show(this, "Этот цвет уже есть в палитре.", "Палитра");
            return;
        }
        var next = _palette.Clone();
        if (add) next.Add(color); else next.SetColor(index, color);
        ChangePalette(next, color);
    }

    private void RemoveColor()
    {
        int index = _swatches.SelectedIndex;
        var next = _palette.Clone();
        if (next.RemoveAt(index)) ChangePalette(next, next[Math.Min(index, next.Count - 1)]);
    }

    private void ChangePalette(Palette next, Argb ink)
    {
        _canvas.CancelGesture();
        if (_palette.Name == next.Name && _palette.Colors.SequenceEqual(next.Colors)) return;
        var old = _palette;
        var oldInk = _canvas.Ink;
        SetPalette(next, ink);
        RecordEdit(new PaletteEdit(() => SetPalette(old, oldInk), () => SetPalette(next, ink)));
    }

    private sealed class PaletteEdit(Action undo, Action redo) : HistoryEntry("Палитра")
    {
        public override int ChangedPixels => 0;
        public override void Undo(PixelBuffer buffer) => undo();
        public override void Redo(PixelBuffer buffer) => redo();
    }

    private void Rotate(bool clockwise) => Transform(clockwise ? "Поворот +90°" : "Поворот −90°", b => ImageOps.Rotate90(b, clockwise));
    private void Shift(int x, int y) => Transform("Сдвиг", b => ImageOps.Shift(b, x, y, wrap: true));

    private void Transform(string title, Action<PixelBuffer> transform)
    {
        _canvas.CancelGesture();
        var before = Buffer.Clone();
        transform(Buffer);
        if (before.Width == Buffer.Width && before.Height == Buffer.Height && before.Pixels.AsSpan().SequenceEqual(Buffer.Pixels)) return;
        _canvas.RefreshImage();
        RecordEdit(StructuralEntry.CreateFromSnapshot(title, before.Width, before.Height, before.Pixels, Buffer));
    }

    private void RecordEdit(HistoryEntry entry)
    {
        _history.Push(entry);
        UpdateDocumentState();
    }

    private void StepHistory(bool redo)
    {
        _canvas.CancelGesture();
        if (redo ? _history.Redo(Buffer) : _history.Undo(Buffer)) _canvas.RefreshImage();
        UpdateDocumentState();
    }

    private void MarkSaved()
    {
        _savedBuffer = Buffer.Clone();
        _savedPalette = _palette.Clone();
        UpdateDocumentState();
    }

    private void UpdateDocumentState()
    {
        _dirty = _savedBuffer is null || _savedBuffer.Width != Buffer.Width || _savedBuffer.Height != Buffer.Height ||
            !_savedBuffer.Pixels.AsSpan().SequenceEqual(Buffer.Pixels) || _savedPalette is null ||
            _savedPalette.Name != _palette.Name || !_savedPalette.Colors.SequenceEqual(_palette.Colors);
        Text = $"{_name}{(_dirty ? " *" : "")} — PixelArt";
        foreach (var item in _undoItems) { item.Enabled = _history.CanUndo; item.ToolTipText = $"Отменить: {_history.UndoTitle} (Ctrl+Z)"; }
        foreach (var item in _redoItems) { item.Enabled = _history.CanRedo; item.ToolTipText = $"Повторить: {_history.RedoTitle} (Ctrl+Y)"; }
        UpdateStatus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _canvas.IsDragging) { _canvas.CancelGesture(); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.Z)) { StepHistory(true); return true; }
        if (keyData == Keys.G) { ToggleGrid(); return true; }
        if (keyData is Keys.Add or Keys.Oemplus) { _canvas.ZoomBy(1.25); return true; }
        if (keyData is Keys.Subtract or Keys.OemMinus) { _canvas.ZoomBy(0.8); return true; }
        foreach (var tool in Tools)
        {
            if (tool.Key != Keys.None && keyData == tool.Key) { SelectTool(tool.Tool); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ShowHelp() => MessageBox.Show(this,
        "ЛКМ: рисование или перетаскивание фигуры. ПКМ: пипетка.\n" +
        "Колесо: масштаб под курсором. СКМ или инструмент «Рука»: панорама.\n" +
        "Shift при рисовании эллипса: окружность. Esc: отмена текущего жеста.\n" +
        "G: экранная сетка (видна при достаточном зуме). T: рисуемая сетка.\n" +
        "Ctrl+стрелки: сдвиг рисунка на пиксель с переносом через край.\n" +
        "F4: вписать холст. +/−: масштаб. Ctrl+Z / Ctrl+Y: отмена / повтор (до 80 действий).\n\n" +
        string.Join("   ", Tools.Where(t => t.Key != Keys.None).Select(t => $"{t.Key}: {t.Label}")),
        "Управление PixelArt", MessageBoxButtons.OK, MessageBoxIcon.Information);

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }
}
