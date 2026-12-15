namespace FolderSync.Core;

// Локальная файловая система: обычные диски и UNC-пути (\\server\share).
// Корень задаётся один раз, снаружи все пути относительные.
public sealed class LocalFileSystem : IFileSystem
{
	public string Root { get; }

	public string Location => "local";

	public LocalFileSystem(string root)
	{
		if (string.IsNullOrWhiteSpace(root))
			throw new ArgumentException("Не указан корень файловой системы.", nameof(root));

		Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
	}

	public string GetFullPath(string relativePath) => Resolve(relativePath);

	public bool DirectoryExists(string relativePath) => Directory.Exists(Resolve(relativePath));

	public IEnumerable<FileEntry> EnumerateFiles(string relativeDirectory)
	{
		var directory = Resolve(relativeDirectory);

		foreach (var info in new DirectoryInfo(directory).EnumerateFiles())
		{
			yield return new FileEntry(
				ToRelative(info.FullName),
				info.Length,
				info.LastWriteTimeUtc,
				info.Attributes);
		}
	}

	public IEnumerable<DirectoryEntry> EnumerateDirectories(string relativeDirectory)
	{
		var directory = Resolve(relativeDirectory);

		foreach (var info in new DirectoryInfo(directory).EnumerateDirectories())
		{
			FileAttributes attributes;
			try
			{
				attributes = info.Attributes;
			}
			catch (Exception ex) when (FileScanner.IsAccessError(ex))
			{
				continue;
			}

			yield return new DirectoryEntry(ToRelative(info.FullName), attributes);
		}
	}

	public Stream OpenRead(string relativePath) => new FileStream(Resolve(relativePath),
		FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);

	public FileEntry WriteFileAtomic(string relativePath, DateTime lastWriteUtc, Action<Stream> write)
	{
		var path = Resolve(relativePath);
		var directory = Path.GetDirectoryName(path)
			?? throw new ArgumentException("Путь не содержит папки.", nameof(relativePath));

		Directory.CreateDirectory(directory);
		var temp = Path.Combine(directory,
			"." + Path.GetFileName(path) + ".foldersync-" + Guid.NewGuid().ToString("N") + ".tmp");

		try
		{
			using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
				81920, FileOptions.SequentialScan))
			{
				write(stream);
				stream.Flush();
			}

			File.SetLastWriteTimeUtc(temp, lastWriteUtc);

			// Перезапись read-only файла: снимаем атрибут, иначе Move упадёт.
			if (File.Exists(path))
				File.SetAttributes(path, FileAttributes.Normal);

			File.Move(temp, path, overwrite: true);
		}
		catch
		{
			try
			{
				if (File.Exists(temp))
					File.SetAttributes(temp, FileAttributes.Normal);
				File.Delete(temp);
			}
			catch
			{
				// Временный файл мог не создаться — нечего чистить.
			}

			throw;
		}

		var info = new FileInfo(path);
		return new FileEntry(relativePath, info.Length, info.LastWriteTimeUtc, info.Attributes);
	}

	public void CreateDirectory(string relativePath) => Directory.CreateDirectory(Resolve(relativePath));

	public void DeleteFile(string relativePath)
	{
		var path = Resolve(relativePath);
		if (File.Exists(path))
			File.SetAttributes(path, FileAttributes.Normal);
		File.Delete(path);
	}

	public void DeleteDirectory(string relativePath) => Directory.Delete(Resolve(relativePath), recursive: false);

	private string Resolve(string relativePath) =>
		relativePath.Length == 0
			? Root
			: Path.Combine(Root, relativePath.Replace('/', '\\'));

	private string ToRelative(string fullPath) =>
		Path.GetRelativePath(Root, fullPath).Replace('\\', '/');
}
