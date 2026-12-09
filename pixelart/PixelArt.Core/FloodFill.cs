namespace PixelArt.Core;

// Заливка замкнутой области одним цветом (scanline flood fill).
// Сложность O(площадь заливки), стек ограничен высотой области, а не числом пикселей —
// поэтому заливка 256x256 не переполняет стек.
public static class FloodFill
{
	// Залить область вокруг (x, y) цветом color.
	// Каждый закрашиваемый пиксель передаётся в paint — вызывающий код
	// сам решает, как его записать (обычно через EditTransaction, чтобы работал откат).
	//
	// Возвращает: количество закрашенных пикселей.
	public static int Fill(PixelBuffer buffer, int x, int y, Argb color, Action<int, int> paint)
	{
		if (!buffer.InBounds(x, y))
			return 0;

		var target = buffer.Get(x, y);
		if (target == color)
			return 0;

		var width = buffer.Width;
		var height = buffer.Height;
		var stack = new Stack<PixelPoint>();
		stack.Push(new PixelPoint(x, y));
		var painted = 0;

		while (stack.Count > 0)
		{
			var seed = stack.Pop();
			var sy = seed.Y;

			if (buffer.Get(seed.X, sy) != target)
				continue;

			// Расширяем закрашиваемый отрезок влево и вправо.
			var left = seed.X;
			while (left > 0 && buffer.Get(left - 1, sy) == target)
				left--;

			var right = seed.X;
			while (right < width - 1 && buffer.Get(right + 1, sy) == target)
				right++;

			for (var px = left; px <= right; px++)
			{
				paint(px, sy);
				painted++;
			}

			// Ищем затравочные пиксели в строках выше и ниже.
			ScanRow(sy - 1);
			ScanRow(sy + 1);

			void ScanRow(int row)
			{
				if (row < 0 || row >= height)
					return;

				var inRun = false;
				for (var px = left; px <= right; px++)
				{
					if (buffer.Get(px, row) == target)
					{
						if (!inRun)
						{
							stack.Push(new PixelPoint(px, row));
							inRun = true;
						}
					}
					else
					{
						inRun = false;
					}
				}
			}
		}

		return painted;
	}

	// Заменить один цвет на другой во всём холсте.
	public static int ReplaceColor(PixelBuffer buffer, Argb from, Argb to, Action<int, int> paint)
	{
		if (from == to)
			return 0;

		var count = 0;
		for (var y = 0; y < buffer.Height; y++)
		for (var x = 0; x < buffer.Width; x++)
		{
			if (buffer.Get(x, y) != from)
				continue;
			paint(x, y);
			count++;
		}

		return count;
	}
}
