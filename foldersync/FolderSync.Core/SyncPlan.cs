namespace FolderSync.Core;

// Что нужно сделать с одним элементом.
// Файлы без изменений в план не попадают — они только считаются в Skips.
public enum SyncStepKind
{
	CreateDirectory,
	CopyNew,
	CopyChanged,
	DeleteFile,
	DeleteDirectory,
	Conflict
}

// Одно запланированное действие. Для копирования здесь уже есть хеш мастера,
// чтобы движку не пришлось считать его повторно.
public sealed record SyncStep(
	SyncStepKind Kind,
	string RelativePath,
	long Length = 0,
	DateTime LastWriteUtc = default,
	string? Hash = null,
	string? Detail = null);

// План синхронизации: сначала папки, потом файлы, потом удаления.
public sealed class SyncPlan
{
	public List<SyncStep> Steps { get; } = new();

	// Сколько файлов уже совпадает и ничего делать не нужно.
	public int Skips { get; set; }

	public int NewFiles => Steps.Count(s => s.Kind == SyncStepKind.CopyNew);

	public int ChangedFiles => Steps.Count(s => s.Kind == SyncStepKind.CopyChanged);

	public int Copies => NewFiles + ChangedFiles;

	public int Deletes => Steps.Count(s => s.Kind is SyncStepKind.DeleteFile or SyncStepKind.DeleteDirectory);

	public int Conflicts => Steps.Count(s => s.Kind == SyncStepKind.Conflict);

	public int Directories => Steps.Count(s => s.Kind == SyncStepKind.CreateDirectory);

	public long CopyBytes => Steps.Where(s => s.Kind is SyncStepKind.CopyNew or SyncStepKind.CopyChanged)
		.Sum(s => s.Length);

	public bool HasChanges => Copies > 0 || Deletes > 0 || Directories > 0;

	public string Summary =>
		$"новых: {NewFiles}, изменённых: {ChangedFiles}, удалить: {Deletes}, " +
		$"без изменений: {Skips}, конфликтов: {Conflicts}";
}
