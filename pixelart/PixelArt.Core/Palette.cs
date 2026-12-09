namespace PixelArt.Core;

// Палитра — упорядоченный набор цветов, доступных художнику.
// Пиксели хранят сам цвет (а не индекс), поэтому изменение палитры
// не перекрашивает уже нарисованное — для этого есть отдельная операция
// MapToPalette.
public sealed class Palette
{
	// Максимум цветов в палитре (как в 256-цветном режиме).
	public const int MaxColors = 256;

	private readonly List<Argb> _colors;

	public Palette(string name, IEnumerable<Argb> colors)
	{
		Name = name;
		_colors = colors.Distinct().Take(MaxColors).ToList();
		if (_colors.Count == 0)
			_colors.Add(Argb.Black);
	}

	public string Name { get; set; }

	public IReadOnlyList<Argb> Colors => _colors;

	public int Count => _colors.Count;

	public Argb this[int index] => _colors[index];

	public bool IsFull => _colors.Count >= MaxColors;

	public void SetColor(int index, Argb color)
	{
		if ((uint)index >= (uint)_colors.Count)
			throw new ArgumentOutOfRangeException(nameof(index));
		_colors[index] = color;
	}

	public void Add(Argb color)
	{
		if (!_colors.Contains(color) && _colors.Count < MaxColors)
			_colors.Add(color);
	}

	// Удалить цвет по индексу. Последний цвет удалить нельзя.
	public bool RemoveAt(int index)
	{
		if (_colors.Count <= 1 || (uint)index >= (uint)_colors.Count)
			return false;
		_colors.RemoveAt(index);
		return true;
	}

	public int IndexOf(Argb color) => _colors.IndexOf(color);

	public bool Contains(Argb color) => _colors.Contains(color);

	// Ближайший цвет палитры (используется квантованием и «привести рисунок к палитре»).
	public Argb Nearest(Argb color)
	{
		if (color.IsTransparent)
			return Argb.Transparent;

		var best = _colors[0];
		var bestDistance = int.MaxValue;

		foreach (var candidate in _colors)
		{
			if (candidate == color)
				return candidate;

			var distance = color.DistanceSquared(candidate);
			if (distance >= bestDistance)
				continue;

			bestDistance = distance;
			best = candidate;
		}

		return best;
	}

	public Palette Clone() => new(Name, _colors);

	public override string ToString() => $"{Name} ({Count} цветов)";
}
