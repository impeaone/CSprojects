using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PixelArt.Core;

// Содержимое загруженного документа.
public sealed class PixelArtContent
{
	public PixelArtContent(PixelBuffer buffer, Palette palette, string name)
	{
		Buffer = buffer;
		Palette = palette;
		Name = name;
	}

	public PixelBuffer Buffer { get; }

	public Palette Palette { get; }

	public string Name { get; }
}

// Собственный формат редактора — .pxart (JSON).
//
// Структура файла:
//
// {
// "format": "pixelart-editor",
// "version": 1,
// "name": "Кораблик",
// "width": 32,
// "height": 32,
// "paletteName": "PICO-8",
// "colors": ["#000000", "#1D2B53", "..."],
// "pixels": "&lt;base64: RGBA, по 4 байта на пиксель, построчно&gt;",
// "savedAt": "2026-11-18T12:00:00Z"
// }
//
// Палитра хранится как hex-строки (читаемо и удобно править руками),
// пиксели — как base64, чтобы файл не раздувался в 10 раз.
public static class PxartFormat
{
	public const string FormatId = "pixelart-editor";
	public const string Extension = ".pxart";
	public const string FileFilterName = "Пиксель-арт (*.pxart)";
	public const int CurrentVersion = 1;

	public static readonly JsonSerializerOptions JsonOptions = new()
	{
		WriteIndented = true,
		Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	// Сериализовать холст в JSON.
	public static string Serialize(PixelBuffer buffer, Palette palette, string name)
	{
		ArgumentNullException.ThrowIfNull(buffer);
		ArgumentNullException.ThrowIfNull(palette);

		var dto = new PxartDto
		{
			Format = FormatId,
			Version = CurrentVersion,
			Name = string.IsNullOrWhiteSpace(name) ? "Без названия" : name.Trim(),
			Width = buffer.Width,
			Height = buffer.Height,
			PaletteName = palette.Name,
			Colors = palette.Colors.Select(c => c.ToHexWithAlpha()).ToList(),
			Pixels = EncodePixels(buffer),
			SavedAt = DateTime.UtcNow.ToString("O")
		};

		return JsonSerializer.Serialize(dto, JsonOptions);
	}

	// Разобрать JSON. Бросает FormatException при ошибке.
	public static PixelArtContent Deserialize(string json)
	{
		if (string.IsNullOrWhiteSpace(json))
			throw new FormatException("Файл пуст.");

		PxartDto? dto;
		try
		{
			dto = JsonSerializer.Deserialize<PxartDto>(json, JsonOptions);
		}
		catch (JsonException ex)
		{
			throw new FormatException("Файл не является корректным JSON: " + ex.Message, ex);
		}

		if (dto is null)
			throw new FormatException("Не удалось прочитать документ.");

		if (!string.IsNullOrEmpty(dto.Format) &&
			!string.Equals(dto.Format, FormatId, StringComparison.OrdinalIgnoreCase))
			throw new FormatException($"Неизвестный формат файла: '{dto.Format}'. Ожидался '{FormatId}'.");

		if (dto.Version > CurrentVersion)
			throw new FormatException($"Версия файла {dto.Version} новее, чем поддерживает приложение ({CurrentVersion}).");

		if (dto.Width is < PixelBuffer.MinSide or > PixelBuffer.MaxSide ||
			dto.Height is < PixelBuffer.MinSide or > PixelBuffer.MaxSide)
			throw new FormatException($"Недопустимый размер холста: {dto.Width}x{dto.Height}.");

		if (string.IsNullOrWhiteSpace(dto.Pixels))
			throw new FormatException("В файле отсутствуют данные пикселей.");

		byte[] raw;
		try
		{
			raw = Convert.FromBase64String(dto.Pixels!);
		}
		catch (FormatException ex)
		{
			throw new FormatException("Данные пикселей повреждены (base64).", ex);
		}

		var expected = dto.Width * dto.Height * 4;
		if (raw.Length != expected)
			throw new FormatException($"Ожидалось {expected} байт пикселей, получено {raw.Length}.");

		var pixels = new Argb[dto.Width * dto.Height];
		for (var i = 0; i < pixels.Length; i++)
		{
			var o = i * 4;
			pixels[i] = new Argb(raw[o + 3], raw[o], raw[o + 1], raw[o + 2]);
		}

		var colors = new List<Argb>();
		if (dto.Colors is { Count: > 0 })
		{
			foreach (var hex in dto.Colors)
			{
				if (Argb.TryParse(hex, out var color))
					colors.Add(color);
			}
		}

		if (colors.Count == 0)
			colors.AddRange(CollectUsedColors(pixels));

		if (colors.Count == 0)
			colors.Add(Argb.Black);

		var palette = new Palette(string.IsNullOrWhiteSpace(dto.PaletteName) ? "Импорт" : dto.PaletteName!, colors);
		var buffer = new PixelBuffer(dto.Width, dto.Height);
		buffer.LoadSameSize(pixels);

		return new PixelArtContent(buffer, palette, string.IsNullOrWhiteSpace(dto.Name) ? "Без названия" : dto.Name!);
	}

	// Все уникальные цвета изображения (для восстановления палитры).
	public static IEnumerable<Argb> CollectUsedColors(IEnumerable<Argb> pixels)
	{
		var seen = new HashSet<Argb>();
		foreach (var pixel in pixels)
		{
			if (pixel.IsTransparent)
				continue;
			if (seen.Count >= Palette.MaxColors)
				break;
			seen.Add(pixel);
		}
		return seen;
	}

	private static string EncodePixels(PixelBuffer buffer)
	{
		var bytes = new byte[buffer.PixelCount * 4];
		var pixels = buffer.Pixels;
		for (var i = 0; i < pixels.Length; i++)
		{
			var c = pixels[i];
			var o = i * 4;
			bytes[o] = c.R;
			bytes[o + 1] = c.G;
			bytes[o + 2] = c.B;
			bytes[o + 3] = c.A;
		}
		return Convert.ToBase64String(bytes);
	}

	private sealed class PxartDto
	{
		[JsonPropertyName("format")] public string? Format { get; set; }
		[JsonPropertyName("version")] public int Version { get; set; }
		[JsonPropertyName("name")] public string? Name { get; set; }
		[JsonPropertyName("width")] public int Width { get; set; }
		[JsonPropertyName("height")] public int Height { get; set; }
		[JsonPropertyName("paletteName")] public string? PaletteName { get; set; }
		[JsonPropertyName("colors")] public List<string>? Colors { get; set; }
		[JsonPropertyName("pixels")] public string? Pixels { get; set; }
		[JsonPropertyName("savedAt")] public string? SavedAt { get; set; }
	}
}

// Текстовый формат .txt: картинка символами, по одному символу на пиксель.
// Удобно смотреть в блокноте и хранить в git.
//
// Пример:
//
// # PixelArt text v1
// # size: 4x3
// # palette: #000000 #FF0000
// 0000
// 0110
// 0000
//
// Символ '0' — индекс цвета в палитре, '&#160;' (точка) — прозрачный пиксель.
// Поддерживается до 64 цветов (символы 0-9A-Za-z+/).
public static class PixelTextFormat
{
	public const string Extension = ".txt";
	private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz+/";
	private const char TransparentChar = '.';
	private const string HeaderPrefix = "#";

	public static string Serialize(PixelBuffer buffer, Palette palette)
	{
		ArgumentNullException.ThrowIfNull(buffer);
		ArgumentNullException.ThrowIfNull(palette);

		// В текстовом формате сохраняем только реально использованные цвета.
		var used = new List<Argb>();
		for (var i = 0; i < palette.Count && used.Count < Alphabet.Length; i++)
			used.Add(palette[i]);

		var indexOf = new Dictionary<Argb, int>();
		for (var i = 0; i < used.Count; i++)
			indexOf[used[i]] = i;

		// Дописываем цвета, которые есть в рисунке, но не попали в палитру.
		foreach (var color in buffer.Pixels)
		{
			if (color.IsTransparent || indexOf.ContainsKey(color))
				continue;

			if (used.Count >= Alphabet.Length)
				throw new InvalidOperationException(
					$"В рисунке больше {Alphabet.Length} цветов — текстовый формат не подходит. Сохраните в .pxart.");

			indexOf[color] = used.Count;
			used.Add(color);
		}

		var builder = new StringBuilder();
		builder.AppendLine("# PixelArt text v1");
		builder.AppendLine($"# size: {buffer.Width}x{buffer.Height}");
		builder.Append("# palette:");
		foreach (var color in used)
			builder.Append(' ').Append(color.ToHex());
		builder.AppendLine();
		builder.AppendLine();
		builder.AppendLine($"# {TransparentChar} = прозрачный пиксель, остальные символы — индекс цвета из палитры");

		for (var y = 0; y < buffer.Height; y++)
		{
			for (var x = 0; x < buffer.Width; x++)
			{
				var color = buffer.Get(x, y);
				builder.Append(color.IsTransparent ? TransparentChar : Alphabet[indexOf[color]]);
			}
			builder.AppendLine();
		}

		return builder.ToString();
	}

	// Разобрать текстовый формат.
	public static PixelArtContent Deserialize(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
			throw new FormatException("Файл пуст.");

		var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

		var width = 0;
		var height = 0;
		var colors = new List<Argb>();
		var rows = new List<string>();

		foreach (var line in lines)
		{
			if (line.StartsWith("# size:", StringComparison.OrdinalIgnoreCase))
			{
				var parts = line[7..].Trim().Split('x');
				if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
				{
					width = w;
					height = h;
				}
				continue;
			}

			if (line.StartsWith("# palette:", StringComparison.OrdinalIgnoreCase))
			{
				var parts = line[10..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
				foreach (var part in parts)
				{
					if (Argb.TryParse(part, out var color))
						colors.Add(color);
				}
				continue;
			}

			if (line.StartsWith(HeaderPrefix, StringComparison.Ordinal) || line.Length == 0)
				continue;

			rows.Add(line);
		}

		if (width <= 0)
			width = rows.Count > 0 ? rows[0].Length : 0;
		if (height <= 0)
			height = rows.Count;

		if (width is < PixelBuffer.MinSide or > PixelBuffer.MaxSide ||
			height is < PixelBuffer.MinSide or > PixelBuffer.MaxSide)
			throw new FormatException($"Недопустимый размер: {width}x{height}.");

		var buffer = new PixelBuffer(width, height);

		for (var y = 0; y < height && y < rows.Count; y++)
		{
			var row = rows[y];
			for (var x = 0; x < width && x < row.Length; x++)
			{
				var ch = row[x];
				if (ch == TransparentChar || ch == ' ' || ch == '_')
					continue;

				var index = Alphabet.IndexOf(ch);
				if (index < 0)
					continue;

				buffer.Set(x, y, index < colors.Count ? colors[index] : Argb.Black);
			}
		}

		var palette = colors.Count > 0 ? colors : PxartFormat.CollectUsedColors(buffer.Pixels).ToList();
		if (palette.Count == 0)
			palette.Add(Argb.Black);

		return new PixelArtContent(buffer, new Palette("Из текста", palette), "Без названия");
	}
}
