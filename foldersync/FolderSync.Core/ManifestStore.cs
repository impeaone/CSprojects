using System.Text.Json;

namespace FolderSync.Core;

// Манифесты лежат отдельными файлами: <Id связи>.json.
// Битый или отсутствующий манифест — не ошибка: считаем, что связи ещё не было
// (все файлы мастера будут проверены и скопированы при необходимости).
public sealed class ManifestStore
{
	private readonly string _directory;

	public ManifestStore(string directory) => _directory = directory;

	private string PathFor(string linkId) => Path.Combine(_directory, linkId + ".json");

	public SyncManifest? Load(string linkId) =>
		JsonFile.TryRead<SyncManifest>(PathFor(linkId), out _);

	public void Save(string linkId, SyncManifest manifest) =>
		JsonFile.WriteAtomic(PathFor(linkId), manifest);

	public void Delete(string linkId)
	{
		try
		{
			var path = PathFor(linkId);
			if (File.Exists(path))
				File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Не критично: осиротевший манифест просто не будет использован.
		}
	}
}

// Глобальные настройки приложения.
public sealed class AppSettings
{
	// Интервал фоновой синхронизации в часах. 0 — только вручную.
	public int IntervalHours { get; set; } = 3;
}

public sealed class SettingsStore
{
	private readonly string _path;

	public SettingsStore(string path) => _path = path;

	public AppSettings Load() => JsonFile.TryRead<AppSettings>(_path, out _) ?? new AppSettings();

	public void Save(AppSettings settings) => JsonFile.WriteAtomic(_path, settings);
}
