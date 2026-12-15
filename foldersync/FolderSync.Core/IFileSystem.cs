namespace FolderSync.Core;

// Абстракция файловой системы, привязанной к корню.
// Снаружи все пути относительные и всегда через '/'; корень задаётся
// при создании — локальная папка или удалённый каталог по SSH.
public interface IFileSystem
{
	// Полный корневой путь (для сообщений и проверки).
	string Root { get; }

	// Идентичность транспорта: "local" или "ssh://user@host:port".
	// Вместе с Root не даёт переиспользовать манифест от другой пары папок.
	string Location { get; }

	bool DirectoryExists(string relativePath);

	// Только прямые дети указанной папки. Рекурсию и исключения делает FileScanner.
	IEnumerable<FileEntry> EnumerateFiles(string relativeDirectory);

	IEnumerable<DirectoryEntry> EnumerateDirectories(string relativeDirectory);

	Stream OpenRead(string relativePath);

	// Записать файл атомарно и вернуть фактическое состояние копии:
	// размер и время могут отличаться от исходных (например, SFTP хранит
	// время с точностью до секунды).
	FileEntry WriteFileAtomic(string relativePath, DateTime lastWriteUtc, Action<Stream> write);

	void CreateDirectory(string relativePath);

	void DeleteFile(string relativePath);

	// Удалить пустую папку. Непустая папка — исключение.
	void DeleteDirectory(string relativePath);

	// Полный путь для внешних API (например, корзины Windows).
	string GetFullPath(string relativePath);
}
