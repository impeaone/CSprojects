namespace PixelArt.Core;

// Готовое растровое изображение, полученное из внешнего источника (PNG/JPEG/буфер обмена).
// Используется как промежуточный результат импорта: сначала декодируем, потом вписываем в холст.
public sealed class RgbaImage
{
	public RgbaImage(int width, int height, Argb[] pixels)
	{
		if (width <= 0 || height <= 0)
			throw new ArgumentOutOfRangeException(nameof(width), "Размер изображения должен быть положительным.");
		if (pixels.Length != width * height)
			throw new ArgumentException("Размер массива пикселей не совпадает с размерами изображения.", nameof(pixels));

		Width = width;
		Height = height;
		Pixels = pixels;
	}

	public int Width { get; }

	public int Height { get; }

	public Argb[] Pixels { get; }

	public Argb Get(int x, int y) => Pixels[y * Width + x];

	// Создать из байтов RGBA (4 байта на пиксель).
	public static RgbaImage FromRgbaBytes(byte[] data, int width, int height)
	{
		if (data.Length != width * height * 4)
			throw new ArgumentException("Ожидалось width*height*4 байт RGBA.", nameof(data));

		var pixels = new Argb[width * height];
		for (var i = 0; i < pixels.Length; i++)
		{
			var o = i * 4;
			pixels[i] = new Argb(data[o + 3], data[o], data[o + 1], data[o + 2]);
		}

		return new RgbaImage(width, height, pixels);
	}

	public byte[] ToRgbaBytes()
	{
		var data = new byte[Pixels.Length * 4];
		for (var i = 0; i < Pixels.Length; i++)
		{
			var c = Pixels[i];
			var o = i * 4;
			data[o] = c.R;
			data[o + 1] = c.G;
			data[o + 2] = c.B;
			data[o + 3] = c.A;
		}
		return data;
	}

	// Уменьшить изображение до maxSide по большей стороне (без апскейла),
	// усредняя блоки пикселей — так фотография при импорте выглядит осмысленно.
	public RgbaImage FitWithin(int maxSide, bool average = true)
	{
		var longest = Math.Max(Width, Height);
		if (longest <= maxSide)
			return this;

		var scale = (double)maxSide / longest;
		var newWidth = Math.Max(1, (int)Math.Round(Width * scale));
		var newHeight = Math.Max(1, (int)Math.Round(Height * scale));
		var result = new Argb[newWidth * newHeight];

		for (var y = 0; y < newHeight; y++)
		{
			var sy0 = (int)((long)y * Height / newHeight);
			var sy1 = Math.Max(sy0 + 1, (int)((long)(y + 1) * Height / newHeight));

			for (var x = 0; x < newWidth; x++)
			{
				var sx0 = (int)((long)x * Width / newWidth);
				var sx1 = Math.Max(sx0 + 1, (int)((long)(x + 1) * Width / newWidth));

				if (!average)
				{
					result[y * newWidth + x] = Pixels[sy0 * Width + sx0];
					continue;
				}

				long r = 0, g = 0, b = 0, a = 0, count = 0;
				for (var sy = sy0; sy < sy1; sy++)
				for (var sx = sx0; sx < sx1; sx++)
				{
					var c = Pixels[sy * Width + sx];
					r += c.R; g += c.G; b += c.B; a += c.A;
					count++;
				}

				if (count == 0) count = 1;
				result[y * newWidth + x] = new Argb(
					(byte)(a / count), (byte)(r / count), (byte)(g / count), (byte)(b / count));
			}
		}

		return new RgbaImage(newWidth, newHeight, result);
	}
}
