namespace FolderSync.Core;

// Строит план по трём срезам: мастер, sync-папка и манифест прошлой синхронизации.
// Файлы не трогает; может обновить метаданные в манифесте, если содержимое не изменилось.
public static class SyncPlanner
{
	// hashMaster вызывается только когда решение нельзя принять по метаданным
	// (или всегда, если включён строгий режим).
	public static SyncPlan Build(
		SyncLink link,
		IReadOnlyDictionary<string, ManifestFile> manifest,
		ScanResult master,
		ScanResult target,
		Func<FileEntry, string> hashMaster,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(link);
		ArgumentNullException.ThrowIfNull(manifest);
		ArgumentNullException.ThrowIfNull(master);
		ArgumentNullException.ThrowIfNull(target);
		ArgumentNullException.ThrowIfNull(hashMaster);

		var plan = new SyncPlan();

		// Удалённая цель (Linux/macOS) различает регистр, локальная Windows — нет.
		var targetComparer = link.TargetIsRemote
			? StringComparer.Ordinal
			: StringComparer.OrdinalIgnoreCase;

		var targetFiles = new Dictionary<string, FileEntry>(targetComparer);
		foreach (var file in target.Files)
			targetFiles[file.RelativePath] = file;

		var targetDirectories = new HashSet<string>(target.Directories, targetComparer);

		// Папки: сначала родительские, чтобы вложенные создавались после них.
		foreach (var directory in master.Directories
			.OrderBy(d => d.Count(c => c == '/'))
			.ThenBy(d => d, StringComparer.OrdinalIgnoreCase))
		{
			if (!targetDirectories.Contains(directory))
				plan.Steps.Add(new SyncStep(SyncStepKind.CreateDirectory, directory));
		}

		foreach (var file in master.Files)
		{
			cancellationToken.ThrowIfCancellationRequested();

			manifest.TryGetValue(file.RelativePath, out var previous);

			// В строгом режиме хешируем всегда; в быстром — только если
			// размер или время отличаются от прошлого раза.
			var metadataChanged = previous is null ||
				previous.Length != file.Length ||
				previous.LastWriteUtc != file.LastWriteUtc;

			string? hash = null;
			if (link.StrictHash || metadataChanged)
				hash = hashMaster(file);

			var changed = previous is null ||
				(hash is not null && !string.Equals(previous.Hash, hash, StringComparison.OrdinalIgnoreCase));

			var targetExists = targetFiles.TryGetValue(file.RelativePath, out var targetFile);
			var targetUntouched = previous is not null && targetExists && MatchesTarget(previous, targetFile);

			if (changed)
			{
				var kind = previous is null ? SyncStepKind.CopyNew : SyncStepKind.CopyChanged;
				plan.Steps.Add(new SyncStep(kind, file.RelativePath, file.Length, file.LastWriteUtc, hash));
			}
			else if (!targetExists)
			{
				// Файл не менялся, но в sync-папке пропал — восстанавливаем.
				plan.Steps.Add(new SyncStep(SyncStepKind.CopyNew, file.RelativePath,
					file.Length, file.LastWriteUtc, hash ?? previous?.Hash));
			}
			else if (previous is not null && !targetUntouched)
			{
				// Файл в sync-папке изменили вручную — мастер всё равно главнее.
				plan.Steps.Add(new SyncStep(SyncStepKind.CopyChanged, file.RelativePath,
					file.Length, file.LastWriteUtc, hash ?? previous.Hash,
					"файл в sync-папке изменён — восстановлен из мастера"));
			}
			else
			{
				// Файл не менялся. Если мастер только «тронули» (новое время,
				// тот же хеш), обновляем метаданные, чтобы не хешировать его снова.
				if (previous is not null)
				{
					previous.Length = file.Length;
					previous.LastWriteUtc = file.LastWriteUtc;
					if (hash is not null)
						previous.Hash = hash;
				}

				plan.Skips++;
			}
		}

		// Зеркало доступно для всех типов связей. Пути цели сравниваются по её
		// правилам: SSH-цель различает регистр, локальная Windows — нет.
		// На SSH-цели удаление необратимо: корзины там нет.
		if (link.Mode != SyncMode.Mirror)
			return plan;

		var masterFiles = new HashSet<string>(
			master.Files.Select(f => f.RelativePath), targetComparer);
		var masterDirectories = new HashSet<string>(master.Directories, targetComparer);

		// Запись манифеста ищем по правилам цели: на Windows путь в скане может
		// отличаться от мастерского регистром.
		var targetManifest = new Dictionary<string, ManifestFile>(targetComparer);
		foreach (var pair in manifest)
			targetManifest[pair.Key] = pair.Value;

		// Зеркало: удаляем только то, что сами положили и никто не правил.
		var keptFiles = new List<string>();

		foreach (var file in target.Files)
		{
			if (masterFiles.Contains(file.RelativePath))
				continue;

			targetManifest.TryGetValue(file.RelativePath, out var previous);
			var untouched = previous is not null && MatchesTarget(previous, file);

			if (untouched)
			{
				plan.Steps.Add(new SyncStep(SyncStepKind.DeleteFile, file.RelativePath));
			}
			else
			{
				keptFiles.Add(file.RelativePath);
				plan.Steps.Add(new SyncStep(SyncStepKind.Conflict, file.RelativePath,
					Detail: "есть только в sync-папке и изменён или не отслеживается — оставлен"));
			}
		}

		// Папку можно удалить, только если после удаления файлов в ней ничего
		// не останется. Иначе конфликтный файл превратился бы в ошибку «папка не пуста».
		var occupied = new HashSet<string>(masterDirectories, targetComparer);
		foreach (var directory in masterDirectories)
			AddAncestors(occupied, directory);
		foreach (var file in keptFiles)
			AddAncestors(occupied, ParentDirectory(file));

		// Пустые папки, которых нет в мастере: удаляем от самых глубоких.
		foreach (var directory in target.Directories
			.Where(d => !masterDirectories.Contains(d) && !occupied.Contains(d))
			.OrderByDescending(d => d.Count(c => c == '/')))
		{
			plan.Steps.Add(new SyncStep(SyncStepKind.DeleteDirectory, directory));
		}

		return plan;
	}

	// Состояние копии в sync-папке. У старых манифестов Target* не заполнены —
	// тогда считаем, что копия совпадает с мастером.
	private static bool MatchesTarget(ManifestFile previous, FileEntry targetFile) =>
		targetFile.Length == (previous.TargetLength ?? previous.Length) &&
		targetFile.LastWriteUtc == (previous.TargetLastWriteUtc ?? previous.LastWriteUtc);

	private static string ParentDirectory(string path)
	{
		var slash = path.LastIndexOf('/');
		return slash <= 0 ? "" : path[..slash];
	}

	// Добавляет папку и всех её родителей: такие пути нельзя удалять.
	private static void AddAncestors(HashSet<string> set, string directory)
	{
		var current = directory;
		while (current.Length > 0)
		{
			set.Add(current);
			var slash = current.LastIndexOf('/');
			current = slash <= 0 ? "" : current[..slash];
		}
	}
}
