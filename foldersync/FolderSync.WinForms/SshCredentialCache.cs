using FolderSync.Core;

namespace FolderSync.WinForms;

// Пароли SSH живут только в памяти процесса. На диск они не попадают.
internal sealed class SshCredentialCache
{
	// Хост приводится к нижнему регистру, остальное сравнивается точно:
	// имена пользователей на Unix могут различаться регистром.
	private readonly Dictionary<string, SshCredentials> _items = new(StringComparer.Ordinal);

	public bool TryGet(SyncLink link, out SshCredentials credentials)
	{
		if (_items.TryGetValue(Key(link), out var found))
		{
			credentials = found;
			return true;
		}

		credentials = null!;
		return false;
	}

	public void Set(SyncLink link, SshCredentials credentials) => _items[Key(link)] = credentials;

	// Сервер отклонил секрет — не подставляем его повторно.
	public void Remove(SyncLink link) => _items.Remove(Key(link));

	// Смена пользователя, хоста, способа входа или ключа требует новый пароль.
	private static string Key(SyncLink link) => string.Join('|',
		link.SshUsername ?? "",
		(link.SshHost ?? "").ToLowerInvariant(),
		link.SshPort.ToString(),
		link.SshAuth.ToString(),
		link.SshKeyPath ?? "");
}
