using System.Text;
using FolderSync.Core;

namespace FolderSync.Core.Tests;

// Консольные проверки ядра. Запуск: dotnet run --project FolderSync.Core.Tests
internal static class Program
{
	private static int _passed;
	private static int _failed;

	private static int Main()
	{
		Console.OutputEncoding = Encoding.UTF8;
		Console.WriteLine("=== FolderSync: проверка ядра ===\n");

		// --- Исключения ---
		Test("Исключения: встроенные маски", () =>
		{
			var rules = new ExclusionRules();
			Assert.True(rules.IsExcludedDirectory(".git"));
			Assert.True(rules.IsExcludedDirectory("node_modules"));
			Assert.True(rules.IsExcluded("Thumbs.db"));
			Assert.True(rules.IsExcluded("a.tmp"));
			Assert.True(rules.IsExcluded(Path.Combine("sub", "Thumbs.db")));
			Assert.False(rules.IsExcluded("photo.png"));
			Assert.False(rules.IsExcludedDirectory("src"));
		});

		Test("Исключения: пользовательские маски", () =>
		{
			var rules = new ExclusionRules(new[] { "*.bak", "cache" });
			Assert.True(rules.IsExcluded("old.bak"));
			Assert.True(rules.IsExcludedDirectory("cache"));
			Assert.False(rules.IsExcluded("keep.txt"));
			Assert.False(rules.IsExcluded("bak.txt"));
		});

		// --- Хеш ---
		Test("SHA-256: известное значение", () =>
		{
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes("abc"));
			Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD",
				FileHasher.Hash(stream));
		});

		Test("SHA-256: пустой файл", () =>
		{
			using var stream = new MemoryStream();
			Assert.Equal("E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855",
				FileHasher.Hash(stream));
		});

		// --- Проверка связи ---
		Test("Связь: совпадающие папки, вложенность и корень диска", () =>
		{
			using var temp = new TempDirectory();
			var master = Path.Combine(temp.Root, "master");
			Directory.CreateDirectory(master);

			var link = new SyncLink { Name = "t", MasterPath = master, TargetPath = master };
			Assert.True(link.Validate().Any(e => e.Contains("совпадают")));

			link.TargetPath = Path.Combine(master, "target");
			Assert.True(link.Validate().Any(e => e.Contains("внутри папки-мастера")));

			link.TargetPath = Path.Combine(temp.Root, "target");
			Assert.Equal(0, link.Validate().Count);

			link.TargetPath = Path.GetPathRoot(master)!;
			Assert.True(link.Validate().Any(e => e.Contains("корень диска")));
		});

		Test("Связь: режим по умолчанию — зеркало", () =>
		{
			Assert.Equal(SyncMode.Mirror, new SyncLink().Mode);
		});

		Test("Связь: несуществующий мастер — ошибка, несуществующая цель — нет", () =>
		{
			var link = new SyncLink
			{
				Name = "t",
				MasterPath = Path.Combine(Path.GetTempPath(), "foldersync-no-such-" + Guid.NewGuid().ToString("N")),
				TargetPath = Path.Combine(Path.GetTempPath(), "foldersync-target-" + Guid.NewGuid().ToString("N"))
			};

			Assert.True(link.Validate().Any(e => e.Contains("не найдена")));
		});

		Test("SSH: нормализация путей и частей", () =>
		{
			Assert.Equal("/home/user/backup", SshPath.Normalize("/home/user/backup/"));
			Assert.Equal("/home/user/backup", SshPath.Normalize("//home//user/./backup"));
			Assert.Equal("/", SshPath.Normalize("/"));
			Assert.False(SshPath.TryNormalize("relative", out _, out _));
			Assert.False(SshPath.TryNormalize("/home/../etc", out _, out _));
			Assert.Equal("/a/b", SshPath.Combine("/a", "b"));
			Assert.Equal("/a", SshPath.Parent("/a/b"));
			Assert.Equal("b", SshPath.Name("/a/b"));
		});

		Test("SSH: отпечаток ключа сравнивается без префикса и padding", () =>
		{
			var info = new HostKeyInfo("host", 22, "ssh-ed25519",
				"SHA256:abc123def456abc123def456abc123def456abc123de");
			var stored = "abc123def456abc123def456abc123def456abc123de=";
			Assert.True(SshHostKey.LooksValid(stored));
			Assert.True(SshHostKey.Matches(stored, "", info));
			// Отпечаток важнее алгоритма: имя rsa-sha2-* может меняться при согласовании.
			Assert.True(SshHostKey.Matches(stored, "rsa-sha2-512", info));
			Assert.False(SshHostKey.Matches("other", "", info));
		});

		Test("SSH: проверка настроек одной SSH-стороны", () =>
		{
			using var temp = new TempDirectory();

			var link = new SyncLink
			{
				Name = "ssh",
				Kind = LinkKind.LocalToSsh,
				MasterPath = temp.Root,
				TargetPath = "/backup",
				SshHost = "example.org",
				SshPort = 22,
				SshUsername = "user"
			};

			Assert.Equal(0, link.Validate().Count);

			link.Mode = SyncMode.Mirror;
			Assert.Equal(0, link.Validate().Count);
			link.Mode = SyncMode.Store;

			link.TargetPath = "/";
			Assert.True(link.Validate().Any(e => e.Contains("Корнем сервера")));
			link.TargetPath = "/backup";

			link.SshHost = "";
			Assert.True(link.Validate().Any(e => e.Contains("хост SSH")));
			link.SshHost = "example.org";

			link.SshAuth = SshAuthMode.PrivateKey;
			link.SshKeyPath = "id.ppk";
			Assert.True(link.Validate().Any(e => e.Contains(".ppk")));
			link.SshKeyPath = "";

			link.HostKeyFingerprint = "short";
			Assert.True(link.Validate().Any(e => e.Contains("Отпечаток")));
		});


		Test("SSH: отказ входа помечает результат", () =>
		{
			var link = NewLink();

			// DirectoryExists корня сразу бросает отказ — типичный сценарий
			// неверного пароля при первом подключении.
			var direct = new ThrowingFileSystem(rootExists: false)
				.Run(link);
			Assert.True(direct.AuthenticationFailed);
			Assert.Equal(1, direct.Errors);

			// Отказ во время обхода папки: FileScanner ловит его как ошибку скана,
			// но признак должен дойти до результата.
			var duringScan = new ThrowingFileSystem(rootExists: true)
				.Run(link);
			Assert.True(duringScan.AuthenticationFailed);
			Assert.Equal(1, duringScan.Errors);
		});

		Test("Манифест: индекс без учёта регистра", () =>
		{
			var manifest = new SyncManifest
			{
				Files =
				{
					new ManifestFile { RelativePath = "A.txt", Length = 1, Hash = "AA" }
				}
			};

			var index = manifest.ToIndex();
			Assert.True(index.ContainsKey("a.txt"));
			Assert.Equal("AA", index["a.TXT"].Hash);
		});

		Test("Манифест: клонирование не делит список", () =>
		{
			var manifest = new SyncManifest();
			manifest.Files.Add(new ManifestFile { RelativePath = "a", Hash = "1" });
			var clone = manifest.Clone();
			clone.Files[0].Hash = "2";
			Assert.Equal("1", manifest.Files[0].Hash);
		});

		// --- Склад: базовые сценарии ---
		Test("Склад: копирует новые файлы и вложенные папки", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A", InMemoryFileSystem.Time(1));
			fs.AddFile(@"C:\master\sub\b.txt", "B", InMemoryFileSystem.Time(2));

			var link = NewLink();
			var result = Run(fs, link);

			Assert.Equal(2, result.Copied);
			Assert.Equal(0, result.Errors);
			Assert.Equal("A", fs.ReadText(@"C:\target\a.txt"));
			Assert.Equal("B", fs.ReadText(@"C:\target\sub\b.txt"));
			Assert.True(fs.DirectoryExists(@"C:\target\sub"));
			Assert.False(result.Cancelled);

			var entry = result.Manifest.Files.Single(f => f.RelativePath == "a.txt");
			Assert.Equal(1L, entry.TargetLength ?? -1);
			Assert.Equal(InMemoryFileSystem.Time(1), entry.TargetLastWriteUtc ?? default);
		});

		Test("Склад: повторный запуск ничего не копирует", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A", InMemoryFileSystem.Time(1));
			fs.AddFile(@"C:\master\sub\b.txt", "B", InMemoryFileSystem.Time(2));

			var link = NewLink();
			var first = Run(fs, link);
			var second = Run(fs, link, first.Manifest);

			Assert.Equal(0, second.Copied);
			Assert.Equal(0, second.Updated);
			Assert.Equal(2, second.Skipped);
			Assert.Equal(2, second.Plan!.Skips);
		});

		Test("Склад: изменённый файл обновляется", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A", InMemoryFileSystem.Time(1));

			var link = NewLink();
			var first = Run(fs, link);

			fs.AddFile(@"C:\master\a.txt", "A2", InMemoryFileSystem.Time(2));
			var second = Run(fs, link, first.Manifest);

			Assert.Equal(1, second.Updated);
			Assert.Equal("A2", fs.ReadText(@"C:\target\a.txt"));
		});

		Test("Склад: файл, удалённый в мастере, остаётся в складе", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");
			fs.AddFile(@"C:\master\b.txt", "B");

			var link = NewLink();
			var first = Run(fs, link);
			fs.DeleteFile(@"C:\master\a.txt");

			var second = Run(fs, link, first.Manifest);
			Assert.Equal(0, second.Deleted);
			Assert.True(fs.HasFile(@"C:\target\a.txt"));
		});

		Test("Склад: изменённый в sync-папке файл восстанавливается из мастера", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "master", InMemoryFileSystem.Time(1));

			var link = NewLink();
			var first = Run(fs, link);

			fs.AddFile(@"C:\target\a.txt", "tampered", InMemoryFileSystem.Time(9));
			var second = Run(fs, link, first.Manifest);

			Assert.Equal(1, second.Updated);
			Assert.Equal("master", fs.ReadText(@"C:\target\a.txt"));
		});

		Test("Склад: пропавший в sync-папке файл возвращается", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink();
			var first = Run(fs, link);
			fs.DeleteFile(@"C:\target\a.txt");

			var second = Run(fs, link, first.Manifest);
			Assert.Equal(1, second.Copied);
			Assert.Equal("A", fs.ReadText(@"C:\target\a.txt"));
		});

		Test("Манифест от другой пары папок игнорируется", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master1\a.txt", "A", InMemoryFileSystem.Time(1));

			var link1 = NewLink(@"C:\master1", @"C:\target1");
			var first = Run(fs, link1);

			Assert.Equal(1, first.Copied);
			Assert.Equal(link1.MasterPath, first.Manifest.MasterPath);
			Assert.Equal(link1.TargetPath, first.Manifest.TargetPath);

			// Та же история, но другая пара папок: файл уже лежит в цели,
			// однако манифест к ней не относится — его нельзя использовать.
			fs.AddFile(@"C:\master2\a.txt", "A", InMemoryFileSystem.Time(1));
			fs.AddFile(@"C:\target2\a.txt", "A", InMemoryFileSystem.Time(1));

			var link2 = NewLink(@"C:\master2", @"C:\target2");
			var second = Run(fs, link2, first.Manifest);

			Assert.Equal(1, second.Copied);
			Assert.Equal(0, second.Skipped);
		});

		// --- Хеш и метаданные ---
		Test("Строгий хеш: изменение того же размера с тем же временем", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "AAAA", InMemoryFileSystem.Time(1));

			var link = NewLink();
			var first = Run(fs, link);

			// Размер и время те же, содержимое другое — строгий режим обязан заметить.
			fs.AddFile(@"C:\master\a.txt", "BBBB", InMemoryFileSystem.Time(1));
			var second = Run(fs, link, first.Manifest);

			Assert.Equal(1, second.Updated);
			Assert.Equal("BBBB", fs.ReadText(@"C:\target\a.txt"));
		});

		Test("Быстрый режим: доверяет размеру и времени", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "AAAA", InMemoryFileSystem.Time(1));

			var link = NewLink();
			link.StrictHash = false;
			var first = Run(fs, link);

			fs.AddFile(@"C:\master\a.txt", "BBBB", InMemoryFileSystem.Time(1));
			var second = Run(fs, link, first.Manifest);

			Assert.Equal(0, second.Updated);
			Assert.Equal(1, second.Skipped);
			Assert.Equal("AAAA", fs.ReadText(@"C:\target\a.txt"));
		});

		Test("Быстрый режим: обновляет метаданные после проверки хешем", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "AAAA", InMemoryFileSystem.Time(1));

			var link = NewLink();
			link.StrictHash = false;
			var first = Run(fs, link);

			// Время изменилось, содержимое — нет. Хеш считается один раз,
			// а манифест должен запомнить новое время, чтобы не считать снова.
			fs.AddFile(@"C:\master\a.txt", "AAAA", InMemoryFileSystem.Time(2));
			var second = Run(fs, link, first.Manifest);

			Assert.Equal(0, second.Copied);
			Assert.Equal(0, second.Updated);
			Assert.Equal(1, second.Skipped);

			var entry = second.Manifest.Files.Single(f => f.RelativePath == "a.txt");
			Assert.Equal(InMemoryFileSystem.Time(2), entry.LastWriteUtc);
			Assert.False(string.IsNullOrEmpty(entry.Hash));
		});

		// --- Зеркало ---
		Test("Зеркало: удаляет отслеживаемый лишний файл", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			var first = Run(fs, link);
			Assert.Equal(1, first.Copied);

			fs.DeleteFile(@"C:\master\a.txt");
			var second = Run(fs, link, first.Manifest);

			Assert.Equal(1, second.Deleted);
			Assert.False(fs.HasFile(@"C:\target\a.txt"));
		});

		Test("Зеркало: удаляет файл и опустевшую папку", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\sub\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			var first = Run(fs, link);
			Assert.True(fs.DirectoryExists(@"C:\target\sub"));

			fs.DeleteFile(@"C:\master\sub\a.txt");
			fs.DeleteDirectory(@"C:\master\sub");

			var second = Run(fs, link, first.Manifest);
			Assert.Equal(2, second.Deleted);
			Assert.False(fs.HasFile(@"C:\target\sub\a.txt"));
			Assert.False(fs.DirectoryExists(@"C:\target\sub"));
		});

		Test("Зеркало: не удаляет неотслеживаемый файл", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			var first = Run(fs, link);

			fs.AddFile(@"C:\target\extra.txt", "чужое", InMemoryFileSystem.Time(5));
			var second = Run(fs, link, first.Manifest);

			Assert.True(fs.HasFile(@"C:\target\extra.txt"));
			Assert.Equal(1, second.Conflicts);
			Assert.Equal(0, second.Deleted);
		});

		Test("Зеркало: конфликт во вложенной папке не даёт ошибку", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			var first = Run(fs, link);

			// Чужая папка с чужим файлом: файл остаётся, папку нельзя удалять.
			fs.AddFile(@"C:\target\extra\keep.txt", "чужое", InMemoryFileSystem.Time(5));
			var second = Run(fs, link, first.Manifest);

			Assert.True(fs.HasFile(@"C:\target\extra\keep.txt"));
			Assert.Equal(1, second.Conflicts);
			Assert.Equal(0, second.Deleted);
			Assert.Equal(0, second.Errors);
		});

		Test("Зеркало: не удаляет изменённый лишний файл", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			var first = Run(fs, link);

			fs.DeleteFile(@"C:\master\a.txt");
			fs.AddFile(@"C:\target\a.txt", "changed", InMemoryFileSystem.Time(7));
			var second = Run(fs, link, first.Manifest);

			Assert.True(fs.HasFile(@"C:\target\a.txt"));
			Assert.Equal(1, second.Conflicts);
			Assert.Equal(0, second.Deleted);
		});

		Test("Зеркало: старые манифесты без Target* не мешают удалению", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A", InMemoryFileSystem.Time(1));

			var link = NewLink(mode: SyncMode.Mirror);
			var first = Run(fs, link);

			// Манифест старого формата: фактическое состояние копии не сохранено.
			foreach (var file in first.Manifest.Files)
			{
				file.TargetLength = null;
				file.TargetLastWriteUtc = null;
			}

			fs.DeleteFile(@"C:\master\a.txt");
			var second = Run(fs, link, first.Manifest);

			Assert.Equal(1, second.Deleted);
			Assert.False(fs.HasFile(@"C:\target\a.txt"));
		});

		Test("Зеркало: пропавший мастер не удаляет sync-папку", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			var first = Run(fs, link);
			Assert.Equal(1, first.Copied);

			// Мастер исчез (отключён диск, удалена папка). Пустой скан нельзя
			// принимать за «в мастере ничего нет» — иначе зеркало всё удалит.
			fs.DeleteFile(@"C:\master\a.txt");
			fs.DeleteDirectory(@"C:\master");

			var second = Run(fs, link, first.Manifest);
			Assert.Equal(0, second.Deleted);
			Assert.Equal(1, second.Errors);
			Assert.True(fs.HasFile(@"C:\target\a.txt"));
		});

		Test("SSH: зеркало удаляет лишнее на удалённой стороне", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			link.Kind = LinkKind.LocalToSsh;
			link.SshHost = "example.org";
			link.SshUsername = "user";

			var first = Run(fs, link);
			fs.DeleteFile(@"C:\master\a.txt");

			var second = Run(fs, link, first.Manifest);
			Assert.Equal(1, second.Deleted);
			Assert.False(fs.HasFile(@"C:\target\a.txt"));
		});

		Test("SSH → локально: зеркало удаляет лишнее из sync-папки", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			link.Kind = LinkKind.SshToLocal;
			link.SshHost = "example.org";
			link.SshUsername = "user";

			var first = Run(fs, link);
			fs.DeleteFile(@"C:\master\a.txt");

			var second = Run(fs, link, first.Manifest);
			Assert.Equal(1, second.Deleted);
			Assert.False(fs.HasFile(@"C:\target\a.txt"));
			Assert.Equal(0, second.Manifest.Files.Count);
		});

		Test("SSH → локально: зеркало снимает запись манифеста при другом регистре пути", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");
			fs.AddFile(@"C:\target\A.txt", "old");

			var link = NewLink(mode: SyncMode.Mirror);
			link.Kind = LinkKind.SshToLocal;
			link.SshHost = "example.org";
			link.SshUsername = "user";

			var first = Run(fs, link);
			fs.DeleteFile(@"C:\master\a.txt");

			var second = Run(fs, link, first.Manifest);
			Assert.Equal(1, second.Deleted);
			Assert.False(fs.HasFile(@"C:\target\A.txt"));
			Assert.Equal(0, second.Manifest.Files.Count);
		});

		Test("Зеркало: корзина вызывается вместо удаления", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var link = NewLink(mode: SyncMode.Mirror);
			var first = Run(fs, link);
			fs.DeleteFile(@"C:\master\a.txt");

			var recycled = new List<string>();
			var engine = new SyncEngine(fs.ForRoot(link.MasterPath), fs.ForRoot(link.TargetPath), path =>
			{
				recycled.Add(path);
				fs.DeleteFile(path);
				return true;
			});

			var second = engine.Run(link, first.Manifest);
			Assert.Equal(1, second.Deleted);
			Assert.Equal(1, recycled.Count);
			Assert.False(fs.HasFile(@"C:\target\a.txt"));
		});

		// --- Прочее ---
		Test("Исключения не синхронизируются", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\.git\config", "x");
			fs.AddFile(@"C:\master\a.tmp", "x");
			fs.AddFile(@"C:\master\keep.txt", "k");

			Run(fs, NewLink());

			Assert.False(fs.HasFile(@"C:\target\.git\config"));
			Assert.False(fs.HasFile(@"C:\target\a.tmp"));
			Assert.Equal("k", fs.ReadText(@"C:\target\keep.txt"));
		});

		Test("Пустые папки создаются", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddDirectory(@"C:\master\empty");

			var result = Run(fs, NewLink());
			Assert.Equal(1, result.CreatedDirectories);
			Assert.True(fs.DirectoryExists(@"C:\target\empty"));
		});

		Test("Предпросмотр ничего не меняет", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var result = Run(fs, NewLink(), dryRun: true);

			Assert.Equal(1, result.Copied);
			Assert.Equal(1, result.Plan!.NewFiles);
			Assert.False(fs.HasFile(@"C:\target\a.txt"));
		});

		Test("Отмена до старта", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			using var cts = new CancellationTokenSource();
			cts.Cancel();

			var result = Run(fs, NewLink(), cancellationToken: cts.Token);
			Assert.True(result.Cancelled);
			Assert.False(fs.HasFile(@"C:\target\a.txt"));
		});

		Test("Прогресс: доходит до фазы Completed", () =>
		{
			var fs = new InMemoryFileSystem(@"C:\");
			fs.AddFile(@"C:\master\a.txt", "A");

			var progress = new CollectingProgress();
			var link = NewLink();
			new SyncEngine(fs.ForRoot(link.MasterPath), fs.ForRoot(link.TargetPath))
				.Run(link, progress: progress);

			Assert.True(progress.Events.Count > 0);
			Assert.True(progress.Events.Any(p => p.Phase == SyncPhase.Hashing));
			Assert.Equal(SyncPhase.Completed, progress.Events[^1].Phase);
		});

		// --- Хранилища ---
		Test("LinkStore: сохранение и загрузка", () =>
		{
			using var temp = new TempDirectory();
			var path = Path.Combine(temp.Root, "links.json");
			var store = new LinkStore(path);

			store.Save(new[]
			{
				new SyncLink
				{
					Name = "Фото", MasterPath = @"C:\photos", TargetPath = @"D:\backup\photos",
					Mode = SyncMode.Mirror, ExcludePatterns = { "*.raw" }
				},
				new SyncLink { Name = "Код", MasterPath = @"C:\src", TargetPath = @"D:\backup\src" }
			});

			Assert.True(File.Exists(path));
			var loaded = store.Load();
			Assert.Equal(2, loaded.Count);
			Assert.Equal("Фото", loaded[0].Name);
			Assert.Equal(SyncMode.Mirror, loaded[0].Mode);
			Assert.Equal("*.raw", loaded[0].ExcludePatterns[0]);
			Assert.True(store.LastError is null);
		});

		Test("LinkStore: SSH-настройки сохраняются, секретов в JSON нет", () =>
		{
			using var temp = new TempDirectory();
			var path = Path.Combine(temp.Root, "links.json");
			var store = new LinkStore(path);

			var source = new SyncLink
			{
				Name = "ssh",
				Kind = LinkKind.LocalToSsh,
				MasterPath = temp.Root,
				TargetPath = "/backup",
				SshHost = "example.org",
				SshPort = 2222,
				SshUsername = "user",
				SshAuth = SshAuthMode.PrivateKey,
				SshKeyPath = @"C:\keys\id_ed25519",
				HostKeyAlgorithm = "ssh-ed25519",
				HostKeyFingerprint = "SHA256:abc"
			};

			store.Save([source]);
			var json = File.ReadAllText(path);

			Assert.True(json.Contains("\"SshHost\""));
			Assert.True(json.Contains("\"HostKeyFingerprint\""));
			Assert.False(json.Contains("Password", StringComparison.OrdinalIgnoreCase));
			Assert.False(json.Contains("Passphrase", StringComparison.OrdinalIgnoreCase));

			var loaded = store.Load()[0];
			Assert.Equal(LinkKind.LocalToSsh, loaded.Kind);
			Assert.Equal(2222, loaded.SshPort);
			Assert.Equal(SshAuthMode.PrivateKey, loaded.SshAuth);
			Assert.Equal("ssh-ed25519", loaded.HostKeyAlgorithm);
		});

		Test("ManifestStore: сохранение и загрузка", () =>
		{
			using var temp = new TempDirectory();
			var store = new ManifestStore(temp.Root);
			var manifest = new SyncManifest { MasterPath = @"C:\m", TargetPath = @"C:\t" };
			manifest.Files.Add(new ManifestFile
			{
				RelativePath = "a.txt", Length = 5,
				LastWriteUtc = InMemoryFileSystem.Time(3), Hash = "ABCD"
			});

			store.Save("link1", manifest);
			var loaded = store.Load("link1");

			Assert.True(loaded is not null);
			Assert.Equal(1, loaded!.Files.Count);
			Assert.Equal("ABCD", loaded.Files[0].Hash);
			Assert.Equal(manifest.CompletedUtc, loaded.CompletedUtc);

			store.Delete("link1");
			Assert.True(store.Load("link1") is null);
		});

		// --- Локальная файловая система ---
		Test("LocalFileSystem: копирует и сохраняет время изменения", () =>
		{
			using var temp = new TempDirectory();
			var master = Directory.CreateDirectory(Path.Combine(temp.Root, "master")).FullName;
			var target = Path.Combine(temp.Root, "target");

			var mtime = new DateTime(2025, 5, 6, 7, 8, 9, DateTimeKind.Utc);
			var sourceFile = Path.Combine(master, "a.txt");
			File.WriteAllText(sourceFile, "hello");
			File.SetLastWriteTimeUtc(sourceFile, mtime);

			Directory.CreateDirectory(Path.Combine(master, "sub"));
			File.WriteAllText(Path.Combine(master, "sub", "b.txt"), "world");

			var link = new SyncLink { Name = "t", MasterPath = master, TargetPath = target };
			var engine = new SyncEngine(new LocalFileSystem(master), new LocalFileSystem(target));
			var first = engine.Run(link);

			Assert.Equal(2, first.Copied);
			Assert.Equal("hello", File.ReadAllText(Path.Combine(target, "a.txt")));
			Assert.Equal(mtime.Ticks, File.GetLastWriteTimeUtc(Path.Combine(target, "a.txt")).Ticks);
			Assert.True(Directory.Exists(Path.Combine(target, "sub")));

			var second = engine.Run(link, first.Manifest);
			Assert.Equal(0, second.Copied);
			Assert.Equal(0, second.Updated);
			Assert.Equal(2, second.Skipped);
		});

		Test("LocalFileSystem: перезаписывает read-only файл", () =>
		{
			using var temp = new TempDirectory();
			var master = Directory.CreateDirectory(Path.Combine(temp.Root, "master")).FullName;
			var target = Path.Combine(temp.Root, "target");
			var sourceFile = Path.Combine(master, "a.txt");
			var targetFile = Path.Combine(target, "a.txt");

			File.WriteAllText(sourceFile, "one");
			var link = new SyncLink { Name = "t", MasterPath = master, TargetPath = target };
			var engine = new SyncEngine(new LocalFileSystem(master), new LocalFileSystem(target));
			var first = engine.Run(link);

			File.SetAttributes(targetFile, FileAttributes.ReadOnly);
			File.WriteAllText(sourceFile, "two");

			var second = engine.Run(link, first.Manifest);
			Assert.Equal(1, second.Updated);
			Assert.Equal("two", File.ReadAllText(targetFile));
			Assert.False(File.GetAttributes(targetFile).HasFlag(FileAttributes.ReadOnly));
		});

		Console.WriteLine($"\nПройдено: {_passed}, провалено: {_failed}");
		return _failed == 0 ? 0 : 1;
	}

	private static SyncLink NewLink(string master = @"C:\master", string target = @"C:\target",
		SyncMode mode = SyncMode.Store) => new()
	{
		Name = "test",
		MasterPath = master,
		TargetPath = target,
		Mode = mode
	};

	private static SyncResult Run(InMemoryFileSystem fileSystem, SyncLink link,
		SyncManifest? manifest = null, CancellationToken cancellationToken = default, bool dryRun = false) =>
		new SyncEngine(fileSystem.ForRoot(link.MasterPath), fileSystem.ForRoot(link.TargetPath))
			.Run(link, manifest, cancellationToken: cancellationToken, dryRun: dryRun);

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
			Console.WriteLine($"       {ex.Message}");
		}
	}

	// Мастер, который «отказывает во входе»: на корне или при обходе папки.
	private sealed class ThrowingFileSystem : IFileSystem
	{
		private readonly bool _rootExists;

		public ThrowingFileSystem(bool rootExists) => _rootExists = rootExists;

		public string Root => "/srv/master";

		public string Location => "ssh://user@example.org:22";

		public SyncResult Run(SyncLink link) =>
			new SyncEngine(this, new InMemoryFileSystem(@"C:\target")).Run(link);

		public bool DirectoryExists(string relativePath)
		{
			if (_rootExists)
				return true;

			throw new SshAuthenticationFailedException("Не удалось войти на сервер.");
		}

		public IEnumerable<FileEntry> EnumerateFiles(string relativeDirectory) =>
			throw new SshAuthenticationFailedException("Не удалось войти на сервер.");

		public IEnumerable<DirectoryEntry> EnumerateDirectories(string relativeDirectory) =>
			throw new SshAuthenticationFailedException("Не удалось войти на сервер.");

		public Stream OpenRead(string relativePath) => throw new NotSupportedException();

		public FileEntry WriteFileAtomic(string relativePath, DateTime lastWriteUtc, Action<Stream> write) =>
			throw new NotSupportedException();

		public void CreateDirectory(string relativePath) => throw new NotSupportedException();

		public void DeleteFile(string relativePath) => throw new NotSupportedException();

		public void DeleteDirectory(string relativePath) => throw new NotSupportedException();

		public string GetFullPath(string relativePath) => SshPath.Combine(Root, relativePath);
	}

	private sealed class CollectingProgress : IProgress<SyncProgress>
	{
		public List<SyncProgress> Events { get; } = new();

		public void Report(SyncProgress value) => Events.Add(value);
	}

	private sealed class TempDirectory : IDisposable
	{
		public string Root { get; }

		public TempDirectory()
		{
			Root = Path.Combine(Path.GetTempPath(), "foldersync-tests-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(Root);
		}

		public void Dispose()
		{
			try
			{
				Directory.Delete(Root, recursive: true);
			}
			catch
			{
				// Тестовый мусор не должен валить прогон.
			}
		}
	}

	private static class Assert
	{
		public static void True(bool condition, string? message = null)
		{
			if (!condition)
				throw new Exception(message ?? "Ожидалось true, получено false.");
		}

		public static void False(bool condition, string? message = null)
		{
			if (condition)
				throw new Exception(message ?? "Ожидалось false, получено true.");
		}

		public static void Equal<T>(T expected, T actual, string? message = null)
		{
			if (!EqualityComparer<T>.Default.Equals(expected, actual))
				throw new Exception(message ?? $"Ожидалось «{expected}», получено «{actual}».");
		}
	}
}
