using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;

namespace FolderSync.Core;

public enum SyncPhase
{
	Scanning,
	Hashing,
	Applying,
	Completed
}

// Прогресс для UI: фаза, текущий файл, счётчики файлов и байтов.
public sealed record SyncProgress(
	SyncPhase Phase,
	string? CurrentPath,
	int ProcessedFiles,
	int TotalFiles,
	long ProcessedBytes,
	long TotalBytes);

public sealed class SyncResult
{
	public bool DryRun { get; set; }

	public bool Cancelled { get; set; }

	public int CreatedDirectories { get; set; }

	public int Copied { get; set; }

	public int Updated { get; set; }

	public int Deleted { get; set; }

	public int Skipped { get; set; }

	public int Conflicts { get; set; }

	public int Errors { get; set; }

	// SSH-сервер отклонил вход. UI использует это, чтобы сбросить кэш секрета.
	public bool AuthenticationFailed { get; set; }

	public TimeSpan Elapsed { get; set; }

	public SyncManifest Manifest { get; set; } = new();

	public SyncPlan? Plan { get; set; }

	public List<string> Messages { get; } = new();

	public string Summary => DryRun
		? $"Предпросмотр: {Plan?.Summary ?? "нет данных"}"
		: $"скопировано {Copied}, обновлено {Updated}, удалено {Deleted}, " +
			$"пропущено {Skipped}, конфликтов {Conflicts}, ошибок {Errors}";
}

// Выполняет одну связь: скан → хеши → план → действия.
// Последовательный по построению: один файл за раз, никаких параллельных копий.
// Мастер и цель — разные файловые системы: локальная или удалённая.
public sealed class SyncEngine
{
	private const int CopyBufferSize = 128 * 1024;

	private readonly IFileSystem _masterFileSystem;
	private readonly IFileSystem _targetFileSystem;

	// Удаление в корзину. Возвращает true, если файл реально отправлен в корзину.
	private readonly Func<string, bool>? _recycleFile;

	public SyncEngine(IFileSystem masterFileSystem, IFileSystem targetFileSystem,
		Func<string, bool>? recycleFile = null)
	{
		_masterFileSystem = masterFileSystem ?? throw new ArgumentNullException(nameof(masterFileSystem));
		_targetFileSystem = targetFileSystem ?? throw new ArgumentNullException(nameof(targetFileSystem));
		_recycleFile = recycleFile;
	}

	public SyncResult Run(
		SyncLink link,
		SyncManifest? previousManifest = null,
		IProgress<SyncProgress>? progress = null,
		CancellationToken cancellationToken = default,
		bool dryRun = false)
	{
		ArgumentNullException.ThrowIfNull(link);

		var stopwatch = Stopwatch.StartNew();

		// Манифест принадлежит конкретной паре папок. Если мастер или цель
		// поменялись, старая история не применима — начинаем с чистого листа.
		var manifest = previousManifest is not null && IsSamePair(previousManifest)
			? previousManifest.Clone()
			: new SyncManifest();

		manifest.MasterPath = _masterFileSystem.Root;
		manifest.TargetPath = _targetFileSystem.Root;
		manifest.MasterLocation = _masterFileSystem.Location;
		manifest.TargetLocation = _targetFileSystem.Location;

		var result = new SyncResult { DryRun = dryRun, Manifest = manifest };
		var manifestIndex = manifest.ToIndex(
			link.MasterIsRemote ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
		var sink = new ProgressSink(progress);
		var rules = new ExclusionRules(link.ExcludePatterns);

		try
		{
			// Пропавший или недоступный мастер нельзя считать пустым:
			// в зеркале это удалило бы все отслеживаемые файлы из sync-папки.
			if (!_masterFileSystem.DirectoryExists(""))
				throw new IOException($"Папка-мастер недоступна: {_masterFileSystem.Root}");

			sink.Report(SyncPhase.Scanning, "папка-мастер", 0, 0, 0, 0, force: true);
			var master = FileScanner.Scan(_masterFileSystem, rules);
			AddScanErrors(result, master, "Мастер");

			sink.Report(SyncPhase.Scanning, "sync-папка", 0, 0, 0, 0, force: true);
			var target = _targetFileSystem.DirectoryExists("")
				? FileScanner.Scan(_targetFileSystem, rules)
				: new ScanResult();
			AddScanErrors(result, target, "Sync-папка");

			// Linux различает A.txt и a.txt, а Windows-цель — нет.
			// Лучше остановиться, чем молча перезаписать один файл другим.
			if (link.Kind == LinkKind.SshToLocal)
				EnsureWindowsTargetCanStore(master);

			cancellationToken.ThrowIfCancellationRequested();

			long hashedBytes = 0;
			var hashedFiles = 0;
			var totalHashBytes = master.TotalBytes;

			string HashMaster(FileEntry entry)
			{
				hashedFiles++;
				sink.Report(SyncPhase.Hashing, entry.RelativePath,
					hashedFiles, master.Files.Count, hashedBytes, totalHashBytes, force: true);

				using var stream = _masterFileSystem.OpenRead(entry.RelativePath);
				return FileHasher.Hash(stream, cancellationToken, read =>
				{
					hashedBytes += read;
					sink.Report(SyncPhase.Hashing, entry.RelativePath,
						hashedFiles, master.Files.Count, hashedBytes, totalHashBytes);
				});
			}

			var plan = SyncPlanner.Build(link, manifestIndex, master, target, HashMaster, cancellationToken);

			// Если мастер прочитан не полностью, нельзя считать отсутствующие
			// в скане файлы удалёнными из мастера. В зеркале это привело бы
			// к удалению живых данных из sync-папки.
			if (link.Mode == SyncMode.Mirror && master.Errors.Count > 0 && plan.Deletes > 0)
			{
				plan.Steps.RemoveAll(step =>
					step.Kind is SyncStepKind.DeleteFile or SyncStepKind.DeleteDirectory);
				result.Messages.Add("Мастер прочитан с ошибками — удаления в зеркале пропущены.");
			}

			result.Plan = plan;
			result.Skipped = plan.Skips;

			if (dryRun)
			{
				// Ничего не выполняем: UI покажет план целиком.
				result.CreatedDirectories = plan.Directories;
				result.Copied = plan.NewFiles;
				result.Updated = plan.ChangedFiles;
				result.Deleted = plan.Deletes;
				result.Conflicts = plan.Conflicts;
				result.Messages.AddRange(plan.Steps
					.Where(step => step.Kind == SyncStepKind.Conflict)
					.Select(step => step.RelativePath + ": " + (step.Detail ?? "конфликт")));
			}
			else
			{
				ExecutePlan(link, plan, result, sink, manifestIndex, cancellationToken);
			}
		}
		catch (OperationCanceledException)
		{
			result.Cancelled = true;
		}
		catch (Exception ex) when (IsFileError(ex))
		{
			result.AuthenticationFailed |= ex is SshAuthenticationFailedException;
			result.Errors++;
			result.Messages.Add(ex.Message);
		}
		finally
		{
			result.Elapsed = stopwatch.Elapsed;
			sink.Report(SyncPhase.Completed, null, 0, 0, 0, 0, force: true);
		}

		manifest.CompletedUtc = DateTime.UtcNow;
		if (!dryRun)
		{
			manifest.Files = manifestIndex.Values
				.OrderBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase)
				.ToList();
		}

		return result;
	}

	private void ExecutePlan(
		SyncLink link,
		SyncPlan plan,
		SyncResult result,
		ProgressSink sink,
		Dictionary<string, ManifestFile> manifestIndex,
		CancellationToken cancellationToken)
	{
		var totalCopyBytes = plan.CopyBytes;
		long copiedBytes = 0;
		var actionIndex = 0;
		var actionTotal = plan.Steps.Count - plan.Directories;

		foreach (var step in plan.Steps)
		{
			if (cancellationToken.IsCancellationRequested)
			{
				result.Cancelled = true;
				break;
			}

			try
			{
				switch (step.Kind)
				{
					case SyncStepKind.CreateDirectory:
						_targetFileSystem.CreateDirectory(step.RelativePath);
						result.CreatedDirectories++;
						break;

					case SyncStepKind.CopyNew:
					case SyncStepKind.CopyChanged:
						CopyFile(step, result, sink, totalCopyBytes, ref copiedBytes,
							manifestIndex, cancellationToken);
						break;

					case SyncStepKind.DeleteFile:
						DeleteFile(link, step, result, manifestIndex);
						break;

					case SyncStepKind.DeleteDirectory:
						_targetFileSystem.DeleteDirectory(step.RelativePath);
						result.Deleted++;
						break;

					case SyncStepKind.Conflict:
						result.Conflicts++;
						result.Messages.Add(step.RelativePath + ": " + (step.Detail ?? "конфликт"));
						break;
				}
			}
			catch (OperationCanceledException)
			{
				result.Cancelled = true;
			}
			catch (Exception ex) when (IsFileError(ex))
			{
				result.AuthenticationFailed |= ex is SshAuthenticationFailedException;
				result.Errors++;
				result.Messages.Add($"{step.RelativePath}: {ex.Message}");
			}

			if (result.Cancelled)
				break;

			if (step.Kind != SyncStepKind.CreateDirectory)
				actionIndex++;

			sink.Report(SyncPhase.Applying, step.RelativePath,
				actionIndex, actionTotal, copiedBytes, totalCopyBytes);
		}

		if (cancellationToken.IsCancellationRequested)
			result.Cancelled = true;
	}

	private void CopyFile(
		SyncStep step,
		SyncResult result,
		ProgressSink sink,
		long totalCopyBytes,
		ref long copiedBytes,
		Dictionary<string, ManifestFile> manifestIndex,
		CancellationToken cancellationToken)
	{
		// ref-параметр нельзя захватывать лямбдой — ведём счётчик в локальной переменной.
		var totalCopied = copiedBytes;

		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);

		try
		{
			sink.Report(SyncPhase.Applying, step.RelativePath, 0, 0, totalCopied, totalCopyBytes, force: true);

			using var source = _masterFileSystem.OpenRead(step.RelativePath);

			var written = _targetFileSystem.WriteFileAtomic(step.RelativePath, step.LastWriteUtc, destination =>
			{
				int read;
				while ((read = source.Read(buffer, 0, CopyBufferSize)) > 0)
				{
					cancellationToken.ThrowIfCancellationRequested();
					hash.AppendData(buffer, 0, read);
					destination.Write(buffer, 0, read);

					totalCopied += read;
					sink.Report(SyncPhase.Applying, step.RelativePath, 0, 0,
						totalCopied, totalCopyBytes);
				}
			});

			var fileHash = Convert.ToHexString(hash.GetHashAndReset());
			manifestIndex[step.RelativePath] = new ManifestFile
			{
				RelativePath = step.RelativePath,
				Length = step.Length,
				LastWriteUtc = step.LastWriteUtc,
				Hash = fileHash,
				TargetLength = written.Length,
				TargetLastWriteUtc = written.LastWriteUtc
			};

			if (step.Kind == SyncStepKind.CopyNew)
				result.Copied++;
			else
				result.Updated++;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
			copiedBytes = totalCopied;
		}
	}

	private void DeleteFile(
		SyncLink link,
		SyncStep step,
		SyncResult result,
		Dictionary<string, ManifestFile> manifestIndex)
	{
		var recycled = false;

		if (link.UseRecycleBin && !link.TargetIsRemote && _recycleFile is not null)
		{
			try
			{
				recycled = _recycleFile(_targetFileSystem.GetFullPath(step.RelativePath));
			}
			catch (Exception ex) when (IsFileError(ex))
			{
				recycled = false;
			}
		}

		if (!recycled)
			_targetFileSystem.DeleteFile(step.RelativePath);

		// Для SSH-мастера индекс чувствителен к регистру, а цель Windows — нет:
		// если путь цели отличается регистром, снимаем запись по правилам цели.
		if (!manifestIndex.Remove(step.RelativePath) && !link.TargetIsRemote)
		{
			var key = manifestIndex.Keys.FirstOrDefault(k =>
				string.Equals(k, step.RelativePath, StringComparison.OrdinalIgnoreCase));
			if (key is not null)
				manifestIndex.Remove(key);
		}

		result.Deleted++;
	}

	private static void EnsureWindowsTargetCanStore(ScanResult master)
	{
		var conflict = master.Files
			.Select(file => file.RelativePath)
			.Concat(master.Directories)
			.GroupBy(path => path, StringComparer.OrdinalIgnoreCase)
			.FirstOrDefault(group => group.Count() > 1);

		if (conflict is null)
			return;

		throw new IOException(
			"В SSH-мастере есть имена, различающиеся только регистром " +
			$"(\"{conflict.ElementAt(0)}\" и \"{conflict.ElementAt(1)}\"). " +
			"Windows sync-папка не может хранить их одновременно — связь остановлена.");
	}

	private static void AddScanErrors(SyncResult result, ScanResult scan, string prefix)
	{
		result.AuthenticationFailed |= scan.AuthenticationFailed;

		foreach (var error in scan.Errors)
		{
			result.Errors++;
			result.Messages.Add($"{prefix}: {error}");
		}
	}

	private bool IsSamePair(SyncManifest manifest) =>
		SameLocation(manifest.MasterLocation, manifest.MasterPath, _masterFileSystem) &&
		SameLocation(manifest.TargetLocation, manifest.TargetPath, _targetFileSystem);

	private static bool SameLocation(string storedLocation, string storedPath, IFileSystem fileSystem)
	{
		storedLocation ??= "";
		storedPath ??= "";

		// Старый манифест без Location: доверяем только пути.
		// Local сравниваем через Path.GetFullPath, удалённый — как есть.
		var remote = IsRemoteLocation(storedLocation) || IsRemoteLocation(fileSystem.Location);
		var locationMatches = storedLocation.Length == 0 ||
			string.Equals(storedLocation, fileSystem.Location,
				remote ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
		if (!locationMatches)
			return false;

		return string.Equals(
			NormalizeRoot(storedLocation, storedPath),
			NormalizeRoot(fileSystem.Location, fileSystem.Root),
			remote ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsRemoteLocation(string location) =>
		location.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase);

	private static string NormalizeRoot(string location, string path) =>
		location.Length == 0 || string.Equals(location, "local", StringComparison.OrdinalIgnoreCase)
			? SyncLink.Normalize(path)
			: path.TrimEnd('/');

	private static bool IsFileError(Exception ex) => ex is
		IOException or UnauthorizedAccessException or NotSupportedException or
		System.Security.SecurityException;

	// Не даёт заваливать UI тысячами сообщений: не чаще 100 мс и не чаще чем раз в 4 МБ.
	private sealed class ProgressSink
	{
		private readonly IProgress<SyncProgress>? _progress;
		private long _lastTick;
		private long _lastBytes;
		private SyncPhase? _lastPhase;

		public ProgressSink(IProgress<SyncProgress>? progress) => _progress = progress;

		public void Report(
			SyncPhase phase,
			string? path,
			int files,
			int totalFiles,
			long bytes,
			long totalBytes,
			bool force = false)
		{
			if (_progress is null)
				return;

			var now = Environment.TickCount64;
			var samePhase = _lastPhase == phase;

			if (!force && samePhase && now - _lastTick < 100 && bytes - _lastBytes < 4 * 1024 * 1024)
				return;

			_lastTick = now;
			_lastBytes = bytes;
			_lastPhase = phase;
			_progress.Report(new SyncProgress(phase, path, files, totalFiles, bytes, totalBytes));
		}
	}
}
