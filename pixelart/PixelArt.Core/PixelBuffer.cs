namespace PixelArt.Core;

// Растровый холст: прямоугольная сетка цветов Argb.
// Пиксели лежат в одномерном массиве построчно: индекс = y * Width + x.
public sealed class PixelBuffer
{
	// Максимальная сторона холста (требование: не больше 256x256).
	public const int MaxSide = 256;

	// Минимальная сторона холста.
	public const int MinSide = 1;

	private Argb[] _pixels;

	public PixelBuffer(int width, int height, Argb fill = default)
	{
		ValidateSize(width, height);
		Width = width;
		Height = height;
		_pixels = new Argb[width * height];
		if (fill != Argb.Transparent)
			Array.Fill(_pixels, fill);
	}

	public int Width { get; private set; }
	public int Height { get; private set; }
	public int PixelCount => _pixels.Length;

	// Прямой доступ к массиву пикселей (нужен алгоритмам и кодировщикам).
	public Argb[] Pixels => _pixels;

	public static void ValidateSize(int width, int height)
	{
		if (width is < MinSide or > MaxSide)
			throw new ArgumentOutOfRangeException(nameof(width), width,
				$"Ширина должна быть от {MinSide} до {MaxSide}.");
		if (height is < MinSide or > MaxSide)
			throw new ArgumentOutOfRangeException(nameof(height), height,
				$"Высота должна быть от {MinSide} до {MaxSide}.");
	}

	public bool InBounds(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height;

	public int IndexOf(int x, int y) => y * Width + x;

	public Argb this[int index]
	{
		get => _pixels[index];
		set => _pixels[index] = value;
	}

	// Цвет пикселя. Вне границ возвращает прозрачный цвет.
	public Argb Get(int x, int y) => InBounds(x, y) ? _pixels[y * Width + x] : Argb.Transparent;

	// Установка пикселя. Вне границ — молча игнорируется (удобно для фигур).
	public void Set(int x, int y, Argb color)
	{
		if (InBounds(x, y))
			_pixels[y * Width + x] = color;
	}

	// Копия массива пикселей (для истории изменений и отката).
	public Argb[] ToArray() => (Argb[])_pixels.Clone();

	// Загрузить пиксели того же размера.
	public void LoadSameSize(Argb[] pixels)
	{
		if (pixels.Length != _pixels.Length)
			throw new ArgumentException("Размер массива пикселей не совпадает с размером холста.", nameof(pixels));
		Array.Copy(pixels, _pixels, pixels.Length);
	}

	// Заменить и размер, и содержимое (поворот, изменение размера, откат).
	public void Replace(int width, int height, Argb[] pixels)
	{
		ValidateSize(width, height);
		if (pixels.Length != width * height)
			throw new ArgumentException("Размер массива пикселей не совпадает с новым размером холста.", nameof(pixels));

		Width = width;
		Height = height;
		_pixels = pixels;
	}

	public void Fill(Argb color) => Array.Fill(_pixels, color);

	public void Clear() => Fill(Argb.Transparent);

	public PixelBuffer Clone()
	{
		var copy = new PixelBuffer(Width, Height) { _pixels = (Argb[])_pixels.Clone() };
		return copy;
	}

	public SizeD Size => new(Width, Height);

	// Сколько непрозрачных пикселей (полезно для статистики).
	public int CountOpaque()
	{
		var count = 0;
		foreach (var p in _pixels)
			if (p.A != 0) count++;
		return count;
	}

	public override string ToString() => $"{Width}x{Height}, пикселей: {PixelCount}";
}
