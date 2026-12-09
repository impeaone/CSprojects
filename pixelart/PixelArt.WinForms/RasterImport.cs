using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using PixelArt.Core;

namespace PixelArt.WinForms;

internal static class RasterImport
{
    public static PixelArtContent Read(Image image, string name)
    {
        double factor = Math.Min(1, (double)PixelBuffer.MaxSide / Math.Max(image.Width, image.Height));
        int width = Math.Max(1, (int)Math.Round(image.Width * factor));
        int height = Math.Max(1, (int)Math.Round(image.Height * factor));
        var buffer = new PixelBuffer(width, height);
        if (image is Bitmap bitmap && width == image.Width && height == image.Height)
            CopyPixels(bitmap, buffer);
        else
        {
            using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(scaled))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.DrawImage(image, new Rectangle(0, 0, width, height), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
            }
            CopyPixels(scaled, buffer);
        }
        var palette = Quantizer.Reduce(new RgbaImage(width, height, buffer.Pixels), Palette.MaxColors, remap: false).Palette;
        return new PixelArtContent(buffer, palette, name);
    }

    private static void CopyPixels(Bitmap image, PixelBuffer buffer)
    {
        for (int y = 0; y < buffer.Height; y++)
        for (int x = 0; x < buffer.Width; x++)
        {
            var color = image.GetPixel(x, y);
            buffer.Set(x, y, color.A == 0 ? Argb.Transparent : new Argb(unchecked((uint)color.ToArgb())));
        }
    }

    public static PixelArtContent? ReadClipboard()
    {
        var data = Clipboard.GetDataObject();
        // Some Windows applications publish PNG alongside a bitmap that has lost its alpha channel.
        using var png = data?.GetData("PNG", autoConvert: false) switch
        {
            Stream stream => stream,
            byte[] bytes => new MemoryStream(bytes, writable: false),
            _ => null
        };
        if (png is not null)
        {
            if (png.CanSeek) png.Position = 0;
            using var image = Image.FromStream(png);
            return Read(image, "Из буфера обмена");
        }
        using var bitmap = Clipboard.GetImage();
        return bitmap is null ? null : Read(bitmap, "Из буфера обмена");
    }
}
