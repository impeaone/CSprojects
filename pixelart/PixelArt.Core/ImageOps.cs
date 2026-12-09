namespace PixelArt.Core;

// Операции над изображением целиком: повороты, отражения, сдвиг, изменение размера,
// приведение к палитре. Все они меняют сам буфер, поэтому в истории сохраняются
// как StructuralEntry («снимок до» + «снимок после»).
public static class ImageOps
{
	// Поворот на 90°. clockwise = true → по часовой стрелке.
	public static void Rotate90(PixelBuffer buffer, bool clockwise)
	{
		var w = buffer.Width;
		var h = buffer.Height;
		var src = buffer.ToArray();
		var dst = new Argb[src.Length];

		var newWidth = h;
		var newHeight = w;

		for (var y = 0; y < h; y++)
		for (var x = 0; x < w; x++)
		{
			int nx, ny;
			if (clockwise)
			{
				// (x, y) → (h - 1 - y, x)
				nx = h - 1 - y;
				ny = x;
			}
			else
			{
				// (x, y) → (y, w - 1 - x)
				nx = y;
				ny = w - 1 - x;
			}

			dst[ny * newWidth + nx] = src[y * w + x];
		}

		buffer.Replace(newWidth, newHeight, dst);
	}

	public static void FlipHorizontal(PixelBuffer buffer)
	{
		var w = buffer.Width;
		var h = buffer.Height;
		var pixels = buffer.Pixels;

		for (var y = 0; y < h; y++)
		{
			var row = y * w;
			for (var x = 0; x < w / 2; x++)
				(pixels[row + x], pixels[row + w - 1 - x]) = (pixels[row + w - 1 - x], pixels[row + x]);
		}
	}

	public static void FlipVertical(PixelBuffer buffer)
	{
		var w = buffer.Width;
		var h = buffer.Height;
		var pixels = buffer.Pixels;

		for (var y = 0; y < h / 2; y++)
		{
			var top = y * w;
			var bottom = (h - 1 - y) * w;
			for (var x = 0; x < w; x++)
				(pixels[top + x], pixels[bottom + x]) = (pixels[bottom + x], pixels[top + x]);
		}
	}

	// Сдвиг содержимого с заворотом (то, что делает инструмент «Сдвиг»).
	public static Argb[] Shift(Argb[] source, int width, int height, int dx, int dy, bool wrap = true)
	{
		dx %= width;
		dy %= height;
		if (dx < 0) dx += width;
		if (dy < 0) dy += height;

		var result = new Argb[source.Length];

		if (dx == 0 && dy == 0)
		{
			Array.Copy(source, result, source.Length);
			return result;
		}

		for (var y = 0; y < height; y++)
		{
			var ny = y + dy;
			if (wrap) ny %= height;

			for (var x = 0; x < width; x++)
			{
				var nx = x + dx;
				if (wrap) nx %= width;

				var value = source[y * width + x];
				if (nx >= 0 && nx < width && ny >= 0 && ny < height)
					result[ny * width + nx] = value;
			}
		}

		return result;
	}

	// Сдвинуть содержимое холста с заворотом.
	public static void Shift(PixelBuffer buffer, int dx, int dy, bool wrap = true)
		=> buffer.LoadSameSize(Shift(buffer.ToArray(), buffer.Width, buffer.Height, dx, dy, wrap));

	// Изменить размер холста.
	// scaleContent = true — содержимое масштабируется (метод ближайшего соседа, без сглаживания);
	// false — содержимое остаётся в левом верхнем углу, лишнее обрезается, новое заполняется прозрачным.
	public static void ResizeCanvas(PixelBuffer buffer, int newWidth, int newHeight, bool scaleContent)
	{
		PixelBuffer.ValidateSize(newWidth, newHeight);

		var oldW = buffer.Width;
		var oldH = buffer.Height;
		var src = buffer.ToArray();
		var dst = new Argb[newWidth * newHeight];

		if (scaleContent)
		{
			for (var y = 0; y < newHeight; y++)
			{
				var sy = (int)((long)y * oldH / newHeight);
				if (sy >= oldH) sy = oldH - 1;
				for (var x = 0; x < newWidth; x++)
				{
					var sx = (int)((long)x * oldW / newWidth);
					if (sx >= oldW) sx = oldW - 1;
					dst[y * newWidth + x] = src[sy * oldW + sx];
				}
			}
		}
		else
		{
			var copyW = Math.Min(oldW, newWidth);
			var copyH = Math.Min(oldH, newHeight);
			for (var y = 0; y < copyH; y++)
				Array.Copy(src, y * oldW, dst, y * newWidth, copyW);
		}

		buffer.Replace(newWidth, newHeight, dst);
	}

	// Заменить каждый цвет ближайшим цветом палитры.
	public static int MapToPalette(PixelBuffer buffer, Palette palette)
	{
		var changed = 0;
		var pixels = buffer.Pixels;

		for (var i = 0; i < pixels.Length; i++)
		{
			var original = pixels[i];
			if (original.IsTransparent)
				continue;

			var mapped = palette.Nearest(original);
			if (mapped == original)
				continue;

			pixels[i] = mapped;
			changed++;
		}

		return changed;
	}

	// Привести произвольную картинку к размеру холста «вписыванием»
	// (сохраняя пропорции, с прозрачными полями) — используется при импорте.
	public static Argb[] FitToCanvas(Argb[] source, int sourceWidth, int sourceHeight, int targetWidth, int targetHeight, Argb background)
	{
		var result = new Argb[targetWidth * targetHeight];
		if (background != Argb.Transparent)
			Array.Fill(result, background);

		var scale = Math.Min((double)targetWidth / sourceWidth, (double)targetHeight / sourceHeight);
		var drawW = Math.Max(1, (int)Math.Round(sourceWidth * scale));
		var drawH = Math.Max(1, (int)Math.Round(sourceHeight * scale));
		var offsetX = (targetWidth - drawW) / 2;
		var offsetY = (targetHeight - drawH) / 2;

		for (var y = 0; y < drawH; y++)
		{
			var sy = Math.Min(sourceHeight - 1, (int)((long)y * sourceHeight / drawH));
			var ty = y + offsetY;
			if (ty < 0 || ty >= targetHeight) continue;

			for (var x = 0; x < drawW; x++)
			{
				var sx = Math.Min(sourceWidth - 1, (int)((long)x * sourceWidth / drawW));
				var tx = x + offsetX;
				if (tx < 0 || tx >= targetWidth) continue;

				result[ty * targetWidth + tx] = source[sy * sourceWidth + sx];
			}
		}

		return result;
	}

	// Растянуть произвольную картинку на весь холст (без сохранения пропорций).
	public static Argb[] StretchToCanvas(Argb[] source, int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
	{
		var result = new Argb[targetWidth * targetHeight];

		for (var y = 0; y < targetHeight; y++)
		{
			var sy = Math.Min(sourceHeight - 1, (int)((long)y * sourceHeight / targetHeight));
			for (var x = 0; x < targetWidth; x++)
			{
				var sx = Math.Min(sourceWidth - 1, (int)((long)x * sourceWidth / targetWidth));
				result[y * targetWidth + x] = source[sy * sourceWidth + sx];
			}
		}

		return result;
	}
}
