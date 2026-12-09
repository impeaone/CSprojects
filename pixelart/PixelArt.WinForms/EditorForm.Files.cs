using System.Runtime.InteropServices;
using PixelArt.Core;

namespace PixelArt.WinForms;

internal sealed partial class EditorForm
{
    private const string ProjectFilter = "Проект PixelArt (*.pxart)|*.pxart";
    private const string RasterFilter = "Изображения (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";

    private void SetDocument(PixelBuffer buffer, Palette palette, string name, string? path = null, bool imported = false)
    {
        _canvas.CancelGesture();
        _history.Clear();
        _canvas.Buffer = buffer;
        _name = name;
        _path = path;
        SetPalette(palette, palette[0]);
        if (imported)
        {
            _savedBuffer = null;
            _savedPalette = null;
            UpdateDocumentState();
        }
        else MarkSaved();
        _canvas.RefreshImage(fit: true);
        _canvas.Focus();
    }

    private void NewCanvas()
    {
        _canvas.CancelGesture();
        using var dialog = new NumberDialog("Новый холст");
        var width = dialog.Add("Ширина (пиксели)", 32, PixelBuffer.MaxSide);
        var height = dialog.Add("Высота (пиксели)", 32, PixelBuffer.MaxSide);
        if (dialog.ShowDialog(this) != DialogResult.OK || !ConfirmDiscard()) return;
        SetDocument(new PixelBuffer((int)width.Value, (int)height.Value), _palette.Clone(), "Без названия");
    }

    private void BrowseOpen()
    {
        _canvas.CancelGesture();
        using var dialog = new OpenFileDialog
        {
            Title = "Открыть или импортировать",
            Filter = "Поддерживаемые файлы|*.pxart;*.txt;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|" + ProjectFilter + "|" + RasterFilter + "|Текст PixelArt (*.txt)|*.txt",
            RestoreDirectory = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK && ConfirmDiscard()) Guard(() => OpenPath(dialog.FileName));
    }

    private void OpenPath(string path)
    {
        path = Path.GetFullPath(path);
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case PxartFormat.Extension:
                var project = PxartFormat.Deserialize(File.ReadAllText(path));
                SetDocument(project.Buffer, project.Palette, project.Name, path);
                break;
            case PixelTextFormat.Extension:
                var text = PixelTextFormat.Deserialize(File.ReadAllText(path));
                SetDocument(text.Buffer, text.Palette, Path.GetFileNameWithoutExtension(path), imported: true);
                break;
            default:
                using (var file = File.OpenRead(path))
                using (var image = Image.FromStream(file, useEmbeddedColorManagement: false, validateImageData: true))
                    AcceptImport(RasterImport.Read(image, Path.GetFileNameWithoutExtension(path)));
                break;
        }
    }

    private void PasteImage()
    {
        _canvas.CancelGesture();
        Guard(() =>
        {
            var content = RasterImport.ReadClipboard();
            if (content is null) MessageBox.Show(this, "В буфере обмена нет изображения.", "Импорт");
            else if (ConfirmDiscard()) AcceptImport(content);
        });
    }

    private void AcceptImport(PixelArtContent content) => SetDocument(content.Buffer, content.Palette, content.Name, imported: true);

    private bool SaveDocument(bool saveAs = false)
    {
        _canvas.CancelGesture();
        var path = _path;
        if (saveAs || path is null)
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Сохранить проект",
                Filter = ProjectFilter, DefaultExt = "pxart", AddExtension = true,
                RestoreDirectory = true, FileName = Path.GetFileName(_path) ?? _name
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            path = Path.ChangeExtension(dialog.FileName, PxartFormat.Extension);
            if (!string.Equals(path, dialog.FileName, StringComparison.OrdinalIgnoreCase) && File.Exists(path) &&
                MessageBox.Show(this, $"Файл {Path.GetFileName(path)} уже существует. Заменить?", "Сохранение",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
        }
        return Guard(() =>
        {
            var name = Path.GetFileNameWithoutExtension(path);
            File.WriteAllText(path, PxartFormat.Serialize(Buffer, _palette, name));
            _path = path;
            _name = name;
            MarkSaved();
        });
    }

    private void ExportPng()
    {
        _canvas.CancelGesture();
        using var settings = new NumberDialog("Экспорт PNG");
        // Limit the output buffer to about 64 MiB while allowing up to 64x on small canvases.
        int max = Math.Min(64, 4096 / Math.Max(Buffer.Width, Buffer.Height));
        var scale = settings.Add("Размер пикселя (сторона, px)", Math.Min(4, max), max);
        var size = settings.AddInfo();
        void UpdateSize() => size.Text = $"Итог: {Buffer.Width * (int)scale.Value} × {Buffer.Height * (int)scale.Value} px";
        scale.ValueChanged += (_, _) => UpdateSize();
        UpdateSize();
        if (settings.ShowDialog(this) != DialogResult.OK) return;
        using var file = new SaveFileDialog
        {
            Title = "Экспорт PNG", Filter = "PNG (*.png)|*.png", DefaultExt = "png", AddExtension = true,
            RestoreDirectory = true, FileName = _name + ".png"
        };
        if (file.ShowDialog(this) == DialogResult.OK)
            Guard(() => File.WriteAllBytes(file.FileName, PngEncoder.Encode(Buffer, (int)scale.Value)));
    }

    private bool ConfirmDiscard()
    {
        _canvas.CancelGesture();
        if (!_dirty) return true;
        return MessageBox.Show(this, $"Сохранить изменения в «{_name}»?", "PixelArt",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question) switch
        {
            DialogResult.Yes => SaveDocument(),
            DialogResult.No => true,
            _ => false
        };
    }

    private bool Guard(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or
                                   ExternalException or NotSupportedException or OutOfMemoryException)
        {
            MessageBox.Show(this, ex is OutOfMemoryException ? "Не удалось декодировать изображение или не хватает памяти." : ex.Message,
                "Не удалось выполнить операцию", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private sealed class NumberDialog : Form
    {
        private readonly TableLayoutPanel _fields = new() { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new Padding(12) };
        private readonly FlowLayoutPanel _buttons = new() { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };

        public NumberDialog(string title)
        {
            Text = title;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel };
            _buttons.Controls.AddRange([cancel, ok]);
            _fields.Controls.Add(_buttons, 0, 0);
            _fields.SetColumnSpan(_buttons, 2);
            Controls.Add(_fields);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        public NumericUpDown Add(string title, int value, int max)
        {
            int row = _fields.GetRow(_buttons);
            _fields.SetRow(_buttons, row + 1);
            var label = new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.Left };
            var input = new NumericUpDown { Minimum = 1, Maximum = max, Value = value, Width = 75, AccessibleName = title };
            _fields.Controls.Add(label, 0, row);
            _fields.Controls.Add(input, 1, row);
            if (row == 0) ActiveControl = input;
            return input;
        }

        public Label AddInfo()
        {
            int row = _fields.GetRow(_buttons);
            _fields.SetRow(_buttons, row + 1);
            var label = new Label { AutoSize = true, Margin = new Padding(3, 5, 3, 5) };
            _fields.Controls.Add(label, 0, row);
            _fields.SetColumnSpan(label, 2);
            return label;
        }
    }
}
