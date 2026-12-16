using System.Text.Json.Serialization;

namespace FolderSync.Core;

// Связь «папка-мастер → sync-папка». Настройки хранятся в links.json.
// Секретов здесь нет: пароль и пароль ключа запрашиваются на время сеанса.
public sealed class SyncLink
{
	public string Id { get; set; } = Guid.NewGuid().ToString("N");

	public string Name { get; set; } = "";

	// Для локальной стороны — путь Windows, для SSH — абсолютный путь на сервере.
	public string MasterPath { get; set; } = "";

	public string TargetPath { get; set; } = "";

	public LinkKind Kind { get; set; } = LinkKind.LocalLocal;

	// По умолчанию — зеркало. «Склад» включается вручную, если удалять нельзя.
	public SyncMode Mode { get; set; } = SyncMode.Mirror;

	public bool Enabled { get; set; } = true;

	public bool SyncOnStartup { get; set; }

	// Строгий режим: SHA-256 по всем файлам мастера при каждом запуске.
	// Для SSH-мастера по умолчанию выключен: иначе каждый запуск скачивает весь мастер.
	public bool StrictHash { get; set; } = true;

	// Удалять лишнее в зеркале через корзину, а не окончательно.
	public bool UseRecycleBin { get; set; } = true;

	public string SshHost { get; set; } = "";

	public int SshPort { get; set; } = 22;

	public string SshUsername { get; set; } = "";

	public SshAuthMode SshAuth { get; set; } = SshAuthMode.Password;

	// Путь к файлу ключа на этой машине. Сам файл, разумеется, не секрет.
	public string SshKeyPath { get; set; } = "";

	// Подтверждённый ключ сервера (TOFU или введён вручную).
	public string HostKeyAlgorithm { get; set; } = "";

	public string HostKeyFingerprint { get; set; } = "";

	// Дополнительные маски исключений (по одной в строке).
	public List<string> ExcludePatterns { get; set; } = new();

	public DateTime? LastSyncUtc { get; set; }

	public string? LastStatus { get; set; }

	[JsonIgnore]
	public bool UsesSsh => Kind != LinkKind.LocalLocal;

	[JsonIgnore]
	public bool MasterIsRemote => Kind == LinkKind.SshToLocal;

	[JsonIgnore]
	public bool TargetIsRemote => Kind == LinkKind.LocalToSsh;

	[JsonIgnore]
	public string MasterDisplay => MasterIsRemote
		? SshPath.Display(SshHost, SshPort, SshUsername, MasterPath)
		: MasterPath;

	[JsonIgnore]
	public string TargetDisplay => TargetIsRemote
		? SshPath.Display(SshHost, SshPort, SshUsername, TargetPath)
		: TargetPath;

	// Для проверки дублей: у SSH-цели важны хост, пользователь и путь.
	[JsonIgnore]
	public string TargetIdentity => TargetIsRemote && SshPath.TryNormalize(TargetPath, out var normalized, out _)
		? SshPath.Identity(SshHost, SshPort, SshUsername, normalized)
		: Normalize(TargetPath);

	public SyncLink Clone()
	{
		var copy = (SyncLink)MemberwiseClone();
		copy.ExcludePatterns = new List<string>(ExcludePatterns ?? new());
		return copy;
	}

	// Проверка перед сохранением. Возвращает список понятных ошибок.
	public IReadOnlyList<string> Validate()
	{
		var errors = new List<string>();

		if (string.IsNullOrWhiteSpace(Name))
			errors.Add("Укажите название связи.");

		if (!Enum.IsDefined(typeof(LinkKind), Kind))
			errors.Add("Неизвестный тип связи.");

		if (!Enum.IsDefined(typeof(SyncMode), Mode))
			errors.Add("Неизвестный режим синхронизации.");

		ValidateMaster(errors);
		ValidateTarget(errors);

		if (!MasterIsRemote && !TargetIsRemote)
			ValidateLocalPair(errors);

		if (Kind != LinkKind.LocalLocal)
			ValidateSsh(errors);

		return errors;
	}

	private void ValidateMaster(List<string> errors)
	{
		if (string.IsNullOrWhiteSpace(MasterPath))
		{
			errors.Add("Не указана папка-мастер.");
			return;
		}

		if (MasterIsRemote)
		{
			if (!SshPath.TryNormalize(MasterPath, out var normalized, out var error))
				errors.Add($"Папка-мастер SSH: {error}");
			else if (normalized == "/")
				errors.Add("Корень сервера нельзя использовать как папку-мастер.");
			return;
		}

		if (!Directory.Exists(MasterPath))
			errors.Add($"Папка-мастер не найдена: {MasterPath}");
	}

	private void ValidateTarget(List<string> errors)
	{
		if (string.IsNullOrWhiteSpace(TargetPath))
		{
			errors.Add("Не указана sync-папка.");
			return;
		}

		if (TargetIsRemote)
		{
			if (!SshPath.TryNormalize(TargetPath, out var normalized, out var error))
				errors.Add($"sync-папка SSH: {error}");
			else if (normalized == "/")
				errors.Add("Корнем сервера нельзя синхронизировать — укажите папку.");
			return;
		}

		if (File.Exists(TargetPath))
			errors.Add("Путь sync-папки указывает на файл.");

		var localTarget = Normalize(TargetPath);
		if (localTarget.Length > 0 && IsDriveRoot(localTarget))
			errors.Add("sync-папкой не может быть корень диска.");
	}

	private void ValidateLocalPair(List<string> errors)
	{
		var master = Normalize(MasterPath);
		var target = Normalize(TargetPath);

		if (master.Length == 0 || target.Length == 0)
			return;

		if (PathEquals(master, target))
			errors.Add("Папка-мастер и sync-папка совпадают.");
		else if (IsInside(master, target))
			errors.Add("sync-папка находится внутри папки-мастера — получится рекурсия.");
		else if (IsInside(target, master))
			errors.Add("Папка-мастер находится внутри sync-папки.");
	}

	private void ValidateSsh(List<string> errors)
	{
		if (string.IsNullOrWhiteSpace(SshHost))
			errors.Add("Укажите хост SSH.");

		if (SshPort is < 1 or > 65535)
			errors.Add("Порт SSH должен быть от 1 до 65535.");

		if (string.IsNullOrWhiteSpace(SshUsername))
			errors.Add("Укажите пользователя SSH.");

		if (!Enum.IsDefined(typeof(SshAuthMode), SshAuth))
		{
			errors.Add("Неизвестный способ авторизации SSH.");
		}
		else if (SshAuth == SshAuthMode.PrivateKey)
		{
			if (string.IsNullOrWhiteSpace(SshKeyPath))
			{
				errors.Add("Укажите файл закрытого ключа.");
			}
			else if (Path.GetExtension(SshKeyPath).Equals(".ppk", StringComparison.OrdinalIgnoreCase))
			{
				errors.Add("Формат .ppk не поддерживается — нужен OpenSSH-ключ.");
			}
			else if (!File.Exists(SshKeyPath))
			{
				errors.Add($"Файл ключа не найден: {SshKeyPath}");
			}
		}

		if (!string.IsNullOrWhiteSpace(HostKeyFingerprint) && !SshHostKey.LooksValid(HostKeyFingerprint))
			errors.Add("Отпечаток ключа сервера выглядит некорректно (ожидается SHA256:…).");
	}

	public static string Normalize(string path)
	{
		try
		{
			return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
		}
		catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
		{
			return "";
		}
	}

	private static bool PathEquals(string a, string b) =>
		string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

	private static bool IsInside(string parent, string child)
	{
		var prefix = parent.EndsWith(Path.DirectorySeparatorChar)
			? parent
			: parent + Path.DirectorySeparatorChar;
		return child.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsDriveRoot(string path)
	{
		var root = Path.GetPathRoot(path);
		return !string.IsNullOrEmpty(root) &&
			string.Equals(Path.TrimEndingDirectorySeparator(root), path, StringComparison.OrdinalIgnoreCase);
	}
}
