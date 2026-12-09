namespace PixelArt.Core;

// Целочисленная точка в координатах холста (в пикселях рисунка).
public readonly record struct PixelPoint(int X, int Y)
{
	public override string ToString() => $"({X}, {Y})";
}

// Точка в экранных координатах (в DIP — независимых от плотности пикселях).
public readonly record struct PointD(double X, double Y)
{
	public double DistanceTo(PointD other)
	{
		var dx = X - other.X;
		var dy = Y - other.Y;
		return Math.Sqrt(dx * dx + dy * dy);
	}

	public static PointD Midpoint(PointD a, PointD b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
}

// Размер в экранных координатах.
public readonly record struct SizeD(double Width, double Height)
{
	public bool IsEmpty => Width <= 0 || Height <= 0;
}

// Прямоугольник в экранных координатах.
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
	public double Right => X + Width;
	public double Bottom => Y + Height;
}
