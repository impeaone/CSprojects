using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using PixelArt.Core;

namespace PixelArt.WinForms;

internal sealed class CanvasView : Control
{
    private readonly ViewPort _view = new();
    private Bitmap? _bitmap;
    private int[] _bitmapPixels = [];
    private bool _refreshBitmap = true;
    private EditTransaction? _stroke;
    private ToolKind? _dragTool;
    private MouseButtons _dragButton;
    private PixelPoint _start, _end;
    private Point _lastMouse;
    private Argb _dragColor;
    private PixelBuffer? _preview;
    private Argb[]? _moveOrigin;
    private int _imageWidth, _imageHeight;

    public CanvasView()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(36, 44, 49);
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleName = "Холст редактора";
    }

    public PixelBuffer Buffer { get; set; } = new(32, 32);
    public ToolKind Tool { get; set; }
    public Argb Ink { get; set; } = Argb.Black;
    public bool ShowGrid { get; set; } = true;
    public bool IsDragging => _dragTool.HasValue;
    public PixelPoint? HoverPixel { get; private set; }
    public double Zoom => _view.Zoom;
    public event Action<HistoryEntry>? Edited;
    public event Action<Argb>? ColorPicked;
    public event Action? ViewChanged;

    public void RefreshImage(bool fit = false)
    {
        if (fit || _imageWidth != Buffer.Width || _imageHeight != Buffer.Height)
        {
            _imageWidth = Buffer.Width;
            _imageHeight = Buffer.Height;
            Fit();
        }
        InvalidateImage();
    }

    public void Fit()
    {
        _view.Fit(Buffer.Width, Buffer.Height, ClientSize.Width, ClientSize.Height, 24);
        ViewChanged?.Invoke();
        Invalidate();
    }

    public void ZoomBy(double factor) => ZoomAt(factor, ClientSize.Width / 2, ClientSize.Height / 2);

    private void ZoomAt(double factor, int x, int y)
    {
        if (IsDragging) return;
        _view.ZoomAt(factor, x, y);
        ClampView();
        TrackMouse(PointToClient(MousePosition));
        Invalidate();
    }

    private void ClampView() => _view.ClampToView(Buffer.Width, Buffer.Height, ClientSize.Width, ClientSize.Height);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_view.IsFitToWindow) Fit(); else ClampView();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var image = _preview ?? Buffer;
        if (_refreshBitmap) UpdateBitmap(image);
        var bounds = new RectangleF((float)_view.OffsetX, (float)_view.OffsetY,
            (float)(Buffer.Width * Zoom), (float)(Buffer.Height * Zoom));
        var g = e.Graphics;
        using var checker = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.FromArgb(202, 205, 206), Color.FromArgb(233, 235, 235));
        g.FillRectangle(checker, bounds);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_bitmap!, bounds, new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel);
        g.PixelOffsetMode = PixelOffsetMode.Default;
        if (ShowGrid && Zoom >= 4)
        {
            using var grid = new Pen(Color.FromArgb(85, 95, 97, 99));
            for (int x = 1; x < Buffer.Width; x++)
            {
                float sx = bounds.Left + (float)(x * Zoom);
                g.DrawLine(grid, sx, bounds.Top, sx, bounds.Bottom);
            }
            for (int y = 1; y < Buffer.Height; y++)
            {
                float sy = bounds.Top + (float)(y * Zoom);
                g.DrawLine(grid, bounds.Left, sy, bounds.Right, sy);
            }
        }
        using var edge = new Pen(Color.FromArgb(118, 131, 135));
        g.DrawRectangle(edge, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    private void UpdateBitmap(PixelBuffer image)
    {
        if (_bitmap?.Width != image.Width || _bitmap.Height != image.Height)
        {
            _bitmap?.Dispose();
            _bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
            _bitmapPixels = new int[image.PixelCount];
        }
        var pixels = image.Pixels;
        for (int i = 0; i < pixels.Length; i++) _bitmapPixels[i] = unchecked((int)pixels[i].Value);
        var data = _bitmap.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < image.Height; y++)
                Marshal.Copy(_bitmapPixels, y * image.Width, data.Scan0 + y * data.Stride, image.Width);
        }
        finally { _bitmap.UnlockBits(data); }
        _refreshBitmap = false;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (IsDragging) return;
        Focus();
        var p = _view.ScreenToPixel(e.X, e.Y);
        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && Tool == ToolKind.Hand))
        {
            BeginDrag(ToolKind.Hand, e, p);
            return;
        }
        if (!Buffer.InBounds(p.X, p.Y)) return;
        if (e.Button == MouseButtons.Right || (e.Button == MouseButtons.Left && Tool == ToolKind.Picker))
        {
            ColorPicked?.Invoke(Buffer.Get(p.X, p.Y));
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (Tool == ToolKind.Fill)
        {
            var fill = new EditTransaction(Buffer);
            FloodFill.Fill(Buffer, p.X, p.Y, Ink, (x, y) => fill.Paint(x, y, Ink));
            Publish(fill.Commit("Заливка"));
            return;
        }
        BeginDrag(Tool, e, p);
        _dragColor = Tool == ToolKind.Eraser ? Argb.Transparent : Ink;
        if (Tool is ToolKind.Pencil or ToolKind.Eraser)
        {
            _stroke = new EditTransaction(Buffer);
            _stroke.Paint(p.X, p.Y, _dragColor);
        }
        else if (Tool == ToolKind.Move) _moveOrigin = Buffer.ToArray();
        else UpdatePreview(Tool, p);
        InvalidateImage();
    }

    private void BeginDrag(ToolKind tool, MouseEventArgs e, PixelPoint p)
    {
        _dragTool = tool;
        _dragButton = e.Button;
        _start = _end = p;
        _lastMouse = e.Location;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateDrag(e.Location);
        TrackMouse(e.Location);
    }

    private void UpdateDrag(Point location)
    {
        if (_dragTool is not { } tool) return;
        if (tool == ToolKind.Hand)
        {
            _view.Pan(location.X - _lastMouse.X, location.Y - _lastMouse.Y);
            ClampView();
            _lastMouse = location;
            Invalidate();
            return;
        }
        var raw = _view.ScreenToPixel(location.X, location.Y);
        var p = new PixelPoint(Math.Clamp(raw.X, 0, Buffer.Width - 1), Math.Clamp(raw.Y, 0, Buffer.Height - 1));
        if (tool is ToolKind.Ellipse or ToolKind.FilledEllipse && ModifierKeys.HasFlag(Keys.Shift))
        {
            int dx = p.X - _start.X, dy = p.Y - _start.Y;
            int side = Math.Min(Math.Abs(dx), Math.Abs(dy));
            p = new PixelPoint(_start.X + Math.Sign(dx) * side, _start.Y + Math.Sign(dy) * side);
        }
        if (p == _end) return;
        if (_stroke is not null)
        {
            foreach (var point in ShapeRasterizer.Line(_end, p)) _stroke.Paint(point.X, point.Y, _dragColor);
        }
        else UpdatePreview(tool, p);
        _end = p;
        InvalidateImage();
    }

    private void UpdatePreview(ToolKind tool, PixelPoint end)
    {
        if (tool == ToolKind.Move)
        {
            _preview ??= new PixelBuffer(Buffer.Width, Buffer.Height);
            _preview.Replace(Buffer.Width, Buffer.Height, ImageOps.Shift(_moveOrigin!, Buffer.Width, Buffer.Height,
                end.X - _start.X, end.Y - _start.Y, wrap: true));
        }
        else if (tool.IsShape())
        {
            _preview = Buffer.Clone();
            foreach (var p in ShapeRasterizer.Rasterize(tool.ToShapeKind(), _start, end))
                _preview.Set(p.X, p.Y, _dragColor);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragTool is not { } tool || e.Button != _dragButton) return;
        UpdateDrag(e.Location);
        HistoryEntry? entry = null;
        if (_stroke is not null) entry = _stroke.Commit(tool == ToolKind.Eraser ? "Ластик" : "Карандаш");
        else if (tool == ToolKind.Move && _preview is not null && !Buffer.Pixels.AsSpan().SequenceEqual(_preview.Pixels))
        {
            Buffer.LoadSameSize(_preview.ToArray());
            entry = StructuralEntry.CreateFromSnapshot("Сдвиг", Buffer.Width, Buffer.Height, _moveOrigin!, Buffer);
        }
        else if (tool.IsShape() && _preview is not null)
        {
            var tx = new EditTransaction(Buffer);
            foreach (var p in ShapeRasterizer.Rasterize(tool.ToShapeKind(), _start, _end)) tx.Paint(p.X, p.Y, _dragColor);
            entry = tx.Commit("Фигура");
        }
        ResetDrag();
        Publish(entry);
        TrackMouse(e.Location);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) CancelGesture();
    }

    public void CancelGesture()
    {
        if (!IsDragging) return;
        _stroke?.Commit("Отмена жеста")?.Undo(Buffer);
        ResetDrag();
        InvalidateImage();
    }

    private void ResetDrag()
    {
        _dragTool = null;
        _stroke = null;
        _moveOrigin = null;
        _preview = null;
        Capture = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        HoverPixel = null;
        ViewChanged?.Invoke();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        ZoomAt(Math.Pow(1.25, e.Delta / 120.0), e.X, e.Y);
    }

    private void TrackMouse(Point location)
    {
        var p = _view.ScreenToPixel(location.X, location.Y);
        HoverPixel = ClientRectangle.Contains(location) && Buffer.InBounds(p.X, p.Y) ? p : null;
        ViewChanged?.Invoke();
    }

    private void Publish(HistoryEntry? entry)
    {
        InvalidateImage();
        if (entry is not null) Edited?.Invoke(entry);
    }

    private void InvalidateImage()
    {
        _refreshBitmap = true;
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bitmap?.Dispose();
        base.Dispose(disposing);
    }
}
