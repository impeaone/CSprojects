using System.Text.Json;

namespace FolderSync.Core;

// Файл links.json целиком (обёртка нужна для версии формата).
public sealed class LinkDocument
{
	public int Version { get; set; } = 1;

	public List<SyncLink> Links { get; set; } = new();
}

// Хранилище списка связей.
public sealed class LinkStore
{
	private readonly string _path;

	public LinkStore(string path) => _path = path;

	// Ошибка последней загрузки (битый JSON, нет доступа) — чтобы UI мог показать предупреждение.
	public string? LastError { get; private set; }

	public List<SyncLink> Load()
	{
		var document = JsonFile.TryRead<LinkDocument>(_path, out var error);
		LastError = error;
		return document?.Links ?? new List<SyncLink>();
	}

	public void Save(IEnumerable<SyncLink> links) =>
		JsonFile.WriteAtomic(_path, new LinkDocument { Links = links.ToList() });
}
