namespace PixelArt.Core;

// Готовый набор цветов (пресет палитры).
public sealed class PalettePreset
{
	public PalettePreset(string id, string title, string description, IReadOnlyList<Argb> colors)
	{
		Id = id;
		Title = title;
		Description = description;
		Colors = colors;
	}

	// Стабильный идентификатор (используется в файле и в UI).
	public string Id { get; }

	// Подпись для кнопки, например "PICO-8".
	public string Title { get; }

	public string Description { get; }

	public IReadOnlyList<Argb> Colors { get; }

	public int Count => Colors.Count;

	// Создать новый экземпляр палитры (копию), чтобы правки UI не портили пресет.
	public Palette CreatePalette() => new(Title, Colors);

	public override string ToString() => $"{Title} ({Count})";
}

// Встроенные палитры на 2, 4, 8, 16, 32 и 256 цветов.
public static class PalettePresets
{
	private static readonly Argb[] Mono2 =
	{
		Parse("#000000"), Parse("#FFFFFF")
	};

	// Классическая палитра Game Boy DMG.
	private static readonly Argb[] GameBoy4 =
	{
		Parse("#0F380F"), Parse("#306230"), Parse("#8BAC0F"), Parse("#9BBC0F")
	};

	// Восемь цветов с приятным «ретро-закатом» (по мотивам палитры Sweetie 16).
	private static readonly Argb[] Retro8 =
	{
		Parse("#1A1C2C"), Parse("#5D275D"), Parse("#B13E53"), Parse("#EF7D57"),
		Parse("#FFCD75"), Parse("#A7F070"), Parse("#38B764"), Parse("#257179")
	};

	private static readonly Argb[] Pico8 =
	{
		Parse("#000000"), Parse("#1D2B53"), Parse("#7E2553"), Parse("#008751"),
		Parse("#AB5236"), Parse("#5F574F"), Parse("#C2C3C7"), Parse("#FFF1E8"),
		Parse("#FF004D"), Parse("#FFA300"), Parse("#FFEC27"), Parse("#00E436"),
		Parse("#29ADFF"), Parse("#83769C"), Parse("#FF77A8"), Parse("#FFCCAA")
	};

	// DawnBringer 16 — популярная 16-цветная палитра для пиксель-арта.
	private static readonly Argb[] DawnBringer16 =
	{
		Parse("#140C1C"), Parse("#442434"), Parse("#30346D"), Parse("#4E4A4E"),
		Parse("#854C30"), Parse("#346524"), Parse("#D04648"), Parse("#757161"),
		Parse("#597DCE"), Parse("#D27D2C"), Parse("#8595A1"), Parse("#6DAA2C"),
		Parse("#D2AA99"), Parse("#6DC2CA"), Parse("#DAD45E"), Parse("#DEEED6")
	};

	// 16 оттенков серого.
	private static readonly Argb[] Gray16 = BuildGray(16);

	// 32 цвета: расширенный «тёплый» набор (8 оттенков x 4 уровня).
	private static readonly Argb[] Warm32 = BuildWarm32();

	// Все пресеты в порядке отображения.
	public static IReadOnlyList<PalettePreset> All { get; } = new List<PalettePreset>
	{
		new("mono2", "2 цвета", "Чёрный и белый", Mono2),
		new("gameboy4", "Game Boy", "4 оттенка зелёного", GameBoy4),
		new("retro8", "Ретро 8", "Восемь насыщенных цветов", Retro8),
		new("pico8", "PICO-8", "16 цветов, классика пиксель-арта", Pico8),
		new("db16", "DB16", "DawnBringer 16", DawnBringer16),
		new("gray16", "Серый 16", "16 оттенков серого", Gray16),
		new("warm32", "Тёплый 32", "32 цвета с плавными переходами", Warm32),
		new("web256", "256 цветов", "Палитра Web Safe (6x6x6 + серый)", BuildWeb256())
	};

	public static PalettePreset Default => ById("pico8");

	public static PalettePreset ById(string id) =>
		All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Default;

	private static Argb Parse(string hex) => Argb.Parse(hex);

	private static Argb[] BuildGray(int count)
	{
		var colors = new Argb[count];
		for (var i = 0; i < count; i++)
		{
			var v = (byte)Math.Round(i * 255.0 / (count - 1));
			colors[i] = Argb.FromRgb(v, v, v);
		}
		return colors;
	}

	private static Argb[] BuildWarm32()
	{
		// 8 базовых оттенков * 4 уровня яркости = 32 цвета.
		var bases = new[]
		{
			Argb.FromRgb(0x2B, 0x1B, 0x1B), Argb.FromRgb(0x8B, 0x2E, 0x2E),
			Argb.FromRgb(0xE0, 0x7A, 0x3C), Argb.FromRgb(0xF5, 0xC5, 0x6A),
			Argb.FromRgb(0x8F, 0x9A, 0x4A), Argb.FromRgb(0x3E, 0x7C, 0x5C),
			Argb.FromRgb(0x2F, 0x4E, 0x7A), Argb.FromRgb(0xE8, 0xE0, 0xC8)
		};

		var colors = new List<Argb>(32);
		foreach (var b in bases)
		{
			colors.Add(b.Blend(Argb.Black, 0.30));
			colors.Add(b);
			colors.Add(b.Blend(Argb.White, 0.25));
			colors.Add(b.Blend(Argb.White, 0.55));
		}
		return colors.Distinct().ToArray();
	}

	// Классическая «безопасная» палитра: куб 6x6x6 (216) + 40 оттенков серого = 256.
	private static Argb[] BuildWeb256()
	{
		var colors = new List<Argb>(256);

		for (var r = 0; r < 6; r++)
		for (var g = 0; g < 6; g++)
		for (var b = 0; b < 6; b++)
			colors.Add(Argb.FromRgb((byte)(r * 51), (byte)(g * 51), (byte)(b * 51)));

		for (var i = 0; i < 40; i++)
		{
			// 40 оттенков серого, которых нет в кубе (в кубе уже есть 0, 51, 102, 153, 204, 255).
			var value = (byte)Math.Round(i * 255.0 / 39);
			if (value % 51 == 0)
				value = (byte)Math.Min(255, value + 1);

			var gray = Argb.FromRgb(value, value, value);
			if (!colors.Contains(gray))
				colors.Add(gray);
		}

		// Если после исключения дубликатов цветов меньше 256 — добираем оставшиеся оттенки серого.
		for (var v = 1; colors.Count < Palette.MaxColors && v < 256; v++)
		{
			var gray = Argb.FromRgb((byte)v, (byte)v, (byte)v);
			if (!colors.Contains(gray))
				colors.Add(gray);
		}

		return colors.Take(Palette.MaxColors).ToArray();
	}
}
