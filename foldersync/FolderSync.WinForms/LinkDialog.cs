using FolderSync.Core;

namespace FolderSync.WinForms;

// Диалог создания и редактирования связи. Работает с копией:
// при «Отмена» исходная связь не меняется.
internal sealed class LinkDialog : Form
{
	private readonly SyncLink _link;
	private readonly List<SyncLink> _existing;

	private readonly TextBox _name = new();
	private readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList };
	private readonly TextBox _master = new();
	private readonly TextBox _target = new();
	private readonly TextBox _sshHost = new();
	private readonly NumericUpDown _sshPort = new() { Minimum = 1, Maximum = 65535, Value = 22 };
	private readonly TextBox _sshUser = new();
	private readonly ComboBox _sshAuth = new() { DropDownStyle = ComboBoxStyle.DropDownList };
	private readonly TextBox _sshKey = new();
	private readonly TextBox _sshFingerprint = new();
	private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
	private readonly CheckBox _enabled = new() { Text = "Связь включена", AutoSize = true };
	private readonly CheckBox _onStartup = new() { Text = "Синхронизировать при запуске приложения", AutoSize = true };
	private readonly CheckBox _strict = new() { Text = "Строгая проверка по SHA-256 (точнее, но читает все файлы)", AutoSize = true };
	private readonly CheckBox _recycle = new() { Text = "Лишнее удалять в корзину Windows (для локальной sync-папки)", AutoSize = true };
	private readonly TextBox _excludes = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 64 };

	private Label _masterLabel = null!;
	private Label _targetLabel = null!;
	private readonly Label _warning = new()
	{
		AutoSize = true,
		MaximumSize = new Size(700, 0),
		ForeColor = Color.FromArgb(160, 60, 30)
	};
	private readonly Label _sshHint = new()
	{
		AutoSize = true,
		MaximumSize = new Size(700, 0),
		ForeColor = Color.FromArgb(100, 100, 100)
	};
	private readonly GroupBox _sshGroup = new()
	{
		Text = "SSH",
		AutoSize = true,
		AutoSizeMode = AutoSizeMode.GrowAndShrink,
		Dock = DockStyle.Top
	};

	private readonly Button _masterBrowse;
	private readonly Button _targetBrowse;
	private readonly Button _keyBrowse;
	private readonly string _originalSshHost;
	private readonly int _originalSshPort;
	private LinkKind _lastKind;

	public SyncLink Link => _link;

	public LinkDialog(SyncLink? source, IEnumerable<SyncLink> existing, string? initialMaster = null)
	{
		_link = source?.Clone() ?? new SyncLink();
		_existing = existing.ToList();
		_originalSshHost = _link.SshHost;
		_originalSshPort = _link.SshPort;

		if (source is null && !string.IsNullOrWhiteSpace(initialMaster))
			_link.MasterPath = initialMaster;

		Text = source is null ? "Новая связь" : "Изменить связь";
		FormBorderStyle = FormBorderStyle.FixedDialog;
		StartPosition = FormStartPosition.CenterParent;
		ShowInTaskbar = false;
		MinimizeBox = false;
		MaximizeBox = false;
		AutoScaleMode = AutoScaleMode.Dpi;
		// Высота ограничена, чтобы диалог помещался на ноутбуках 1366×768;
		// длинная SSH-часть прокручивается внутри панели.
		ClientSize = new Size(780, 680);

		_masterBrowse = BrowseButton(() => PickFolder(_master, "Выберите папку-мастер"));
		_targetBrowse = BrowseButton(() => PickFolder(_target, "Выберите sync-папку"));
		_keyBrowse = BrowseButton(PickKeyFile);

		BuildLayout();
		LoadValues();
	}

	private GroupBox BuildSshGroup()
	{
		var layout = new TableLayoutPanel
		{
			Dock = DockStyle.Top,
			AutoSize = true,
			AutoSizeMode = AutoSizeMode.GrowAndShrink,
			ColumnCount = 3,
			Padding = new Padding(10, 8, 10, 8)
		};
		layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

		AddField(layout, 0, "Хост", _sshHost);
		AddField(layout, 1, "Порт", _sshPort);
		AddField(layout, 2, "Пользователь", _sshUser);
		AddField(layout, 3, "Авторизация", _sshAuth);
		AddField(layout, 4, "Ключ OpenSSH", _sshKey, _keyBrowse);

		_sshHint.Text = "Пароль или пароль ключа запрашивается при синхронизации и хранится только " +
			"в памяти. Поддерживаются OpenSSH-ключи (id_rsa, id_ed25519, id_ecdsa); " +
			".ppk и ssh-agent не поддерживаются.";
		AddSpan(layout, 5, _sshHint);

		AddField(layout, 6, "SHA-256 ключа", _sshFingerprint);
		AddSpan(layout, 7, new Label
		{
			Text = "Отпечаток можно вставить вручную. Если поле пустое, ключ сервера " +
				"подтверждается при первом подключении (TOFU); при смене ключа синхронизация " +
				"блокируется. При смене хоста или порта отпечаток сбрасывается.",
			AutoSize = true,
			MaximumSize = new Size(700, 0),
			ForeColor = Color.FromArgb(100, 100, 100)
		});

		_sshGroup.Controls.Add(layout);
		return _sshGroup;
	}

	private void BuildLayout()
	{
		var layout = new TableLayoutPanel
		{
			Dock = DockStyle.Top,
			AutoSize = true,
			AutoSizeMode = AutoSizeMode.GrowAndShrink,
			ColumnCount = 3,
			Padding = new Padding(14, 14, 14, 4)
		};
		layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

		AddField(layout, 0, "Название", _name);
		AddField(layout, 1, "Тип связи", _kind);
		_masterLabel = AddField(layout, 2, "Папка-мастер", _master, _masterBrowse);
		_targetLabel = AddField(layout, 3, "sync-папка", _target, _targetBrowse);
		AddField(layout, 4, "Режим", _mode);
		AddSpan(layout, 5, _warning);
		AddSpan(layout, 6, BuildSshGroup());
		AddSpan(layout, 7, _enabled);
		AddSpan(layout, 8, _onStartup);
		AddSpan(layout, 9, _strict);
		AddSpan(layout, 10, _recycle);
		AddSpan(layout, 11, new Label
		{
			Text = "Дополнительные исключения (по одной маске на строку):",
			AutoSize = true,
			Margin = new Padding(3, 10, 3, 2)
		});
		AddSpan(layout, 12, _excludes);
		_excludes.Dock = DockStyle.Top;
		AddSpan(layout, 13, new Label
		{
			Text = "Встроенные исключения (.git, node_modules, Thumbs.db, *.tmp и т.п.) работают всегда.",
			AutoSize = true,
			ForeColor = Color.FromArgb(100, 100, 100),
			Margin = new Padding(3, 2, 3, 10)
		});

		var buttons = new FlowLayoutPanel
		{
			Dock = DockStyle.Bottom,
			Height = 52,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Padding(0, 10, 12, 0)
		};

		var ok = new Button { Text = "Сохранить", AutoSize = true };
		var cancel = new Button { Text = "Отмена", AutoSize = true, DialogResult = DialogResult.Cancel };
		ok.Click += OnSave;
		buttons.Controls.AddRange([cancel, ok]);

		// Длинная форма (особенно с SSH-полями) прокручивается внутри панели,
		// а кнопки внизу остаются на месте.
		var scroll = new Panel
		{
			Dock = DockStyle.Fill,
			AutoScroll = true
		};
		scroll.Controls.Add(layout);

		Controls.Add(scroll);
		Controls.Add(buttons);
		AcceptButton = ok;
		CancelButton = cancel;
	}

	private static Label AddField(TableLayoutPanel layout, int row, string caption, Control field,
		Control? button = null)
	{
		layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

		var label = new Label
		{
			Text = caption,
			AutoSize = true,
			Anchor = AnchorStyles.Left,
			Margin = new Padding(3, 7, 10, 3)
		};

		layout.Controls.Add(label, 0, row);

		field.Dock = DockStyle.Fill;
		layout.Controls.Add(field, 1, row);

		if (button is not null)
		{
			button.Margin = new Padding(6, 1, 0, 1);
			layout.Controls.Add(button, 2, row);
		}

		return label;
	}

	private static void AddSpan(TableLayoutPanel layout, int row, Control control)
	{
		layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		layout.Controls.Add(control, 0, row);
		layout.SetColumnSpan(control, 3);

		if (control is CheckBox or Label)
			control.Margin = new Padding(3, 5, 3, 5);
	}

	private static Button BrowseButton(Action action)
	{
		var button = new Button { Text = "Обзор…", AutoSize = true };
		button.Click += (_, _) => action();
		return button;
	}

	private void LoadValues()
	{
		_name.Text = _link.Name;
		_master.Text = _link.MasterPath;
		_target.Text = _link.TargetPath;

		_kind.Items.AddRange(["Локально → локально", "Локально → SSH", "SSH → локально"]);
		_kind.SelectedIndex = Enum.IsDefined(typeof(LinkKind), _link.Kind) ? (int)_link.Kind : 0;

		_mode.Items.AddRange(["Склад (ничего не удалять)", "Зеркало (удалять лишнее)"]);
		_mode.SelectedIndex = _link.Mode == SyncMode.Mirror ? 1 : 0;

		_sshHost.Text = _link.SshHost;
		_sshPort.Value = Math.Clamp(_link.SshPort, 1, 65535);
		_sshUser.Text = _link.SshUsername;
		_sshAuth.Items.AddRange(["Пароль", "Ключ OpenSSH"]);
		_sshAuth.SelectedIndex = _link.SshAuth == SshAuthMode.PrivateKey ? 1 : 0;
		_sshKey.Text = _link.SshKeyPath;
		_sshFingerprint.Text = _link.HostKeyFingerprint;

		_enabled.Checked = _link.Enabled;
		_onStartup.Checked = _link.SyncOnStartup;
		_strict.Checked = _link.StrictHash;
		_recycle.Checked = _link.UseRecycleBin;
		_excludes.Text = string.Join(Environment.NewLine, _link.ExcludePatterns);

		_lastKind = _link.Kind;

		_kind.SelectedIndexChanged += (_, _) => UpdateKind();
		_mode.SelectedIndexChanged += (_, _) => UpdateModeHint();
		_sshAuth.SelectedIndexChanged += (_, _) => UpdateKeyVisibility();

		UpdateKind();
		UpdateKeyVisibility();
	}

	private LinkKind SelectedKind =>
		Enum.IsDefined(typeof(LinkKind), _kind.SelectedIndex)
			? (LinkKind)_kind.SelectedIndex
			: LinkKind.LocalLocal;

	private void UpdateKind()
	{
		var kind = SelectedKind;
		var masterRemote = kind == LinkKind.SshToLocal;
		var targetRemote = kind == LinkKind.LocalToSsh;

		_masterLabel.Text = masterRemote ? "Мастер на SSH (путь)" : "Папка-мастер";
		_targetLabel.Text = targetRemote ? "sync-папка на SSH (путь)" : "sync-папка";
		_masterBrowse.Visible = !masterRemote;
		_targetBrowse.Visible = !targetRemote;
		_sshGroup.Visible = kind != LinkKind.LocalLocal;
		_strict.Text = kind == LinkKind.SshToLocal
			? "Строгая проверка по SHA-256 (скачивает все файлы мастера)"
			: "Строгая проверка по SHA-256 (точнее, но читает все файлы)";

		// Для SSH-мастера строгий хеш по умолчанию выключен: иначе каждый
		// запуск скачивает весь мастер. Пользователь может включить его вручную.
		if (kind != _lastKind)
		{
			// Удалённый мастер скачивается целиком при строгой проверке,
			// поэтому для SSH → локально она по умолчанию выключена.
			_strict.Checked = kind != LinkKind.SshToLocal;
			_lastKind = kind;
		}

		UpdateModeHint();
	}

	private void UpdateModeHint()
	{
		var kind = SelectedKind;
		var mirror = _mode.SelectedIndex == 1;
		var targetRemote = kind == LinkKind.LocalToSsh;
		var ssh = kind != LinkKind.LocalLocal;

		// Корзина Windows доступна только для локальной sync-папки.
		_recycle.Enabled = mirror && !targetRemote;
		if (!_recycle.Enabled)
			_recycle.Checked = false;

		if (mirror)
		{
			_warning.Text = targetRemote
				? "Зеркало удаляет лишние файлы на SSH-сервере без корзины — удаление необратимо. " +
				  "Перед первым запуском сделайте предпросмотр. Пароль SSH хранится только в памяти."
				: "Зеркало удаляет из sync-папки всё лишнее. " +
				  "Перед первым запуском сделайте предпросмотр." +
				  (ssh ? " Пароль SSH хранится только в памяти." : "");
			_warning.Visible = true;
		}
		else if (ssh)
		{
			_warning.Text = "Склад ничего не удаляет. Пароль SSH хранится только в памяти.";
			_warning.Visible = true;
		}
		else
		{
			_warning.Text = "";
			_warning.Visible = false;
		}
	}

	private void UpdateKeyVisibility()
	{
		var key = _sshAuth.SelectedIndex == 1;
		_sshKey.Enabled = key;
		_keyBrowse.Enabled = key;
	}

	private void PickFolder(TextBox field, string title)
	{
		using var dialog = new FolderBrowserDialog
		{
			Description = title,
			UseDescriptionForTitle = true,
			ShowNewFolderButton = true,
			SelectedPath = Directory.Exists(field.Text) ? field.Text : ""
		};

		if (dialog.ShowDialog(this) == DialogResult.OK)
			field.Text = dialog.SelectedPath;
	}

	private void PickKeyFile()
	{
		using var dialog = new OpenFileDialog
		{
			Title = "Выберите закрытый ключ OpenSSH",
			Filter = "Ключи OpenSSH|id_rsa;id_ed25519;id_ecdsa;*.pem|Все файлы|*.*",
			CheckFileExists = true
		};

		if (dialog.ShowDialog(this) == DialogResult.OK)
			_sshKey.Text = dialog.FileName;
	}

	private void OnSave(object? sender, EventArgs e)
	{
		ReadValues();

		var errors = _link.Validate().ToList();

		// Linux различает регистр, Windows — нет.
		var comparison = _link.TargetIsRemote
			? StringComparison.Ordinal
			: StringComparison.OrdinalIgnoreCase;

		var duplicate = _existing.FirstOrDefault(l => l.Id != _link.Id &&
			string.Equals(l.TargetIdentity, _link.TargetIdentity, comparison));

		if (duplicate is not null)
			errors.Add($"Эта sync-папка уже используется связью «{duplicate.Name}».");

		if (errors.Count > 0)
		{
			MessageBox.Show(this, string.Join(Environment.NewLine, errors), "Проверьте настройки",
				MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}

		DialogResult = DialogResult.OK;
		Close();
	}

	private void ReadValues()
	{
		_link.Name = _name.Text.Trim();
		_link.Kind = SelectedKind;
		_link.MasterPath = _master.Text.Trim();
		_link.TargetPath = _target.Text.Trim();
		_link.Mode = _mode.SelectedIndex == 1 ? SyncMode.Mirror : SyncMode.Store;
		_link.Enabled = _enabled.Checked;
		_link.SyncOnStartup = _onStartup.Checked;
		_link.StrictHash = _strict.Checked;
		_link.UseRecycleBin = _recycle.Checked;
		_link.SshHost = _sshHost.Text.Trim();
		_link.SshPort = (int)_sshPort.Value;
		_link.SshUsername = _sshUser.Text.Trim();
		_link.SshAuth = _sshAuth.SelectedIndex == 1 ? SshAuthMode.PrivateKey : SshAuthMode.Password;
		_link.SshKeyPath = _sshKey.Text.Trim();

		// Отпечаток принадлежит конкретному host:port. При смене сервера
		// старый пин недействителен — иначе первая же синхронизация
		// заблокируется как подмена ключа.
		var hostChanged =
			!string.Equals(_link.SshHost, _originalSshHost, StringComparison.OrdinalIgnoreCase) ||
			_link.SshPort != _originalSshPort;

		if (hostChanged)
		{
			_link.HostKeyAlgorithm = "";
			_link.HostKeyFingerprint = "";
			_sshFingerprint.Text = "";
		}
		else
		{
			_link.HostKeyFingerprint = _sshFingerprint.Text.Trim();

			// Пустой отпечаток означает TOFU: алгоритм от старого ключа не нужен.
			if (_link.HostKeyFingerprint.Length == 0)
				_link.HostKeyAlgorithm = "";
		}
		_link.ExcludePatterns = _excludes.Lines
			.Select(line => line.Trim())
			.Where(line => line.Length > 0)
			.ToList();

		if (string.IsNullOrWhiteSpace(_link.Name))
		{
			var folderName = _link.TargetIsRemote
				? SshPath.Name(_link.TargetPath)
				: Path.GetFileName(SyncLink.Normalize(_link.TargetPath));
			_link.Name = string.IsNullOrEmpty(folderName) ? "Новая связь" : folderName;
		}
	}
}
