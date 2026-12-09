namespace PixelArt.Core;

// Какие фигуры умеет рисовать редактор.
public enum ShapeKind
{
	Line,
	Rectangle,
	FilledRectangle,
	Ellipse,
	FilledEllipse,
	Grid
}

// Растеризация фигур в набор пикселей.
// Все алгоритмы работают в координатах холста и не зависят от масштаба экрана.
public static class ShapeRasterizer
{
	public static List<PixelPoint> Rasterize(ShapeKind kind, PixelPoint start, PixelPoint end) => kind switch
	{
		ShapeKind.Line => Line(start, end),
		ShapeKind.Rectangle => Rectangle(start, end, filled: false),
		ShapeKind.FilledRectangle => Rectangle(start, end, filled: true),
		ShapeKind.Ellipse => Ellipse(start, end, filled: false),
		ShapeKind.FilledEllipse => Ellipse(start, end, filled: true),
		ShapeKind.Grid => Grid(start, end),
		_ => new List<PixelPoint>()
	};

	// Рисуемая сетка с шагом в 4 пикселя и замкнутой рамкой.
	public static List<PixelPoint> Grid(PixelPoint a, PixelPoint b)
	{
		var left = Math.Min(a.X, b.X);
		var top = Math.Min(a.Y, b.Y);
		var right = Math.Max(a.X, b.X);
		var bottom = Math.Max(a.Y, b.Y);
		var points = new List<PixelPoint>();
		for (var y = top; y <= bottom; y++)
		for (var x = left; x <= right; x++)
			if (x == right || y == bottom || (x - left) % 4 == 0 || (y - top) % 4 == 0)
				points.Add(new PixelPoint(x, y));
		return points;
	}

	// Отрезок (алгоритм Брезенхема).
	public static List<PixelPoint> Line(PixelPoint a, PixelPoint b)
	{
		var points = new List<PixelPoint>();
		var dx = Math.Abs(b.X - a.X);
		var dy = Math.Abs(b.Y - a.Y);
		var sx = a.X < b.X ? 1 : -1;
		var sy = a.Y < b.Y ? 1 : -1;

		var x = a.X;
		var y = a.Y;
		var error = dx - dy;

		while (true)
		{
			points.Add(new PixelPoint(x, y));
			if (x == b.X && y == b.Y)
				break;

			var e2 = 2 * error;
			if (e2 > -dy)
			{
				error -= dy;
				x += sx;
			}
			if (e2 < dx)
			{
				error += dx;
				y += sy;
			}
		}

		return points;
	}

	// Прямоугольник по двум противоположным углам (контур или заливка).
	public static List<PixelPoint> Rectangle(PixelPoint a, PixelPoint b, bool filled)
	{
		var left = Math.Min(a.X, b.X);
		var right = Math.Max(a.X, b.X);
		var top = Math.Min(a.Y, b.Y);
		var bottom = Math.Max(a.Y, b.Y);

		var points = new List<PixelPoint>();

		if (filled)
		{
			for (var y = top; y <= bottom; y++)
			for (var x = left; x <= right; x++)
				points.Add(new PixelPoint(x, y));
			return points;
		}

		for (var x = left; x <= right; x++)
		{
			points.Add(new PixelPoint(x, top));
			if (bottom != top)
				points.Add(new PixelPoint(x, bottom));
		}

		for (var y = top + 1; y < bottom; y++)
		{
			points.Add(new PixelPoint(left, y));
			if (right != left)
				points.Add(new PixelPoint(right, y));
		}

		return points;
	}

	// Эллипс, вписанный в прямоугольник, заданный двумя точками.
	// Используется целочисленный алгоритм Брезенхема для эллипса (A. Zingl),
	// который корректно работает и для очень маленьких фигур (1x1, 2x3 и т.п.).
	public static List<PixelPoint> Ellipse(PixelPoint a, PixelPoint b, bool filled)
	{
		var x0 = Math.Min(a.X, b.X);
		var x1 = Math.Max(a.X, b.X);
		var y0 = Math.Min(a.Y, b.Y);
		var y1 = Math.Max(a.Y, b.Y);

		var outline = EllipseOutline(x0, y0, x1, y1);
		if (!filled)
			return outline;
		// Заливка: для каждой строки берём минимальный и максимальный X из контура.
		// Эллипс выпуклый, поэтому отрезок между ними полностью принадлежит фигуре.
		var minX = new Dictionary<int, int>();
		var maxX = new Dictionary<int, int>();
		foreach (var p in outline)
		{
			if (minX.TryGetValue(p.Y, out var curMin))
			{
				if (p.X < curMin) minX[p.Y] = p.X;
			}
			else
			{
				minX[p.Y] = p.X;
			}

			if (maxX.TryGetValue(p.Y, out var curMax))
			{
				if (p.X > curMax) maxX[p.Y] = p.X;
			}
			else
			{
				maxX[p.Y] = p.X;
			}
		}

		var result = new List<PixelPoint>();
		for (var y = y0; y <= y1; y++)
		{
			if (!minX.TryGetValue(y, out var left) || !maxX.TryGetValue(y, out var right))
				continue;
			for (var x = left; x <= right; x++)
				result.Add(new PixelPoint(x, y));
		}

		return result;
	}

	private static List<PixelPoint> EllipseOutline(int x0, int y0, int x1, int y1)
	{
		var points = new List<PixelPoint>();

		// Вырожденный случай: ширина или высота 1 — это просто линия.
		if (x0 == x1 || y0 == y1)
		{
			points.AddRange(Rectangle(new PixelPoint(x0, y0), new PixelPoint(x1, y1), filled: true));
			return points;
		}

		var minX = x0;
		var minY = y0;
		var maxX = x1;
		var maxY = y1;
		var seen = new HashSet<long>();

		void Add(int x, int y)
		{
			// Гарантируем, что фигура не выходит за прямоугольник, который нарисовал пользователь.
			if (x < minX || x > maxX || y < minY || y > maxY)
				return;

			var key = ((long)x << 32) ^ (uint)y;
			if (seen.Add(key))
				points.Add(new PixelPoint(x, y));
		}

		var a = Math.Abs(x1 - x0);
		var b = Math.Abs(y1 - y0);
		var b1 = b & 1;
		long dx = 4 * (1 - a) * (long)b * b;
		long dy = 4 * (long)(b1 + 1) * a * a;
		long err = dx + dy + b1 * (long)a * a;
		long e2;

		if (x0 > x1)
		{
			x0 = x1;
			x1 += a;
		}

		if (y0 > y1)
			y0 = y1;

		y0 += (b + 1) / 2;
		y1 = y0 - b1;
		var a8 = 8L * a * a;
		var b8 = 8L * b * b;

		do
		{
			Add(x1, y0);
			Add(x0, y0);
			Add(x0, y1);
			Add(x1, y1);

			e2 = 2 * err;
			if (e2 <= dy)
			{
				y0++;
				y1--;
				err += dy += a8;
			}

			if (e2 >= dx || 2 * err > dy)
			{
				x0++;
				x1--;
				err += dx += b8;
			}
		} while (x0 <= x1);

		// «Хвосты» сверху и снизу для вытянутых эллипсов.
		while (y0 - y1 <= b)
		{
			Add(x0 - 1, y0);
			Add(x1 + 1, y0++);
			Add(x0 - 1, y1);
			Add(x1 + 1, y1--);
		}

		return points;
	}
}

// «Толстая кисть»: раздувает каждый пиксель до квадрата size x size.
public static class BrushStamp
{
	// Развернуть список пикселей с учётом толщины кисти (1..8).
	public static List<PixelPoint> Expand(IReadOnlyList<PixelPoint> points, int size)
	{
		if (size <= 1 || points.Count == 0)
			return new List<PixelPoint>(points);

		var half = (size - 1) / 2;
		var seen = new HashSet<long>(points.Count * size * size);
		var result = new List<PixelPoint>(points.Count * size * size);

		foreach (var p in points)
		{
			for (var dy = 0; dy < size; dy++)
			for (var dx = 0; dx < size; dx++)
			{
				var x = p.X - half + dx;
				var y = p.Y - half + dy;
				var key = ((long)x << 32) ^ (uint)y;
				if (seen.Add(key))
					result.Add(new PixelPoint(x, y));
			}
		}

		return result;
	}
}
