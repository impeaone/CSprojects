namespace FolderSync.Core;

// Результат рекурсивного обхода папки.
public sealed class ScanResult
{
	public List<FileEntry> Files { get; } = new();

	// Относительные пути папок (пустая строка не встречается).
	public List<string> Directories { get; } = new();

	public List<string> Errors { get; } = new();

	// Хотя бы одна ошибка — отказ SSH-сервера в авторизации.
	public bool AuthenticationFailed { get; set; }

	public long TotalBytes => Files.Sum(f => f.Length);
}

// Общий для всех реализаций IFileSystem обход: рекурсия, исключения,
// пропуск reparse points. Ошибки доступа не валят сканирование.
public static class FileScanner
{
	public static ScanResult Scan(IFileSystem fileSystem, ExclusionRules rules)
	{
		ArgumentNullException.ThrowIfNull(fileSystem);
		ArgumentNullException.ThrowIfNull(rules);

		var result = new ScanResult();
		if (!fileSystem.DirectoryExists(""))
			return result;

		var stack = new Stack<string>();
		stack.Push("");

		while (stack.Count > 0)
		{
			var current = stack.Pop();

			try
			{
				foreach (var file in fileSystem.EnumerateFiles(current))
				{
					// Симлинки на файлы тоже пропускаем: они могут вести наружу.
					if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
						continue;
					if (rules.IsExcluded(file.RelativePath))
						continue;

					result.Files.Add(file);
				}

				foreach (var directory in fileSystem.EnumerateDirectories(current))
				{
					// Симлинки и junction пропускаем: могут вести наружу или в цикл.
					if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
						continue;

					if (rules.IsExcludedDirectory(directory.RelativePath))
						continue;

					result.Directories.Add(directory.RelativePath);
					stack.Push(directory.RelativePath);
				}
			}
			catch (Exception ex) when (IsAccessError(ex))
			{
				result.AuthenticationFailed |= ex is SshAuthenticationFailedException;
				result.Errors.Add($"{(current.Length == 0 ? "." : current)}: {ex.Message}");
			}
		}

		result.Files.Sort((a, b) =>
			string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase));
		result.Directories.Sort(StringComparer.OrdinalIgnoreCase);
		return result;
	}

	internal static bool IsAccessError(Exception ex) => ex is
		IOException or UnauthorizedAccessException or
		System.Security.SecurityException or NotSupportedException;
}
