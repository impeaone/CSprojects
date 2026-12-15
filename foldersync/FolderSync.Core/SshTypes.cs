namespace FolderSync.Core;
// Одна SSH-сторона на связь. SSH → SSH сознательно не поддерживается.
public enum LinkKind
{
	LocalLocal,
	LocalToSsh,
	SshToLocal
}

public enum SshAuthMode
{
	Password,
	PrivateKey
}

// Секреты живут только в памяти: в links.json они не попадают.
public sealed record SshCredentials(
	SshAuthMode Mode,
	string? Password = null,
	string? PrivateKeyPath = null,
	string? Passphrase = null)
{
	public static SshCredentials ForPassword(string password) =>
		new(SshAuthMode.Password, Password: password);

	public static SshCredentials ForKey(string privateKeyPath, string? passphrase) =>
		new(SshAuthMode.PrivateKey, PrivateKeyPath: privateKeyPath, Passphrase: passphrase);

	public override string ToString() => $"SshCredentials({Mode})";
}

// Ключ сервера, подтверждённый пользователем. Формат SHA-256 как у ssh:
// SHA256:<base64 без выравнивающих «=».
public sealed record HostKeyInfo(string Host, int Port, string Algorithm, string Fingerprint);

public sealed record SshOptions
{
	public required string Host { get; init; }

	public int Port { get; init; } = 22;

	public required string Username { get; init; }

	public required SshCredentials Credentials { get; init; }

	public required string Root { get; init; }

	public string ExpectedHostKeyAlgorithm { get; init; } = "";

	public string ExpectedHostKeyFingerprint { get; init; } = "";

	// Вызывается только для TOFU, когда отпечаток ещё не сохранён.
	public Func<HostKeyInfo, bool>? HostKeyPrompt { get; init; }

	public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(20);
}

public sealed class HostKeyMismatchException : IOException
{
	public HostKeyMismatchException(string message) : base(message)
	{
	}
}

public sealed class HostKeyNotTrustedException : IOException
{
	public HostKeyNotTrustedException(string message) : base(message)
	{
	}
}

// Сервер отклонил вход: неверный пароль, ключ или пароль ключа.
// По этому типу UI очищает кэш секрета и предлагает ввести данные заново.
public sealed class SshAuthenticationFailedException : UnauthorizedAccessException
{
	public SshAuthenticationFailedException(string message, Exception? inner = null)
		: base(message, inner)
	{
	}
}

// Нормализация и сравнение отпечатков host key.
public static class SshHostKey
{
	public static string NormalizeFingerprint(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
			return "";

		var result = value.Trim();
		if (result.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase))
			result = result[7..];

		return result.Replace(" ", "").TrimEnd('=');
	}

	public static bool LooksValid(string? value) => NormalizeFingerprint(value).Length >= 32;

	public static bool Matches(string expectedFingerprint, string expectedAlgorithm, HostKeyInfo actual)
	{
		var expected = NormalizeFingerprint(expectedFingerprint);
		if (expected.Length == 0)
			return false;

		// Отпечаток однозначно идентифицирует ключ. Алгоритм храним для показа
		// и обновляем после подключения: сервер может сменить rsa-sha2-* и т.п.
		return string.Equals(expected, NormalizeFingerprint(actual.Fingerprint), StringComparison.Ordinal);
	}
}

// Пути внутри SSH всегда абсолютные, с '/'. Относительные пути для IFileSystem
// не содержат ведущего '/', как и у локальной реализации.
public static class SshPath
{
	public static bool TryNormalize(string? path, out string normalized, out string error)
	{
		normalized = "";
		error = "";

		if (string.IsNullOrWhiteSpace(path))
		{
			error = "Путь SSH не указан.";
			return false;
		}

		var value = path.Trim().Replace('\\', '/');
		if (!value.StartsWith('/'))
		{
			error = "Путь SSH должен быть абсолютным и начинаться с /.";
			return false;
		}

		var parts = value.Split('/', StringSplitOptions.RemoveEmptyEntries)
			.Where(part => part != ".")
			.ToArray();

		if (parts.Any(part => part == ".."))
		{
			error = "Путь SSH не должен содержать «..».";
			return false;
		}

		normalized = parts.Length == 0 ? "/" : "/" + string.Join("/", parts);
		return true;
	}

	public static string Normalize(string path)
	{
		if (!TryNormalize(path, out var normalized, out var error))
			throw new ArgumentException(error, nameof(path));

		return normalized;
	}

	public static string Combine(string root, string relativePath)
	{
		if (relativePath.Length == 0)
			return root;

		return root == "/" ? "/" + relativePath : root + "/" + relativePath;
	}

	public static string Parent(string path)
	{
		if (path == "/")
			return "/";

		var slash = path.LastIndexOf('/');
		return slash <= 0 ? "/" : path[..slash];
	}

	public static string Name(string path)
	{
		var slash = path.LastIndexOf('/');
		return slash < 0 ? path : path[(slash + 1)..];
	}

	public static string Display(string host, int port, string username, string root) =>
		$"ssh://{username}@{FormatHost(host)}:{port}{root}";

	public static string Identity(string host, int port, string username, string root) =>
		string.Join('|', (host ?? "").Trim().ToLowerInvariant(), port.ToString(),
			username ?? "", Normalize(root));

	private static string FormatHost(string host)
	{
		host ??= "";
		return host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host;
	}
}
