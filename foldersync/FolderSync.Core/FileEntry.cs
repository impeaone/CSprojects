namespace FolderSync.Core;

// Файл внутри корня файловой системы. Путь относительный, всегда через '/'.
// Атрибуты нужны, чтобы пропускать симлинки и reparse points.
public readonly record struct FileEntry(
	string RelativePath,
	long Length,
	DateTime LastWriteUtc,
	FileAttributes Attributes);

// Папка при обходе дерева. Путь тоже относительный.
public readonly record struct DirectoryEntry(string RelativePath, FileAttributes Attributes);
