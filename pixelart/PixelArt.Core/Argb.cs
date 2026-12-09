namespace PixelArt.Core;

// Цвет пикселя в упакованном виде 0xAARRGGBB (как в GDI+).
// Alpha = 0 — полностью прозрачный пиксель (им обозначается «пустота»).
//
// Отдельный тип нужен, чтобы ядро редактора не зависело от System.Drawing.Color
// и чтобы цвет можно было без потерь записывать в файл как "#RRGGBB" / "#AARRGGBB".
public readonly struct Argb : IEquatable<Argb>
{
	// Упакованное значение 0xAARRGGBB.
	public uint Value { get; }

	public Argb(uint value) => Value = value;

	public Argb(byte a, byte r, byte g, byte b)
		=> Value = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;

	public byte A => (byte)(Value >> 24);
	public byte R => (byte)(Value >> 16);
	public byte G => (byte)(Value >> 8);
	public byte B => (byte)Value;

	public static readonly Argb Transparent = new(0x00000000);
	public static readonly Argb Black = new(0xFF000000);
	public static readonly Argb White = new(0xFFFFFFFF);

	public bool IsTransparent => A == 0;

	// Непрозрачный цвет из компонент R,G,B.
	public static Argb FromRgb(byte r, byte g, byte b) => new(255, r, g, b);

	public Argb WithAlpha(byte alpha) => new(alpha, R, G, B);

	// Разбор строки: "#RGB", "#RGBA", "#RRGGBB", "#AARRGGBB", "#RRGGBBAA".
	// Знак '#' необязателен. Пробелы по краям игнорируются.
	public static Argb Parse(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
			throw new FormatException("Пустая строка цвета.");

		var s = text.Trim();
		if (s.StartsWith('#')) s = s[1..];
		if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];

		if (s.Length is 3 or 4)
		{
			// Короткая запись: каждый символ дублируется: F0A -> FF00AA
			var expanded = new char[s.Length * 2];
			for (var i = 0; i < s.Length; i++)
			{
				expanded[i * 2] = s[i];
				expanded[i * 2 + 1] = s[i];
			}
			s = new string(expanded);
		}

		if (!uint.TryParse(s, System.Globalization.NumberStyles.HexNumber,
				System.Globalization.CultureInfo.InvariantCulture, out var raw))
			throw new FormatException($"Не удалось разобрать цвет '{text}'.");

		return s.Length switch
		{
			6 => new Argb(0xFF000000u | raw),   // RRGGBB
			8 => new Argb(raw),                 // AARRGGBB
			_ => throw new FormatException($"Цвет '{text}' должен содержать 3, 4, 6 или 8 hex-цифр.")
		};
	}

	public static bool TryParse(string? text, out Argb color)
	{
		try
		{
			color = Parse(text ?? string.Empty);
			return true;
		}
		catch (FormatException)
		{
			color = Transparent;
			return false;
		}
	}

	// "#RRGGBB", а при наличии прозрачности — "#AARRGGBB".
	public string ToHex() => A == 255
		? $"#{R:X2}{G:X2}{B:X2}"
		: $"#{A:X2}{R:X2}{G:X2}{B:X2}";

	// Всегда "#AARRGGBB".
	public string ToHexWithAlpha() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";

	public override string ToString() => ToHex();

	public bool Equals(Argb other) => Value == other.Value;
	public override bool Equals(object? obj) => obj is Argb other && Equals(other);
	public override int GetHashCode() => (int)Value;

	public static bool operator ==(Argb left, Argb right) => left.Value == right.Value;
	public static bool operator !=(Argb left, Argb right) => left.Value != right.Value;

	// «Расстояние» между цветами для подбора ближайшего цвета палитры.
	// Учитываются R/G/B и, с меньшим весом, alpha.
	public int DistanceSquared(Argb other)
	{
		var dr = R - other.R;
		var dg = G - other.G;
		var db = B - other.B;
		var da = A - other.A;
		return dr * dr + dg * dg + db * db + da * da / 4;
	}

	// Линейное смешивание: t = 0 → this, t = 1 → other.
	public Argb Blend(Argb other, double t)
	{
		t = Math.Clamp(t, 0, 1);
		return new Argb(
			(byte)Math.Round(A + (other.A - A) * t),
			(byte)Math.Round(R + (other.R - R) * t),
			(byte)Math.Round(G + (other.G - G) * t),
			(byte)Math.Round(B + (other.B - B) * t));
	}
}
