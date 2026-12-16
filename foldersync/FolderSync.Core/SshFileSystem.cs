using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace FolderSync.Core;

// SFTP-файловая система. Одна SSH-сторона на связь; SSH → SSH запрещён на уровне модели.
// Все операции синхронные: движок и так выполняет их последовательно.
public sealed class SshFileSystem : IFileSystem, IDisposable
{
	private readonly SshOptions _options;
	private readonly object _gate = new();
	private readonly HashSet<string> _knownDirectories = new(StringComparer.Ordinal) { "/" };

	private SftpClient? _client;
	private ConnectionInfo? _connectionInfo;
	private PrivateKeyFile? _keyFile;
	private string? _hostKeyError;
	private bool _hostKeyMismatch;
	private bool _hostKeyVerified;
	// Доверенный отпечаток на время сеанса. После TOFU он фиксируется, чтобы
	// переподключение не спрашивало ключ заново и замечало подмену.
	private string _trustedFingerprint = "";

	public string Root { get; }

	public string Location { get; }

	public HostKeyInfo? HostKey { get; private set; }

	public SshFileSystem(SshOptions options)
	{
		_options = options ?? throw new ArgumentNullException(nameof(options));

		if (!SshPath.TryNormalize(options.Root, out var root, out var error))
			throw new ArgumentException(error, nameof(options));

		Root = root;
		Location = SshPath.Display(options.Host, options.Port, options.Username, "");
		_trustedFingerprint = SshHostKey.NormalizeFingerprint(options.ExpectedHostKeyFingerprint);
	}

	public static SshFileSystem ForLink(
		SyncLink link,
		SshCredentials credentials,
		Func<HostKeyInfo, bool>? hostKeyPrompt = null)
	{
		ArgumentNullException.ThrowIfNull(link);
		ArgumentNullException.ThrowIfNull(credentials);

		if (!link.UsesSsh)
			throw new ArgumentException("Связь не использует SSH.", nameof(link));

		return new SshFileSystem(new SshOptions
		{
			Host = link.SshHost,
			Port = link.SshPort,
			Username = link.SshUsername,
			Credentials = credentials,
			Root = link.MasterIsRemote ? link.MasterPath : link.TargetPath,
			ExpectedHostKeyAlgorithm = link.HostKeyAlgorithm,
			ExpectedHostKeyFingerprint = link.HostKeyFingerprint,
			HostKeyPrompt = hostKeyPrompt
		});
	}

	public void Connect()
	{
		lock (_gate)
		{
			if (_client is { IsConnected: true })
				return;

			// Отказ проверки ключа окончателен для этого экземпляра: не долбим
			// сервер повторными подключениями и не спрашиваем пользователя снова.
			if (_hostKeyError is not null)
			{
				if (_hostKeyMismatch)
					throw new HostKeyMismatchException(_hostKeyError + " Синхронизация заблокирована.");

				throw new HostKeyNotTrustedException(_hostKeyError);
			}

			_client?.Dispose();
			_client = null;
			_keyFile?.Dispose();
			_keyFile = null;
			// HostKey не сбрасываем: если ключ уже был подтверждён и связь
			// оборвалась, подтверждение должно пережить переподключение.
			_knownDirectories.Clear();
			_knownDirectories.Add("/");
			_hostKeyVerified = false;

			SftpClient? client = null;
			try
			{
				_connectionInfo = BuildConnectionInfo();
				client = new SftpClient(_connectionInfo)
				{
					OperationTimeout = _options.Timeout,
					// Долгое локальное хеширование не должно усыплять SSH-сессию.
					KeepAliveInterval = TimeSpan.FromSeconds(30)
				};
				client.HostKeyReceived += OnHostKeyReceived;
				client.Connect();

				// Защита от будущих изменений библиотеки: без проверенного ключа
				// соединение не считается доверенным.
				if (!_hostKeyVerified)
					throw new HostKeyNotTrustedException("Ключ SSH-сервера не был проверен.");

				_client = client;
			}
			catch (SshAuthenticationException ex)
			{
				client?.Dispose();
				throw new SshAuthenticationFailedException(
					$"Не удалось войти на {_options.Host}: неверный пользователь, пароль или ключ.", ex);
			}
			catch (Exception ex) when (ex is SshException or SocketException or TimeoutException)
			{
				client?.Dispose();

				if (_hostKeyError is not null)
				{
					if (_hostKeyMismatch)
						throw new HostKeyMismatchException(_hostKeyError + " Синхронизация заблокирована.");

					throw new HostKeyNotTrustedException(_hostKeyError);
				}

				throw new IOException($"Не удалось подключиться к {_options.Host}:{_options.Port}: {ex.Message}", ex);
			}
			catch
			{
				client?.Dispose();
				throw;
			}
		}
	}

	public string GetFullPath(string relativePath) => RemotePath(relativePath);

	public bool DirectoryExists(string relativePath)
	{
		EnsureConnected();

		try
		{
			var attributes = _client!.GetAttributes(RemotePath(relativePath));

			// Файл вместо корня — это ошибка настройки, а не «пустая папка».
			if (!attributes.IsDirectory && relativePath.Length == 0)
				throw new IOException($"Путь SSH не является папкой: {Root}");

			return attributes.IsDirectory;
		}
		catch (SftpPathNotFoundException)
		{
			return false;
		}
		catch (SshException ex)
		{
			throw Wrap("Проверка папки", ex);
		}
	}

	public IEnumerable<FileEntry> EnumerateFiles(string relativeDirectory)
	{
		EnsureConnected();

		try
		{
			var result = new List<FileEntry>();
			var remote = RemotePath(relativeDirectory);

			foreach (var file in _client!.ListDirectory(remote))
			{
				if (!IsSafeName(file.Name) || file.IsSymbolicLink || !file.IsRegularFile)
					continue;

				result.Add(new FileEntry(
					CombineRelative(relativeDirectory, file.Name),
					file.Length,
					file.LastWriteTimeUtc,
					FileAttributes.Normal));
			}

			return result;
		}
		catch (SshException ex)
		{
			throw Wrap($"Чтение папки {relativeDirectory}", ex);
		}
	}

	public IEnumerable<DirectoryEntry> EnumerateDirectories(string relativeDirectory)
	{
		EnsureConnected();

		try
		{
			var result = new List<DirectoryEntry>();
			var remote = RemotePath(relativeDirectory);

			foreach (var file in _client!.ListDirectory(remote))
			{
				if (!IsSafeName(file.Name) || file.IsSymbolicLink || !file.IsDirectory)
					continue;

				result.Add(new DirectoryEntry(
					CombineRelative(relativeDirectory, file.Name),
					FileAttributes.Directory));
			}

			return result;
		}
		catch (SshException ex)
		{
			throw Wrap($"Чтение папки {relativeDirectory}", ex);
		}
	}

	public Stream OpenRead(string relativePath)
	{
		EnsureConnected();

		try
		{
			var stream = _client!.OpenRead(RemotePath(relativePath));
			return new ReadStream(stream, relativePath);
		}
		catch (SshException ex)
		{
			throw Wrap($"Открытие файла {relativePath}", ex);
		}
	}

	public FileEntry WriteFileAtomic(string relativePath, DateTime lastWriteUtc, Action<Stream> write)
	{
		EnsureConnected();

		var path = RemotePath(relativePath);
		var parent = SshPath.Parent(path);
		var temp = SshPath.Combine(parent,
			"." + SshPath.Name(path) + ".foldersync-" + Guid.NewGuid().ToString("N") + ".tmp");

		try
		{
			EnsureRemoteDirectory(parent);

			using (var destination = _client!.OpenWrite(temp))
			{
				write(destination);
				destination.Flush();
			}

			try
			{
				_client.SetLastWriteTimeUtc(temp, ToUtc(lastWriteUtc));
			}
			catch (SshException)
			{
				// Не все серверы разрешают менять время. Возьмём то, что дал сервер:
				// манифест хранит фактическое время копии отдельно от мастера.
			}

			try
			{
				// POSIX rename заменяет существующий файл атомарно.
				_client.RenameFile(temp, path, isPosix: true);
			}
			catch (SshException)
			{
				ReplaceRemoteFile(temp, path);
			}

			var attributes = _client.GetAttributes(path);
			_knownDirectories.Add(parent);

			return new FileEntry(relativePath, attributes.Size, attributes.LastWriteTimeUtc,
				FileAttributes.Normal);
		}
		catch (SshException ex)
		{
			TryDelete(temp);
			throw Wrap($"Запись файла {relativePath}", ex);
		}
		catch
		{
			TryDelete(temp);
			throw;
		}
	}

	public void CreateDirectory(string relativePath)
	{
		EnsureConnected();

		try
		{
			EnsureRemoteDirectory(RemotePath(relativePath));
		}
		catch (SshException ex)
		{
			throw Wrap($"Создание папки {relativePath}", ex);
		}
	}

	public void DeleteFile(string relativePath)
	{
		EnsureConnected();

		try
		{
			_client!.DeleteFile(RemotePath(relativePath));
		}
		catch (SshException ex)
		{
			throw Wrap($"Удаление файла {relativePath}", ex);
		}
	}

	public void DeleteDirectory(string relativePath)
	{
		EnsureConnected();

		var path = RemotePath(relativePath);
		try
		{
			_client!.DeleteDirectory(path);
		}
		catch (SshException ex)
		{
			throw Wrap($"Удаление папки {relativePath}", ex);
		}

		// Удалённую папку нельзя считать созданной: в зеркале она может
		// вернуться в мастере, и её нужно будет создать заново.
		_knownDirectories.RemoveWhere(directory =>
			string.Equals(directory, path, StringComparison.Ordinal) ||
			directory.StartsWith(path + "/", StringComparison.Ordinal));
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_client?.Dispose();
			_client = null;
			_keyFile?.Dispose();
			_keyFile = null;
			_connectionInfo = null;
		}
	}

	private ConnectionInfo BuildConnectionInfo()
	{
		var credentials = _options.Credentials;

		if (credentials.Mode == SshAuthMode.Password)
		{
			if (credentials.Password is null)
				throw new ArgumentException("Не указан пароль SSH.", nameof(_options));

			return new PasswordConnectionInfo(_options.Host, _options.Port, _options.Username,
				credentials.Password)
			{
				Timeout = _options.Timeout
			};
		}

		if (string.IsNullOrWhiteSpace(credentials.PrivateKeyPath))
			throw new ArgumentException("Не указан файл ключа SSH.", nameof(_options));

		try
		{
			_keyFile = string.IsNullOrEmpty(credentials.Passphrase)
				? new PrivateKeyFile(credentials.PrivateKeyPath)
				: new PrivateKeyFile(credentials.PrivateKeyPath, credentials.Passphrase);
		}
		catch (Exception ex) when (ex is SshException or ArgumentException or NotSupportedException)
		{
			throw new SshAuthenticationFailedException(
				"Не удалось открыть закрытый ключ. Проверьте формат OpenSSH и пароль ключа.", ex);
		}

		return new PrivateKeyConnectionInfo(_options.Host, _options.Port, _options.Username, _keyFile)
		{
			Timeout = _options.Timeout
		};
	}

	private void OnHostKeyReceived(object? sender, HostKeyEventArgs e)
	{
		var info = new HostKeyInfo(_options.Host, _options.Port, e.HostKeyName,
			"SHA256:" + e.FingerPrintSHA256);

		if (_trustedFingerprint.Length > 0)
		{
			if (SshHostKey.Matches(_trustedFingerprint, _options.ExpectedHostKeyAlgorithm, info))
			{
				HostKey = info;
				_hostKeyVerified = true;
				e.CanTrust = true;
				return;
			}

			_hostKeyMismatch = true;
			_hostKeyError =
				$"Ключ сервера {_options.Host}:{_options.Port} не совпадает с сохранённым. " +
				$"Получен {info.Algorithm} {info.Fingerprint}.";
			e.CanTrust = false;
			return;
		}

		var prompt = _options.HostKeyPrompt;
		if (prompt is null)
		{
			_hostKeyError =
				$"Ключ сервера {_options.Host}:{_options.Port} ещё не подтверждён. " +
				"Запустите синхронизацию вручную и подтвердите отпечаток.";
			e.CanTrust = false;
			return;
		}

		try
		{
			var accepted = prompt(info);
			e.CanTrust = accepted;

			if (accepted)
			{
				HostKey = info;
				_hostKeyVerified = true;
				// Фиксируем ключ на сеанс: повторное подключение не спросит его снова,
				// а подмена между подключениями будет замечена.
				_trustedFingerprint = SshHostKey.NormalizeFingerprint(info.Fingerprint);
			}
			else
			{
				_hostKeyError = "Ключ сервера отклонён пользователем.";
			}
		}
		catch (Exception ex)
		{
			_hostKeyError = "Не удалось подтвердить ключ сервера: " + ex.Message;
			e.CanTrust = false;
		}
	}

	private void EnsureRemoteDirectory(string path)
	{
		if (path == "/" || _knownDirectories.Contains(path))
			return;

		var pending = new Stack<string>();
		var current = path;

		while (current != "/" && !_knownDirectories.Contains(current))
		{
			pending.Push(current);
			current = SshPath.Parent(current);
		}

		while (pending.Count > 0)
		{
			var directory = pending.Pop();
			if (_knownDirectories.Contains(directory))
				continue;

			SftpFileAttributes? attributes = null;
			try
			{
				attributes = _client!.GetAttributes(directory);
			}
			catch (SftpPathNotFoundException)
			{
				// Папки нет — создадим ниже.
			}

			if (attributes is null)
			{
				try
				{
					_client!.CreateDirectory(directory);
				}
				catch (SshException)
				{
					// Гонка: кто-то создал папку параллельно.
					if (!IsDirectory(directory))
						throw;
				}
			}
			else if (!attributes.IsDirectory)
			{
				throw new IOException($"Путь занят файлом: {directory}");
			}

			_knownDirectories.Add(directory);
		}
	}

	private bool IsDirectory(string path)
	{
		try
		{
			return _client!.GetAttributes(path).IsDirectory;
		}
		catch (SshException)
		{
			return false;
		}
	}

	// Некоторые серверы не поддерживают posix-rename. Заменяем файл, не удаляя
	// старую копию заранее: сначала уводим её в скрытый backup, затем ставим новую.
	private void ReplaceRemoteFile(string temp, string path)
	{
		var backup = SshPath.Combine(SshPath.Parent(path),
			"." + SshPath.Name(path) + ".foldersync-" + Guid.NewGuid().ToString("N") + ".bak");
		string? movedOld = null;

		if (_client!.Exists(path))
		{
			_client.RenameFile(path, backup);
			movedOld = backup;
		}

		try
		{
			_client.RenameFile(temp, path);
		}
		catch
		{
			if (movedOld is not null)
			{
				try
				{
					// Вернуть старую копию на место, если новая не встала.
					if (!_client.Exists(path))
						_client.RenameFile(movedOld, path);
				}
				catch
				{
					// Не смогли вернуть — backup останется рядом, данные не потеряны.
				}
			}

			throw;
		}

		if (movedOld is not null)
		{
			try
			{
				_client.DeleteFile(movedOld);
			}
			catch (SshException)
			{
				// Backup останется на сервере; исключения его скрывают от синхронизации.
			}
		}
	}

	private void TryDelete(string path)
	{
		try
		{
			if (_client is { IsConnected: true } && _client.Exists(path))
				_client.DeleteFile(path);
		}
		catch
		{
			// Временный файл мог не создаться или уже исчезнуть.
		}
	}

	private void EnsureConnected()
	{
		if (_client is not { IsConnected: true })
			Connect();
	}

	private string RemotePath(string relativePath) => SshPath.Combine(Root, relativePath);

	private static string CombineRelative(string parent, string name) =>
		parent.Length == 0 ? name : parent + "/" + name;

	private static bool IsSafeName(string name) =>
		name is not ("." or "..") && !name.Contains('/') && !name.Contains('\\');

	private static DateTime ToUtc(DateTime value) => value.Kind switch
	{
		DateTimeKind.Utc => value,
		DateTimeKind.Local => value.ToUniversalTime(),
		_ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
	};

	private IOException Wrap(string action, Exception ex)
	{
		// Обрыв или таймаут соединения: закрываем клиент, чтобы следующая
		// операция подключилась заново, а не билась в мёртвый сокет.
		if (ex is SshConnectionException or SshOperationTimeoutException or SocketException ||
			ex.InnerException is SocketException)
		{
			Dispose();
		}

		return new IOException($"{action}: {ex.Message}", ex);
	}

	// Ошибки SSH во время чтения (обрыв связи) приводим к IOException:
	// движок считает их ошибкой файла и продолжает остальные.
	private sealed class ReadStream : Stream
	{
		private readonly SftpFileStream _inner;
		private readonly string _path;

		public ReadStream(SftpFileStream inner, string path)
		{
			_inner = inner;
			_path = path;
		}

		public override bool CanRead => true;

		public override bool CanSeek => _inner.CanSeek;

		public override bool CanWrite => false;

		public override long Length => _inner.Length;

		public override long Position
		{
			get => _inner.Position;
			set => _inner.Position = value;
		}

		public override int Read(byte[] buffer, int offset, int count) =>
			WrapRead(() => _inner.Read(buffer, offset, count));

		public override int Read(Span<byte> buffer)
		{
			try
			{
				return _inner.Read(buffer);
			}
			catch (SshException ex)
			{
				throw new IOException($"Чтение файла {_path}: {ex.Message}", ex);
			}
		}

		public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

		public override void Flush()
		{
		}

		public override void SetLength(long value) => throw new NotSupportedException();

		public override void Write(byte[] buffer, int offset, int count) =>
			throw new NotSupportedException();

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				_inner.Dispose();

			base.Dispose(disposing);
		}

		private int WrapRead(Func<int> read)
		{
			try
			{
				return read();
			}
			catch (SshException ex)
			{
				throw new IOException($"Чтение файла {_path}: {ex.Message}", ex);
			}
		}
	}
}
