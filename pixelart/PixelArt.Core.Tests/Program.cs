using System.IO.Compression;
using System.Text;
using PixelArt.Core;

namespace PixelArt.Core.Tests;

// Консольный набор проверок ядра редактора.
// Запуск: dotnet run --project PixelArt.Core.Tests
internal static class Program
{
	private static int _failed;
	private static int _passed;

	private static int Main()
	{
		Console.OutputEncoding = Encoding.UTF8;

		Console.WriteLine("=== Проверка ядра редактора пиксель-арта ===\n");

		// --- Цвет ---
		Test("Argb: разбор #RRGGBB", () =>
		{
			var c = Argb.Parse("#FF8800");
			Assert.Equal((byte)255, c.R);
			Assert.Equal((byte)136, c.G);
			Assert.Equal((byte)0, c.B);
			Assert.Equal((byte)255, c.A);
		});

		Test("Argb: разбор #AARRGGBB и короткой записи", () =>
		{
			Assert.Equal(new Argb(0x80FF0000), Argb.Parse("#80FF0000"));
			Assert.Equal(Argb.FromRgb(0xFF, 0x00, 0xAA), Argb.Parse("#F0A"));
		});

		Test("Argb: hex-туда-обратно", () =>
		{
			foreach (var hex in new[] { "#000000", "#FFFFFF", "#12AB34", "#80FF0000" })
				Assert.Equal(hex, Argb.Parse(hex).ToHex());
		});

		Test("Argb: неверная строка не парсится", () =>
		{
			Assert.False(Argb.TryParse("не цвет", out _));
			Assert.False(Argb.TryParse("#12345", out _));
		});

		// --- Холст ---
		Test("PixelBuffer: размеры и индексы", () =>
		{
			var b = new PixelBuffer(4, 3);
			Assert.Equal(12, b.PixelCount);
			b.Set(3, 2, Argb.White);
			Assert.Equal(11, b.IndexOf(3, 2));
			Assert.Equal(Argb.White, b.Get(3, 2));
			Assert.Equal(Argb.White, b[11]);
		});

		Test("PixelBuffer: вне границ — прозрачный цвет и игнор записи", () =>
		{
			var b = new PixelBuffer(2, 2);
			Assert.Equal(Argb.Transparent, b.Get(-1, 0));
			Assert.Equal(Argb.Transparent, b.Get(0, 5));
			b.Set(-3, 9, Argb.White); // не должно падать
			Assert.Equal(0, b.CountOpaque());
		});

		Test("PixelBuffer: ограничение 256x256", () =>
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new PixelBuffer(257, 1));
			Assert.Throws<ArgumentOutOfRangeException>(() => new PixelBuffer(0, 1));
		});

		// --- Палитра ---
		Test("Palette: ближайший цвет", () =>
		{
			var palette = new Palette("t", new[] { Argb.Parse("#000000"), Argb.Parse("#FF0000"), Argb.Parse("#FFFFFF") });
			Assert.Equal(Argb.Parse("#FF0000"), palette.Nearest(Argb.Parse("#EE1111")));
			Assert.Equal(Argb.Parse("#FFFFFF"), palette.Nearest(Argb.Parse("#F0F0F0")));
			Assert.Equal(Argb.Transparent, palette.Nearest(Argb.Transparent));
		});

		Test("Palette: наборы 2/4/16/256", () =>
		{
			Assert.Equal(2, PalettePresets.ById("mono2").Count);
			Assert.Equal(4, PalettePresets.ById("gameboy4").Count);
			Assert.Equal(16, PalettePresets.ById("pico8").Count);
			Assert.Equal(256, PalettePresets.ById("web256").Count);
			Assert.True(PalettePresets.All.Count >= 6);
		});

		Test("Palette: добавление/удаление цветов", () =>
		{
			var p = new Palette("t", new[] { Argb.Black });
			p.Add(Argb.White);
			Assert.Equal(2, p.Count);
			p.Add(Argb.White); // дубликат игнорируется
			Assert.Equal(2, p.Count);
			Assert.True(p.RemoveAt(1));
			Assert.False(p.RemoveAt(0)); // последний цвет удалить нельзя
		});

		// --- Фигуры ---
		Test("Rasterizer: линия соединяет концы без разрывов", () =>
		{
			var line = ShapeRasterizer.Line(new PixelPoint(0, 0), new PixelPoint(10, 4));
			Assert.Equal(new PixelPoint(0, 0), line[0]);
			Assert.Equal(new PixelPoint(10, 4), line[^1]);
			for (var i = 1; i < line.Count; i++)
			{
				var dx = Math.Abs(line[i].X - line[i - 1].X);
				var dy = Math.Abs(line[i].Y - line[i - 1].Y);
				Assert.True(dx <= 1 && dy <= 1, "Линия должна идти соседними пикселями");
			}
			Assert.Equal(11, line.Count);
		});

		Test("Rasterizer: прямоугольник-контур и заливка", () =>
		{
			var outline = ShapeRasterizer.Rectangle(new PixelPoint(1, 1), new PixelPoint(4, 3), false);
			Assert.Equal(10, outline.Count); // периметр 4x3 = 2*(4+3)-4
			var filled = ShapeRasterizer.Rectangle(new PixelPoint(1, 1), new PixelPoint(4, 3), true);
			Assert.Equal(12, filled.Count);  // площадь 4*3
		});

		Test("Rasterizer: сетка имеет замкнутую рамку и оставляет ячейки пустыми", () =>
		{
			var points = ShapeRasterizer.Rasterize(ShapeKind.Grid, new PixelPoint(8, 7), new PixelPoint(2, 1));
			Assert.Equal(33, points.Count); // 7×7 минус 4×4 пикселей вне линий сетки.
			Assert.Equal(points.Count, points.Distinct().Count());
			Assert.True(points.Contains(new PixelPoint(8, 7)));
			Assert.True(points.Contains(new PixelPoint(6, 2)));
			Assert.True(points.Contains(new PixelPoint(3, 5)));
			Assert.False(points.Contains(new PixelPoint(3, 2)));
		});

		Test("Rasterizer: эллипс не выходит за рамки и замкнут", () =>
		{
			var a = new PixelPoint(2, 2);
			var b = new PixelPoint(17, 11);
			var outline = ShapeRasterizer.Ellipse(a, b, false);
			Assert.True(outline.Count > 10);
			foreach (var p in outline)
			{
				Assert.True(p.X >= 2 && p.X <= 17, $"X={p.X} вне рамки");
				Assert.True(p.Y >= 2 && p.Y <= 11, $"Y={p.Y} вне рамки");
			}

			var filled = ShapeRasterizer.Ellipse(a, b, true);
			Assert.True(filled.Count > outline.Count);
			foreach (var p in filled)
				Assert.True(p.X >= 2 && p.X <= 17 && p.Y >= 2 && p.Y <= 11);

			// Симметрия по горизонтали.
			var leftEdge = filled.Where(p => p.Y == 7).Min(p => p.X);
			var rightEdge = filled.Where(p => p.Y == 7).Max(p => p.X);
			Assert.Equal(19, leftEdge + rightEdge);
		});

		Test("Rasterizer: вырожденные эллипсы (1 пиксель, линия)", () =>
		{
			Assert.Equal(1, ShapeRasterizer.Ellipse(new PixelPoint(5, 5), new PixelPoint(5, 5), true).Count);
			Assert.Equal(4, ShapeRasterizer.Ellipse(new PixelPoint(0, 0), new PixelPoint(0, 3), false).Count);
			Assert.Equal(4, ShapeRasterizer.Ellipse(new PixelPoint(0, 0), new PixelPoint(3, 0), true).Count);
		});

		Test("BrushStamp: толстая кисть", () =>
		{
			var points = BrushStamp.Expand(new[] { new PixelPoint(5, 5) }, 3);
			Assert.Equal(9, points.Count);
			Assert.Equal(1, BrushStamp.Expand(new[] { new PixelPoint(5, 5) }, 1).Count);
		});

		// --- Заливка ---
		Test("FloodFill: заливает только замкнутую область", () =>
		{
			var b = new PixelBuffer(7, 7, Argb.White);
			// Рамка 5x5 вокруг центра, цвет рамки — чёрный.
			foreach (var p in ShapeRasterizer.Rectangle(new PixelPoint(1, 1), new PixelPoint(5, 5), false))
				b.Set(p.X, p.Y, Argb.Black);

			var filled = FloodFill.Fill(b, 3, 3, Argb.Parse("#FF0000"), (x, y) => b.Set(x, y, Argb.Parse("#FF0000")));

			Assert.Equal(9, filled); // внутренняя область 3x3
			Assert.Equal(Argb.Parse("#FF0000"), b.Get(3, 3));
			Assert.Equal(Argb.White, b.Get(0, 0)); // снаружи не тронуто
			Assert.Equal(Argb.Black, b.Get(1, 1)); // рамка цела
		});

		Test("FloodFill: заливка того же цвета ничего не делает", () =>
		{
			var b = new PixelBuffer(4, 4, Argb.White);
			Assert.Equal(0, FloodFill.Fill(b, 1, 1, Argb.White, (x, y) => b.Set(x, y, Argb.White)));
		});

		Test("FloodFill: 256x256 без переполнения стека", () =>
		{
			var b = new PixelBuffer(256, 256);
			var n = FloodFill.Fill(b, 0, 0, Argb.Black, (x, y) => b.Set(x, y, Argb.Black));
			Assert.Equal(256 * 256, n);
		});

		// --- История ---
		Test("History: отмена и повтор штриха", () =>
		{
			var b = new PixelBuffer(8, 8);
			var h = new HistoryManager(10);
			var tx = new EditTransaction(b);
			tx.Paint(1, 1, Argb.White);
			tx.Paint(2, 1, Argb.White);
			var entry = tx.Commit("Кисть");
			Assert.NotNull(entry);
			h.Push(entry!);

			Assert.True(h.CanUndo);
			Assert.True(h.Undo(b));
			Assert.Equal(Argb.Transparent, b.Get(1, 1));
			Assert.True(h.CanRedo);
			Assert.True(h.Redo(b));
			Assert.Equal(Argb.White, b.Get(1, 1));
		});

		Test("History: ограничение глубины N", () =>
		{
			var b = new PixelBuffer(4, 4);
			var h = new HistoryManager(3);
			for (var i = 0; i < 10; i++)
			{
				var tx = new EditTransaction(b);
				tx.Paint(i % 4, 0, i % 2 == 0 ? Argb.White : Argb.Black);
				var e = tx.Commit("штрих " + i);
				if (e != null) h.Push(e);
			}
			Assert.Equal(3, h.UndoCount);
		});

		Test("History: новая ветка сбрасывает повтор", () =>
		{
			var b = new PixelBuffer(4, 4);
			var h = new HistoryManager();
			var tx1 = new EditTransaction(b);
			tx1.Paint(0, 0, Argb.White);
			h.Push(tx1.Commit("a")!);
			h.Undo(b);
			Assert.True(h.CanRedo);
			var tx2 = new EditTransaction(b);
			tx2.Paint(1, 1, Argb.Black);
			h.Push(tx2.Commit("b")!);
			Assert.False(h.CanRedo);
		});

		Test("History: отмена поворота восстанавливает размер", () =>
		{
			var b = new PixelBuffer(6, 3);
			b.Set(5, 0, Argb.White);
			var before = b.ToArray();
			ImageOps.Rotate90(b, clockwise: true);
			Assert.Equal(3, b.Width);
			Assert.Equal(6, b.Height);

			var entry = StructuralEntry.CreateFromSnapshot("Поворот", 6, 3, before, b);
			var h = new HistoryManager();
			h.Push(entry);
			h.Undo(b);
			Assert.Equal(6, b.Width);
			Assert.Equal(3, b.Height);
			Assert.Equal(Argb.White, b.Get(5, 0));
		});

		// --- Операции ---
		Test("ImageOps: два поворота на 90 = 180", () =>
		{
			var b = new PixelBuffer(5, 3);
			for (var i = 0; i < b.PixelCount; i++) b[i] = new Argb((uint)(i + 1));

			var original = b.ToArray();
			ImageOps.Rotate90(b, true);
			ImageOps.Rotate90(b, true);
			Assert.Equal(5, b.Width);
			Assert.Equal(3, b.Height);

			for (var y = 0; y < b.Height; y++)
			for (var x = 0; x < b.Width; x++)
			{
				var expected = original[(b.Height - 1 - y) * b.Width + (b.Width - 1 - x)];
				Assert.Equal(expected, b.Get(x, y));
			}
		});

		Test("ImageOps: поворот по и против часовой — взаимно обратны", () =>
		{
			var b = new PixelBuffer(4, 7);
			for (var i = 0; i < b.PixelCount; i++) b[i] = new Argb((uint)(i * 7 + 3));
			var original = b.ToArray();

			ImageOps.Rotate90(b, true);
			ImageOps.Rotate90(b, false);

			Assert.Equal(4, b.Width);
			Assert.Equal(7, b.Height);
			for (var i = 0; i < original.Length; i++)
				Assert.Equal(original[i], b[i]);
		});

		Test("ImageOps: отражение по горизонтали дважды = исходник", () =>
		{
			var b = new PixelBuffer(3, 2);
			for (var i = 0; i < b.PixelCount; i++) b[i] = new Argb((uint)(i + 1));
			var original = b.ToArray();
			ImageOps.FlipHorizontal(b);
			ImageOps.FlipHorizontal(b);
			for (var i = 0; i < original.Length; i++)
				Assert.Equal(original[i], b[i]);
		});

		Test("ImageOps: сдвиг с заворотом", () =>
		{
			var b = new PixelBuffer(3, 1);
			b.Set(0, 0, Argb.White);
			ImageOps.Shift(b, 1, 0);
			Assert.Equal(Argb.White, b.Get(1, 0));
			Assert.Equal(Argb.Transparent, b.Get(0, 0));

			ImageOps.Shift(b, 2, 0);
			Assert.Equal(Argb.White, b.Get(0, 0)); // заворот через край
		});

		Test("ImageOps: изменение размера холста с масштабом и обрезкой", () =>
		{
			var b = new PixelBuffer(2, 2);
			b.Set(0, 0, Argb.White);
			b.Set(1, 1, Argb.Black);

			ImageOps.ResizeCanvas(b, 4, 4, scaleContent: true);
			Assert.Equal(4, b.Width);
			Assert.Equal(Argb.White, b.Get(0, 0));
			Assert.Equal(Argb.White, b.Get(1, 1));
			Assert.Equal(Argb.Black, b.Get(2, 2));

			ImageOps.ResizeCanvas(b, 2, 2, scaleContent: false);
			Assert.Equal(2, b.Width);
			Assert.Equal(Argb.White, b.Get(0, 0));
		});

		Test("ImageOps: приведение к палитре", () =>
		{
			var b = new PixelBuffer(3, 1);
			b.Set(0, 0, Argb.Parse("#F81010"));
			b.Set(1, 0, Argb.Parse("#1010F8"));
			b.Set(2, 0, Argb.Parse("#EEEEEE"));

			var palette = new Palette("t", new[] { Argb.Parse("#FF0000"), Argb.Parse("#0000FF"), Argb.Parse("#FFFFFF") });
			var changed = ImageOps.MapToPalette(b, palette);

			Assert.Equal(3, changed);
			Assert.Equal(Argb.Parse("#FF0000"), b.Get(0, 0));
			Assert.Equal(Argb.Parse("#0000FF"), b.Get(1, 0));
			Assert.Equal(Argb.Parse("#FFFFFF"), b.Get(2, 0));
		});

		Test("ImageOps: вписывание картинки с сохранением пропорций", () =>
		{
			var src = new Argb[4 * 2];
			Array.Fill(src, Argb.White);
			var result = ImageOps.FitToCanvas(src, 4, 2, 8, 8, Argb.Transparent);
			Assert.Equal(8 * 8, result.Length);
			// Картинка 4x2 при вписывании в 8x8 даёт полосу 8x4 по центру (строки 2..5).
			Assert.Equal(Argb.White, result[2 * 8 + 0]);
			Assert.Equal(Argb.Transparent, result[0]);
			Assert.Equal(Argb.Transparent, result[7 * 8 + 7]);
		});

		Test("Quantizer: сокращает палитру до N самых частых цветов", () =>
		{
			// 100 пикселей: 60 красных, 30 зелёных, 10 «почти красных».
			var pixels = new List<Argb>();
			for (var i = 0; i < 60; i++) pixels.Add(Argb.Parse("#FF0000"));
			for (var i = 0; i < 30; i++) pixels.Add(Argb.Parse("#00FF00"));
			for (var i = 0; i < 10; i++) pixels.Add(new Argb(255, (byte)(30 + i), 0, 0));
			var image = new RgbaImage(100, 1, pixels.ToArray());

			var result = Quantizer.Reduce(image, 2);
			Assert.Equal(2, result.Palette.Count);
			Assert.Equal(Argb.Parse("#FF0000"), result.Image.Pixels[0]);
			Assert.Equal(Argb.Parse("#00FF00"), result.Image.Pixels[70]);
			Assert.Equal(Argb.Parse("#FF0000"), result.Image.Pixels[95]); // ближайший из двух
			Assert.Equal(2, result.Image.Pixels.Distinct().Count());
		});

		// --- Навигация ---

		Test("ViewPort: экран ↔ холст", () =>
		{
			var v = new ViewPort();
			v.Fit(32, 32, 320, 320, padding: 0); // зум 10, смещение 0
			var p = v.ScreenToPixel(15, 25);
			Assert.Equal(1, p.X);
			Assert.Equal(2, p.Y);
		});

		Test("ViewPort: зум сохраняет точку под пальцем", () =>
		{
			var v = new ViewPort();
			v.Fit(20, 20, 200, 200, padding: 0);
			var before = v.ScreenToArt(50, 50);
			v.ZoomAt(2.0, 50, 50);
			var after = v.ScreenToArt(50, 50);
			Assert.Near(before.X, after.X, 1e-9);
			Assert.Near(before.Y, after.Y, 1e-9);
		});

		Test("ViewPort: вписывание не выходит за пределы допустимого зума", () =>
		{
			var v = new ViewPort();
			v.Fit(1, 1, 1000, 1000); // иначе зум был бы 1000
			Assert.True(v.Zoom <= ViewPort.MaxZoom);
			Assert.True(v.Zoom >= ViewPort.MinZoom);
		});

		Test("ViewPort: видимая область холста", () =>
		{
			var v = new ViewPort();
			v.Fit(100, 100, 200, 200, padding: 0);
			var range = v.GetVisiblePixelRange(100, 100, 200, 200);
			Assert.Equal(0, range.Left);
			Assert.Equal(100, range.Right);
		});

		// --- Файлы ---
		Test("Pxart: сохранение и загрузка без потерь", () =>
		{
			var b = new PixelBuffer(5, 4);
			b.Set(0, 0, Argb.Parse("#FF0000"));
			b.Set(4, 3, Argb.Parse("#0000FF"));
			b.Set(2, 2, Argb.Parse("#80FF00FF"));
			var palette = PalettePresets.ById("pico8").CreatePalette();

			var json = PxartFormat.Serialize(b, palette, "Кораблик");
			var loaded = PxartFormat.Deserialize(json);

			Assert.Equal("Кораблик", loaded.Name);
			Assert.Equal(5, loaded.Buffer.Width);
			Assert.Equal(4, loaded.Buffer.Height);
			Assert.Equal(palette.Count, loaded.Palette.Count);

			for (var i = 0; i < b.PixelCount; i++)
				Assert.Equal(b[i], loaded.Buffer[i]);
		});

		Test("Pxart: битый файл даёт понятную ошибку", () =>
		{
			Assert.Throws<FormatException>(() => PxartFormat.Deserialize("{}"));
			Assert.Throws<FormatException>(() => PxartFormat.Deserialize("не json"));
			Assert.Throws<FormatException>(() => PxartFormat.Deserialize(
				"{\"format\":\"pixelart-editor\",\"width\":999,\"height\":2,\"pixels\":\"AAAA\"}"));
		});

		Test("TXT: сохранение и загрузка", () =>
		{
			var b = new PixelBuffer(3, 2);
			b.Set(0, 0, Argb.Parse("#FF0000"));
			b.Set(1, 0, Argb.Parse("#00FF00"));
			b.Set(2, 1, Argb.Parse("#0000FF"));
			var palette = new Palette("t", new[] { Argb.Parse("#FF0000"), Argb.Parse("#00FF00"), Argb.Parse("#0000FF") });

			var text = PixelTextFormat.Serialize(b, palette);
			Assert.True(text.Contains("# size: 3x2"));

			var loaded = PixelTextFormat.Deserialize(text);
			Assert.Equal(3, loaded.Buffer.Width);
			Assert.Equal(2, loaded.Buffer.Height);
			Assert.Equal(Argb.Parse("#FF0000"), loaded.Buffer.Get(0, 0));
			Assert.Equal(Argb.Parse("#00FF00"), loaded.Buffer.Get(1, 0));
			Assert.Equal(Argb.Parse("#0000FF"), loaded.Buffer.Get(2, 1));
			Assert.Equal(Argb.Transparent, loaded.Buffer.Get(0, 1));
		});

		// --- PNG ---
		Test("PNG: структура файла и CRC", () =>
		{
			var b = new PixelBuffer(3, 2);
			b.Set(0, 0, Argb.Parse("#FF0000"));
			var png = PngEncoder.Encode(b, scale: 1);

			Assert.Equal(137, png[0]);
			Assert.Equal((byte)'P', png[1]);
			Assert.Equal((byte)'N', png[2]);
			Assert.Equal((byte)'G', png[3]);

			var (width, height, rgba) = DecodePng(png);
			Assert.Equal(3, width);
			Assert.Equal(2, height);
			Assert.Equal(Argb.Parse("#FF0000"), RgbaAt(rgba, width, 0, 0));
			Assert.Equal(Argb.Transparent, RgbaAt(rgba, width, 2, 1));
		});

		Test("PNG: масштаб пикселя 8x8", () =>
		{
			var b = new PixelBuffer(2, 2);
			b.Set(0, 0, Argb.Parse("#00FF00"));

			var png = PngEncoder.Encode(b, scale: 8);
			var (width, height, rgba) = DecodePng(png);

			Assert.Equal(16, width);
			Assert.Equal(16, height);
			Assert.Equal(Argb.Parse("#00FF00"), RgbaAt(rgba, width, 0, 0));
			Assert.Equal(Argb.Parse("#00FF00"), RgbaAt(rgba, width, 7, 7));
			Assert.Equal(Argb.Transparent, RgbaAt(rgba, width, 8, 8));
		});

		Test("PNG: прозрачность заменяется подложкой", () =>
		{
			var b = new PixelBuffer(1, 1);
			var png = PngEncoder.Encode(b, scale: 1, keepTransparency: false, background: Argb.White);
			var (_, _, rgba) = DecodePng(png);
			Assert.Equal(Argb.White, RgbaAt(rgba, 1, 0, 0));
		});

		// --- Итоги ---
		Console.WriteLine();
		Console.WriteLine($"Пройдено: {_passed}, провалено: {_failed}");

		if (_failed == 0)
		{
			Console.WriteLine("ВСЕ ТЕСТЫ ПРОЙДЕНЫ");
			return 0;
		}

		Console.WriteLine("ЕСТЬ ОШИБКИ");
		return 1;
	}

	// ---------------------- Мини-фреймворк ----------------------

	private static void Test(string name, Action action)
	{
		try
		{
			action();
			_passed++;
			Console.WriteLine($"  OK   {name}");
		}
		catch (Exception ex)
		{
			_failed++;
			Console.WriteLine($"  FAIL {name}");
			Console.WriteLine($"       {ex.GetType().Name}: {ex.Message}");
		}
	}

	// ---------------------- Чтение PNG для проверки ----------------------

	// Минимальный декодер PNG (только то, что пишет наш кодировщик):
	// проверяет CRC каждого чанка и восстанавливает пиксели.
	private static (int Width, int Height, byte[] Rgba) DecodePng(byte[] png)
	{
		var pos = 8;
		var width = 0;
		var height = 0;
		var idat = new MemoryStream();
		var crcTable = BuildCrcTable();

		while (pos < png.Length)
		{
			var length = (png[pos] << 24) | (png[pos + 1] << 16) | (png[pos + 2] << 8) | png[pos + 3];
			var type = Encoding.ASCII.GetString(png, pos + 4, 4);

			var data = new byte[length];
			Array.Copy(png, pos + 8, data, 0, length);

			var expectedCrc = (uint)((png[pos + 8 + length] << 24) | (png[pos + 9 + length] << 16) |
			                         (png[pos + 10 + length] << 8) | png[pos + 11 + length]);
			var actualCrc = Crc32(crcTable, png, pos + 4, length + 4);
			Assert.Equal(expectedCrc, actualCrc);

			switch (type)
			{
				case "IHDR":
					width = (data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3];
					height = (data[4] << 24) | (data[5] << 16) | (data[6] << 8) | data[7];
					Assert.Equal((byte)8, data[8]);
					Assert.Equal((byte)6, data[9]);
					break;
				case "IDAT":
					idat.Write(data, 0, data.Length);
					break;
			}

			pos += 12 + length;
		}

		idat.Position = 0;
		using var inflated = new MemoryStream();
		using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
			zlib.CopyTo(inflated);

		var raw = inflated.ToArray();
		var stride = width * 4 + 1;
		var rgba = new byte[width * height * 4];

		for (var y = 0; y < height; y++)
		{
			Assert.Equal((byte)0, raw[y * stride]); // фильтр None
			Array.Copy(raw, y * stride + 1, rgba, y * width * 4, width * 4);
		}

		return (width, height, rgba);
	}

	private static Argb RgbaAt(byte[] rgba, int width, int x, int y)
	{
		var o = (y * width + x) * 4;
		return new Argb(rgba[o + 3], rgba[o], rgba[o + 1], rgba[o + 2]);
	}

	private static uint Crc32(uint[] table, byte[] buffer, int offset, int count)
	{
		var crc = 0xFFFFFFFFu;
		for (var i = 0; i < count; i++)
			crc = table[(crc ^ buffer[offset + i]) & 0xFF] ^ (crc >> 8);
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

internal static class Assert
{
	public static void True(bool condition, string? message = null)
	{
		if (!condition)
			throw new InvalidOperationException(message ?? "Ожидалось true, получено false.");
	}

	public static void False(bool condition, string? message = null) => True(!condition, message);

	public static void Equal<T>(T expected, T actual)
	{
		if (!EqualityComparer<T>.Default.Equals(expected, actual))
			throw new InvalidOperationException($"Ожидалось '{expected}', получено '{actual}'.");
	}

	public static void NotNull(object? value)
	{
		if (value is null)
			throw new InvalidOperationException("Ожидалось значение, получено null.");
	}

	public static void Near(double expected, double actual, double tolerance)
	{
		if (Math.Abs(expected - actual) > tolerance)
			throw new InvalidOperationException($"Ожидалось {expected}, получено {actual} (допуск {tolerance}).");
	}

	public static void Throws<TException>(Action action) where TException : Exception
	{
		try
		{
			action();
		}
		catch (TException)
		{
			return;
		}
		catch (Exception ex)
		{
			throw new InvalidOperationException($"Ожидалось исключение {typeof(TException).Name}, получено {ex.GetType().Name}.");
		}

		throw new InvalidOperationException($"Ожидалось исключение {typeof(TException).Name}, но его не было.");
	}
}
