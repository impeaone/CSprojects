namespace PixelArt.Core;

// Приведение произвольной картинки (фото, скриншот) к палитре ограниченного размера.
// Нужно при импорте: у PNG/JPEG могут быть миллионы цветов, а в пиксель-арте — 2..256.
//
// Алгоритм простой и предсказуемый: считаем частоту каждого цвета, берём
// maxColors самых частых, остальные пиксели заменяем ближайшим
// цветом из этого набора (по расстоянию в RGB).
public static class Quantizer
{
	public sealed class Result
	{
		public Result(RgbaImage image, Palette palette)
		{
			Image = image;
			Palette = palette;
		}

		public RgbaImage Image { get; }

		public Palette Palette { get; }
	}

	public static Result Reduce(RgbaImage image, int maxColors, bool remap = true)
	{
		ArgumentNullException.ThrowIfNull(image);
		maxColors = Math.Clamp(maxColors, 1, Palette.MaxColors);

		var counts = new Dictionary<Argb, int>(Math.Min(image.Pixels.Length, 4096));
		foreach (var pixel in image.Pixels)
		{
			if (pixel.IsTransparent)
				continue;
			counts[pixel] = counts.GetValueOrDefault(pixel) + 1;
		}

		var mostUsed = counts
			.OrderByDescending(pair => pair.Value)
			.ThenByDescending(pair => pair.Key.Value)
			.Select(pair => pair.Key)
			.Take(maxColors)
			.ToList();

		if (mostUsed.Count == 0)
			mostUsed.Add(Argb.Black);

		var palette = new Palette("Импорт", mostUsed);

		if (!remap)
			return new Result(image, palette);

		var remapped = new Argb[image.Pixels.Length];
		var cache = new Dictionary<Argb, Argb>();

		for (var i = 0; i < remapped.Length; i++)
		{
			var pixel = image.Pixels[i];
			if (pixel.IsTransparent)
			{
				remapped[i] = Argb.Transparent;
				continue;
			}

			if (palette.Contains(pixel))
			{
				remapped[i] = pixel;
				continue;
			}

			if (!cache.TryGetValue(pixel, out var nearest))
			{
				nearest = palette.Nearest(pixel);
				cache[pixel] = nearest;
			}

			remapped[i] = nearest;
		}

		return new Result(new RgbaImage(image.Width, image.Height, remapped), palette);
	}
}
