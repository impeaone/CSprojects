using System.IO.Compression;
using System.Text;

namespace PixelArt.Core;

// Кодировщик PNG «с нуля» (без внешних библиотек и платформенных API).
// Нужен для экспорта: масштаб задаётся числом — 1 пиксель рисунка превращается
// в scale x scale пикселей картинки (метод ближайшего соседа, без сглаживания).
//
// Формат PNG: сигнатура | IHDR | IDAT (zlib) | IEND.
// Используется 8 бит на канал, color type 6 (RGBA), без интерлейса,
// единственный фильтр строк — None (0).
public static class PngEncoder
{
	private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
	private static readonly uint[] CrcTable = BuildCrcTable();

	// Собрать PNG из холста.
	//
	// buffer — исходный холст.
	// scale — во сколько раз увеличить каждый пиксель (1..64).
	// keepTransparency — сохранять прозрачность (иначе прозрачное заливается background).
	// background — цвет подложки, если прозрачность не сохраняется.
	public static byte[] Encode(PixelBuffer buffer, int scale = 1, bool keepTransparency = true, Argb background = default)
	{
		ArgumentNullException.ThrowIfNull(buffer);

		scale = Math.Clamp(scale, 1, 64);
		var width = buffer.Width * scale;
		var height = buffer.Height * scale;
		var sourceWidth = buffer.Width;
		var pixels = buffer.Pixels;

		var stride = width * 4 + 1; // +1 байт фильтра на строку
		var raw = new byte[stride * height];

		for (var y = 0; y < height; y++)
		{
			var rowStart = y * stride;
			raw[rowStart] = 0; // фильтр None
			var offset = rowStart + 1;
			var sourceRow = (y / scale) * sourceWidth;

			for (var x = 0; x < width; x++)
			{
				var color = pixels[sourceRow + x / scale];
				if (!keepTransparency)
					color = CompositeOver(color, background);

				raw[offset++] = color.R;
				raw[offset++] = color.G;
				raw[offset++] = color.B;
				raw[offset++] = color.A;
			}
		}

		return BuildPng(width, height, raw);
	}

	// PNG из готового массива RGBA (4 байта на пиксель).
	public static byte[] EncodeRgba(byte[] rgba, int width, int height)
	{
		ArgumentNullException.ThrowIfNull(rgba);
		if (rgba.Length != width * height * 4)
			throw new ArgumentException("Ожидалось width*height*4 байт RGBA.", nameof(rgba));

		var stride = width * 4 + 1;
		var raw = new byte[stride * height];

		for (var y = 0; y < height; y++)
		{
			raw[y * stride] = 0;
			Buffer.BlockCopy(rgba, y * width * 4, raw, y * stride + 1, width * 4);
		}

		return BuildPng(width, height, raw);
	}

	// Наложить цвет на непрозрачную подложку (alpha-blending).
	public static Argb CompositeOver(Argb color, Argb background)
	{
		if (color.A == 255)
			return color;

		var bg = background.A == 0 ? Argb.Black : background;
		if (color.A == 0)
			return bg.WithAlpha(255);

		var alpha = color.A / 255.0;
		return new Argb(255,
			(byte)Math.Round(color.R * alpha + bg.R * (1 - alpha)),
			(byte)Math.Round(color.G * alpha + bg.G * (1 - alpha)),
			(byte)Math.Round(color.B * alpha + bg.B * (1 - alpha)));
	}

	private static byte[] BuildPng(int width, int height, byte[] rawScanlines)
	{
		using var output = new MemoryStream();
		output.Write(Signature, 0, Signature.Length);

		var header = new byte[13];
		WriteBigEndian(header, 0, (uint)width);
		WriteBigEndian(header, 4, (uint)height);
		header[8] = 8;  // глубина цвета
		header[9] = 6;  // color type: RGBA
		header[10] = 0; // метод сжатия: deflate
		header[11] = 0; // метод фильтрации
		header[12] = 0; // интерлейс: нет
		WriteChunk(output, "IHDR", header);

		using (var compressed = new MemoryStream())
		{
			using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
				zlib.Write(rawScanlines, 0, rawScanlines.Length);

			WriteChunk(output, "IDAT", compressed.ToArray());
		}

		WriteChunk(output, "IEND", Array.Empty<byte>());
		return output.ToArray();
	}

	private static void WriteChunk(Stream stream, string type, byte[] data)
	{
		var length = new byte[4];
		WriteBigEndian(length, 0, (uint)data.Length);
		stream.Write(length, 0, 4);

		var typeBytes = Encoding.ASCII.GetBytes(type);
		stream.Write(typeBytes, 0, typeBytes.Length);
		stream.Write(data, 0, data.Length);

		var crc = Crc32(typeBytes, data);
		var crcBytes = new byte[4];
		WriteBigEndian(crcBytes, 0, crc);
		stream.Write(crcBytes, 0, 4);
	}

	private static void WriteBigEndian(byte[] target, int offset, uint value)
	{
		target[offset] = (byte)(value >> 24);
		target[offset + 1] = (byte)(value >> 16);
		target[offset + 2] = (byte)(value >> 8);
		target[offset + 3] = (byte)value;
	}

	private static uint Crc32(byte[] first, byte[] second)
	{
		var crc = 0xFFFFFFFFu;

		foreach (var b in first)
			crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);

		foreach (var b in second)
			crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);

		return crc ^ 0xFFFFFFFFu;
	}

	private static uint[] BuildCrcTable()
	{
		var table = new uint[256];
		for (uint n = 0; n < 256; n++)
		{
			var c = n;
			for (var k = 0; k < 8; k++)
				c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
			table[n] = c;
		}
		return table;
	}
}
