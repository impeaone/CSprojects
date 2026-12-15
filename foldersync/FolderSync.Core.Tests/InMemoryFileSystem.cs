using System.Text;
using FolderSync.Core;

namespace FolderSync.Core.Tests;

// Файловая система в памяти: тесты не трогают диск и работают мгновенно.
// Данные общие, а корень можно менять через ForRoot — это позволяет
// моделировать мастера и sync-папку как две разные файловые системы.
internal sealed class InMemoryFileSystem : IFileSystem
{
	private sealed record MemFile(byte[] Data, DateTime LastWriteUtc);

	private readonly Dictionary<string, MemFile> _files;
	private readonly HashSet<string> _directories;

	public string Root { get; }

	public string Location => "memory";

	public InMemoryFileSystem(string root)
		: this(root,
			new Dictionary<string, MemFile>(StringComparer.OrdinalIgnoreCase),
			new HashSet<string>(StringComparer.OrdinalIgnoreCase))
	{
	}

	private InMemoryFileSystem(
		string root,
		Dictionary<string, MemFile> files,
		HashSet<string> directories)
	{
		Root = NormalizeAbsolute(root);
		_files = files;
		_directories = directories;
		// Корень намеренно не создаётся: как и на диске, папка может отсутствовать.
	}

	// Вторая файловая система поверх того же хранилища, но со своим корнем.
	public InMemoryFileSystem ForRoot(string root) => new(root, _files, _directories);

	public static DateTime Time(int minute = 0) =>
		new(2026, 1, 1, 12, minute, 0, DateTimeKind.Utc);

	public void AddDirectory(string path) => AddDirectoryAbsolute(Resolve(path));

	public void AddFile(string path, string text, DateTime? lastWriteUtc = null) =>
		AddFile(path, Encoding.UTF8.GetBytes(text), lastWriteUtc);

	public void AddFile(string path, byte[] data, DateTime? lastWriteUtc = null)
	{
		var full = Resolve(path);
		var directory = Path.GetDirectoryName(full);
		if (!string.IsNullOrEmpty(directory))
			AddDirectoryAbsolute(directory);

		_files[full] = new MemFile(data, lastWriteUtc ?? Time());
	}

	public bool HasFile(string path) => _files.ContainsKey(Resolve(path));

	public string ReadText(string path) => Encoding.UTF8.GetString(_files[Resolve(path)].Data);

	public int FileCount => _files.Count;

	public string GetFullPath(string relativePath) => Resolve(relativePath);

	public bool DirectoryExists(string relativePath) => _directories.Contains(Resolve(relativePath));

	public IEnumerable<FileEntry> EnumerateFiles(string relativeDirectory)
	{
		var parent = Resolve(relativeDirectory);

		foreach (var (path, file) in _files)
		{
			if (string.Equals(Path.GetDirectoryName(path), parent, StringComparison.OrdinalIgnoreCase))
				yield return new FileEntry(ToRelative(path), file.Data.Length, file.LastWriteUtc, FileAttributes.Normal);
		}
	}

	public IEnumerable<DirectoryEntry> EnumerateDirectories(string relativeDirectory)
	{
		var parent = Resolve(relativeDirectory);

		foreach (var path in _directories)
		{
			if (string.Equals(Path.GetDirectoryName(path), parent, StringComparison.OrdinalIgnoreCase))
				yield return new DirectoryEntry(ToRelative(path), FileAttributes.Directory);
		}
	}

	public Stream OpenRead(string relativePath) =>
		new MemoryStream(_files[Resolve(relativePath)].Data, writable: false);

	public FileEntry WriteFileAtomic(string relativePath, DateTime lastWriteUtc, Action<Stream> write)
	{
		using var stream = new MemoryStream();
		write(stream);

		var full = Resolve(relativePath);
		var directory = Path.GetDirectoryName(full);
		if (!string.IsNullOrEmpty(directory))
			AddDirectoryAbsolute(directory);

		var data = stream.ToArray();
		_files[full] = new MemFile(data, lastWriteUtc);

		return new FileEntry(ToRelative(full), data.Length, lastWriteUtc, FileAttributes.Normal);
	}

	public void CreateDirectory(string relativePath) => AddDirectoryAbsolute(Resolve(relativePath));

	public void DeleteFile(string relativePath) => _files.Remove(Resolve(relativePath));

	public void DeleteDirectory(string relativePath)
	{
		var directory = Resolve(relativePath);
		var hasChildren = _files.Keys.Any(file => IsUnder(directory, file)) ||
			_directories.Any(dir => IsUnder(directory, dir));

		if (hasChildren)
			throw new IOException("Папка не пуста.");

		_directories.Remove(directory);
	}

	private string Resolve(string path)
	{
		if (path.Length == 0)
			return Root;

		var normalized = path.Replace('/', '\\');
		return Path.IsPathRooted(normalized)
			? NormalizeAbsolute(normalized)
			: NormalizeAbsolute(Path.Combine(Root, normalized));
	}

	private string ToRelative(string fullPath)
	{
		var relative = Path.GetRelativePath(Root, fullPath).Replace('\\', '/');
		return relative == "." ? "" : relative;
	}

	private void AddDirectoryAbsolute(string fullPath)
	{
		var current = fullPath;
		while (!string.IsNullOrEmpty(current))
		{
			_directories.Add(current);
			current = Path.GetDirectoryName(current) ?? "";
		}
	}

	private static string NormalizeAbsolute(string path) =>
		Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

	private static bool IsUnder(string parent, string child)
	{
		var prefix = parent.EndsWith(Path.DirectorySeparatorChar)
			? parent
			: parent + Path.DirectorySeparatorChar;
		return child.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
	}
}
