namespace FolderSync.Core;

// Состояние одного файла после прошлой успешной синхронизации.
public sealed record ManifestFile
{
	public string RelativePath { get; set; } = "";

	// Состояние мастера: по этим полям видно, менялся ли файл.
	public long Length { get; set; }

	public DateTime LastWriteUtc { get; set; }

	// SHA-256 содержимого мастера на момент синхронизации (hex, верхний регистр).
	public string Hash { get; set; } = "";

	// Фактическое состояние копии в sync-папке. Может отличаться от мастерского:
	// например, SFTP хранит время только с точностью до секунды.
	// null — старый манифест, тогда используются Length/LastWriteUtc.
	public long? TargetLength { get; set; }

	public DateTime? TargetLastWriteUtc { get; set; }
}

// Манифест связи: что именно лежало в sync-папке после прошлого прохода.
// Нужен, чтобы не копировать лишний раз, замечать удаления в мастере
// и понимать, трогал ли кто-то файлы в sync-папке руками.
public sealed class SyncManifest
{
	public int Version { get; set; } = 1;

	// Идентичность пары. Location — транспорт ("local" / "ssh://..."),
	// Path — корень. По ним манифест не переиспользуется для другой пары.
	public string MasterLocation { get; set; } = "";

	public string TargetLocation { get; set; } = "";

	public string MasterPath { get; set; } = "";

	public string TargetPath { get; set; } = "";

	public DateTime CompletedUtc { get; set; }

	public List<ManifestFile> Files { get; set; } = new();

	// По умолчанию регистр не важен: в Windows "A.txt" и "a.txt" — один файл.
	// Для SSH-пары передаётся Ordinal: на Linux/macOS это разные файлы.
	public Dictionary<string, ManifestFile> ToIndex(StringComparer? comparer = null)
	{
		var index = new Dictionary<string, ManifestFile>(comparer ?? StringComparer.OrdinalIgnoreCase);
		foreach (var file in Files)
			index[file.RelativePath] = file;
		return index;
	}

	public SyncManifest Clone()
	{
		var copy = (SyncManifest)MemberwiseClone();
		copy.Files = Files.Select(file => file with { }).ToList();
		return copy;
	}
}
