using System.Text.Json;

namespace FolderSync.Core;

// Общие пути приложения в %AppData%\FolderSync.
public static class AppPaths
{
	public static string DataDirectory => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FolderSync");

	public static string LinksFile => Path.Combine(DataDirectory, "links.json");

	public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

	public static string ManifestsDirectory => Path.Combine(DataDirectory, "manifests");
}

// Чтение и запись небольших JSON-файлов. Запись атомарная: сначала .tmp, потом подмена.
internal static class JsonFile
{
	public static readonly JsonSerializerOptions Options = new()
	{
		WriteIndented = true,
		Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
	};

	public static T? TryRead<T>(string path, out string? error) where T : class
	{
		error = null;
		if (!File.Exists(path))
			return null;

		try
		{
			var json = File.ReadAllText(path);
			return JsonSerializer.Deserialize<T>(json, Options);
		}
		catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
		{
			error = ex.Message;
			return null;
		}
	}

	public static void WriteAtomic<T>(string path, T value)
	{
		var directory = Path.GetDirectoryName(path);
		if (!string.IsNullOrEmpty(directory))
			Directory.CreateDirectory(directory);

		var temp = path + ".tmp";
		File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
		File.Move(temp, path, overwrite: true);
	}
}
