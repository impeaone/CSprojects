using System.Diagnostics;
using FolderSync.Core;

namespace FolderSync.WinForms;

// Главное окно: список связей, журнал и управление синхронизацией.
// Все операции с диском идут в фоне, UI блокируется на время прогона.
internal sealed class MainForm : Form
{
	private readonly LinkStore _linkStore = new(AppPaths.LinksFile);
	private readonly ManifestStore _manifestStore = new(AppPaths.ManifestsDirectory);
	private readonly SettingsStore _settingsStore = new(AppPaths.SettingsFile);
	private readonly SshCredentialCache _sshCredentials = new();

	private readonly DataGridView _grid = new();
	private readonly TextBox _log = new();
	private readonly SplitContainer _split = new();
	private readonly System.Windows.Forms.Timer _timer = new();

	private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
	private readonly ToolStripProgressBar _progress = new() { Visible = false, AutoSize = false, Size = new Size(240, 16) };
	private readonly ToolStripButton _cancel = new("Отмена") { Enabled = false };

	private ToolStripButton _addButton = null!;
	private ToolStripButton _editButton = null!;
	private ToolStripButton _deleteButton = null!;
	private ToolStripButton _syncButton = null!;
	private ToolStripButton _syncAllButton = null!;
	private ToolStripButton _previewButton = null!;
	private ToolStripLabel _intervalLabel = null!;

	private List<SyncLink> _links = new();
	private AppSettings _settings = new();
	private CancellationTokenSource? _cts;
	private bool _busy;

	public MainForm()
	{
		try
		{
			Directory.CreateDirectory(AppPaths.DataDirectory);
			Directory.CreateDirectory(AppPaths.ManifestsDirectory);
		}
		catch
		{
			// Если папку данных создать нельзя, приложение всё равно запустится:
			// ошибки проявятся при сохранении, там их и покажем.
		}

		Text = "FolderSync";
		ClientSize = new Size(1100, 700);
		MinimumSize = new Size(880, 520);
		StartPosition = FormStartPosition.CenterScreen;
		AutoScaleMode = AutoScaleMode.Dpi;
		AllowDrop = true;

		_settings = _settingsStore.Load();
		_links = _linkStore.Load();

		var menu = BuildMenu();
		var toolbar = BuildToolbar();
		var status = BuildStatus();
		BuildGrid();
		BuildLog();

		_split.Dock = DockStyle.Fill;
		_split.Orientation = Orientation.Horizontal;
		_split.FixedPanel = FixedPanel.Panel2;
		_split.SplitterWidth = 6;
		_split.Panel1.Controls.Add(_grid);
		_split.Panel2.Controls.Add(_log);
		_split.Panel2MinSize = 60;

		// Порядок добавления задаёт порядок докинга: fill, низ, верх, меню.
		Controls.Add(_split);
		Controls.Add(status);
		Controls.Add(toolbar);
		Controls.Add(menu);
		MainMenuStrip = menu;

		_timer.Tick += async (_, _) =>
		{
			if (!_busy)
				await SyncAllAsync(auto: true);
		};

		_cancel.Click += (_, _) =>
		{
			_cts?.Cancel();
			_status.Text = "Отмена…";
		};

		_grid.CellContentClick += OnCellContentClick;
		_grid.CellDoubleClick += OnCellDoubleClick;
		_grid.KeyDown += OnGridKeyDown;
		_grid.SelectionChanged += (_, _) => UpdateButtons();

		DragEnter += OnDragEnter;
		DragDrop += OnDragDrop;

		RefreshGrid();
		ApplyTimer();
		Shown += OnShown;
	}

	// ---------- Интерфейс ----------

	private MenuStrip BuildMenu()
	{
		var menu = new MenuStrip();

		var file = new ToolStripMenuItem("&Файл");
		file.DropDownItems.Add(Item("Настройки…", EditSettings));
		file.DropDownItems.Add(new ToolStripSeparator());
		file.DropDownItems.Add(Item("Выход", Close));

		var links = new ToolStripMenuItem("&Связи");
		links.DropDownItems.Add(Item("Добавить…", () => AddLink(), Keys.Control | Keys.N));
		links.DropDownItems.Add(Item("Изменить…", EditSelectedLink, Keys.Control | Keys.E));
		links.DropDownItems.Add(Item("Удалить…", DeleteSelectedLink, Keys.Control | Keys.Delete));
		links.DropDownItems.Add(new ToolStripSeparator());
		links.DropDownItems.Add(Item("Синхронизировать", () => _ = SyncSelectedAsync(), Keys.Control | Keys.R));
		links.DropDownItems.Add(Item("Предпросмотр…", () => _ = PreviewSelectedAsync(), Keys.Control | Keys.P));
		links.DropDownItems.Add(Item("Синхронизировать все", () => _ = SyncAllAsync(), Keys.F5));

		var folders = new ToolStripMenuItem("Папки");
		folders.DropDownItems.Add(Item("Открыть мастер", OpenMasterFolder));
		folders.DropDownItems.Add(Item("Открыть sync-папку", OpenTargetFolder));

		var help = new ToolStripMenuItem("&Справка");
		help.DropDownItems.Add(Item("Как это работает", ShowHelp));

		menu.Items.AddRange([file, links, folders, help]);
		return menu;
	}

	private ToolStrip BuildToolbar()
	{
		var toolbar = new ToolStrip
		{
			GripStyle = ToolStripGripStyle.Hidden,
			Padding = new Padding(6, 2, 6, 2)
		};

		_addButton = ToolButton("Добавить", "Новая связь (Ctrl+N)", () => AddLink());
		_editButton = ToolButton("Изменить", "Изменить связь (Ctrl+E)", EditSelectedLink);
		_deleteButton = ToolButton("Удалить", "Удалить связь (Ctrl+Delete)", DeleteSelectedLink);
		_syncButton = ToolButton("Синхронизировать", "Синхронизировать выбранную связь (Ctrl+R)", () => _ = SyncSelectedAsync());
		_previewButton = ToolButton("Предпросмотр", "Показать план без изменений (Ctrl+P)", () => _ = PreviewSelectedAsync());
		_syncAllButton = ToolButton("Синхронизировать все", "Синхронизировать все включённые связи (F5)", () => _ = SyncAllAsync());

		_intervalLabel = new ToolStripLabel
		{
			Alignment = ToolStripItemAlignment.Right,
			ForeColor = Color.FromArgb(90, 90, 90)
		};

		toolbar.Items.AddRange(
		[
			_addButton, _editButton, _deleteButton,
			new ToolStripSeparator(),
			_syncButton, _previewButton, _syncAllButton,
			_intervalLabel
		]);

		return toolbar;
	}

	private StatusStrip BuildStatus()
	{
		var status = new StatusStrip();
		status.Items.AddRange([_status, _progress, _cancel]);
		return status;
	}

	private void BuildGrid()
	{
		_grid.Dock = DockStyle.Fill;
		_grid.BackgroundColor = Color.White;
		_grid.BorderStyle = BorderStyle.None;
		_grid.AllowUserToAddRows = false;
		_grid.AllowUserToDeleteRows = false;
		_grid.AllowUserToResizeRows = false;
		_grid.RowHeadersVisible = false;
		_grid.MultiSelect = false;
		_grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
		_grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
		_grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
		_grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(246, 248, 250);
		_grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(208, 226, 245);
		_grid.DefaultCellStyle.SelectionForeColor = Color.Black;
		_grid.RowTemplate.Height = 26;

		_grid.Columns.Add(new DataGridViewCheckBoxColumn
		{
			Name = "enabled",
			HeaderText = "Вкл",
			Width = 42,
			AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
			ReadOnly = true,
			SortMode = DataGridViewColumnSortMode.NotSortable
		});
		_grid.Columns.Add(TextColumn("name", "Название", 14));
		_grid.Columns.Add(TextColumn("master", "Мастер", 26));
		_grid.Columns.Add(TextColumn("target", "sync-папка", 26));
		_grid.Columns.Add(TextColumn("mode", "Режим", 8));
		_grid.Columns.Add(TextColumn("last", "Последняя", 13));
		_grid.Columns.Add(TextColumn("status", "Статус", 20));
	}

	private static DataGridViewTextBoxColumn TextColumn(string name, string header, float weight) => new()
	{
		Name = name,
		HeaderText = header,
		FillWeight = weight,
		SortMode = DataGridViewColumnSortMode.NotSortable,
		ReadOnly = true
	};

	private void BuildLog()
	{
		_log.Multiline = true;
		_log.ReadOnly = true;
		_log.Dock = DockStyle.Fill;
		_log.BorderStyle = BorderStyle.None;
		_log.BackColor = Color.FromArgb(28, 32, 36);
		_log.ForeColor = Color.Gainsboro;
		_log.Font = new Font("Consolas", 9f);
		_log.ScrollBars = ScrollBars.Both;
		_log.WordWrap = false;
	}

	private static ToolStripButton ToolButton(string text, string tooltip, Action action)
	{
		var button = new ToolStripButton(text)
		{
			ToolTipText = tooltip,
			DisplayStyle = ToolStripItemDisplayStyle.Text
		};
		button.Click += (_, _) => action();
		return button;
	}

	private static ToolStripMenuItem Item(string text, Action action, Keys shortcut = Keys.None)
	{
		var item = new ToolStripMenuItem(text) { ShortcutKeys = shortcut };
		item.Click += (_, _) => action();
		return item;
	}

	// ---------- Список связей ----------

	private SyncLink? SelectedLink => _grid.CurrentRow?.Tag as SyncLink;

	private void RefreshGrid()
	{
		var selectedId = SelectedLink?.Id;

		_grid.Rows.Clear();

		foreach (var link in _links)
		{
			var index = _grid.Rows.Add(
				link.Enabled,
				link.Name,
				link.MasterDisplay,
				link.TargetDisplay,
				link.Mode.ToRussian(),
				FormatLastSync(link),
				link.LastStatus ?? "");

			var row = _grid.Rows[index];
			row.Tag = link;

			if (!link.Enabled)
				row.DefaultCellStyle.ForeColor = Color.Gray;
		}

		if (selectedId is not null)
			SelectLink(selectedId);
		else if (_grid.Rows.Count > 0)
			_grid.CurrentCell = _grid.Rows[0].Cells[1];

		UpdateButtons();
	}

	private void SelectLink(string id)
	{
		foreach (DataGridViewRow row in _grid.Rows)
		{
			if (row.Tag is SyncLink link && link.Id == id)
			{
				_grid.CurrentCell = row.Cells[1];
				return;
			}
		}
	}

	private void SelectLink(SyncLink link) => SelectLink(link.Id);

	private static string FormatLastSync(SyncLink link) =>
		link.LastSyncUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "—";

	private void UpdateButtons()
	{
		var hasSelection = SelectedLink is not null;

		_addButton.Enabled = !_busy;
		_editButton.Enabled = !_busy && hasSelection;
		_deleteButton.Enabled = !_busy && hasSelection;
		_syncButton.Enabled = !_busy && hasSelection;
		_previewButton.Enabled = !_busy && hasSelection;
		_syncAllButton.Enabled = !_busy && _links.Any(l => l.Enabled);
	}

	private void OnCellContentClick(object? sender, DataGridViewCellEventArgs e)
	{
		if (e.RowIndex < 0 || e.ColumnIndex != 0)
			return;
		if (_grid.Rows[e.RowIndex].Tag is not SyncLink link || _busy)
			return;

		link.Enabled = !link.Enabled;
		_grid.Rows[e.RowIndex].Cells[0].Value = link.Enabled;
		_grid.Rows[e.RowIndex].DefaultCellStyle.ForeColor = link.Enabled ? Color.Black : Color.Gray;
		SaveLinks();
		UpdateButtons();
	}

	private void OnCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
	{
		if (e.RowIndex >= 0 && e.ColumnIndex != 0)
			EditSelectedLink();
	}

	private void OnGridKeyDown(object? sender, KeyEventArgs e)
	{
		switch (e.KeyCode)
		{
			case Keys.Delete:
				DeleteSelectedLink();
				e.Handled = true;
				break;
			case Keys.Enter:
				EditSelectedLink();
				e.Handled = true;
				break;
			case Keys.Space:
				if (SelectedLink is { } link && !_busy)
				{
					link.Enabled = !link.Enabled;
					SaveLinks();
					RefreshGrid();
				}
				e.Handled = true;
				break;
		}
	}

	private void AddLink(string? initialMaster = null)
	{
		if (_busy)
			return;

		using var dialog = new LinkDialog(null, _links, initialMaster);
		if (dialog.ShowDialog(this) != DialogResult.OK)
			return;

		_links.Add(dialog.Link);
		SaveLinks();
		RefreshGrid();
		SelectLink(dialog.Link);
		Log($"Добавлена связь «{dialog.Link.Name}».");
	}

	private void EditSelectedLink()
	{
		if (_busy || SelectedLink is not { } link)
			return;

		using var dialog = new LinkDialog(link, _links);
		if (dialog.ShowDialog(this) != DialogResult.OK)
			return;

		var index = _links.IndexOf(link);
		if (index < 0)
			return;

		_links[index] = dialog.Link;
		SaveLinks();
		RefreshGrid();
		SelectLink(dialog.Link);
		Log($"Связь «{dialog.Link.Name}» изменена.");
	}

	private void DeleteSelectedLink()
	{
		if (_busy || SelectedLink is not { } link)
			return;

		var answer = MessageBox.Show(this,
			$"Удалить связь «{link.Name}»?\n\nФайлы на диске не трогаются, удаляется только настройка.",
			"FolderSync", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
		if (answer != DialogResult.Yes)
			return;

		_links.Remove(link);
		_manifestStore.Delete(link.Id);
		SaveLinks();
		RefreshGrid();
		Log($"Связь «{link.Name}» удалена.");
	}

	private void SaveLinks()
	{
		try
		{
			_linkStore.Save(_links);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Log("Не удалось сохранить связи: " + ex.Message);
			MessageBox.Show(this, "Не удалось сохранить список связей:\n" + ex.Message,
				"FolderSync", MessageBoxButtons.OK, MessageBoxIcon.Error);
		}
	}

	// ---------- Синхронизация ----------

	private async Task SyncAllAsync(bool auto = false)
	{
		if (_busy)
			return;

		var links = _links.Where(l => l.Enabled).ToList();
		if (links.Count == 0)
		{
			if (!auto)
			{
				MessageBox.Show(this, "Нет включённых связей.", "Синхронизация",
					MessageBoxButtons.OK, MessageBoxIcon.Information);
			}

			return;
		}

		await SyncLinksAsync(links, auto);
	}

	private async Task SyncSelectedAsync()
	{
		if (_busy || SelectedLink is not { } link)
			return;

		await SyncLinksAsync([link], auto: false);
	}

	private async Task PreviewSelectedAsync()
	{
		if (_busy || SelectedLink is not { } link)
			return;

		using var cts = new CancellationTokenSource();
		_cts = cts;
		SetBusy(true);

		SyncResult result;
		try
		{
			_status.Text = "Предпросмотр: " + link.Name;
			var outcome = await SyncOneAsync(link, dryRun: true, interactive: true, cts.Token);
			result = outcome.Result;
		}
		catch (OperationCanceledException)
		{
			Log("Предпросмотр отменён.");
			return;
		}
		catch (Exception ex)
		{
			Log("Ошибка предпросмотра: " + ex.Message);
			MessageBox.Show(this, ex.Message, "Предпросмотр",
				MessageBoxButtons.OK, MessageBoxIcon.Error);
			return;
		}
		finally
		{
			_cts = null;
			SetBusy(false);
		}

		using var dialog = new PreviewDialog(link, result);
		if (dialog.ShowDialog(this) == DialogResult.OK)
			await SyncLinksAsync([link], auto: false);
	}

	private async Task SyncLinksAsync(IReadOnlyList<SyncLink> links, bool auto)
	{
		if (_busy || links.Count == 0)
			return;

		using var cts = new CancellationTokenSource();
		_cts = cts;
		SetBusy(true);

		var started = Stopwatch.StartNew();
		Log(auto
			? $"Автоматическая синхронизация: связей {links.Count}."
			: $"Синхронизация: связей {links.Count}.");

		var copied = 0;
		var updated = 0;
		var deleted = 0;
		var errors = 0;

		try
		{
			for (var i = 0; i < links.Count; i++)
			{
				if (cts.IsCancellationRequested)
					break;

				var link = links[i];
				_status.Text = $"Связь {i + 1} из {links.Count}: {link.Name}";

				try
				{
					var outcome = await SyncOneAsync(link, dryRun: false, interactive: !auto, cts.Token);
					var result = outcome.Result;

					copied += result.Copied;
					updated += result.Updated;
					deleted += result.Deleted;
					errors += result.Errors;
					LogResult(link, result);

					try
					{
						_manifestStore.Save(link.Id, result.Manifest);
					}
					catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
					{
						Log($"Не удалось сохранить манифест «{link.Name}»: {ex.Message}");
					}

					link.LastSyncUtc = DateTime.UtcNow;
					link.LastStatus = result.Summary;
					SaveLinks();
					RefreshGrid();

					if (result.Cancelled)
					{
						Log("Синхронизация отменена.");
						break;
					}
				}
				catch (OperationCanceledException) when (!cts.IsCancellationRequested)
				{
					Log($"Связь «{link.Name}»: ввод пароля или подтверждение ключа отменены.");
				}
				catch (OperationCanceledException)
				{
					Log("Синхронизация отменена.");
					break;
				}
				catch (InvalidOperationException ex) when (auto)
				{
					// Автосинхронизация не показывает окна: связь просто пропускается.
					Log($"Связь «{link.Name}» пропущена: {ex.Message}");
				}
				catch (Exception ex)
				{
					errors++;
					Log($"Связь «{link.Name}»: ошибка — {ex.Message}");
					link.LastSyncUtc = DateTime.UtcNow;
					link.LastStatus = "ошибка: " + ex.Message;
					SaveLinks();
					RefreshGrid();

					if (!auto)
					{
						MessageBox.Show(this, ex.Message, "Синхронизация — " + link.Name,
							MessageBoxButtons.OK, MessageBoxIcon.Error);
					}
				}
			}
		}
		catch (OperationCanceledException)
		{
			Log("Синхронизация отменена.");
		}
		catch (Exception ex)
		{
			Log("Ошибка: " + ex.Message);
			if (!auto)
			{
				MessageBox.Show(this, ex.Message, "Синхронизация",
					MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}
		finally
		{
			_cts = null;
			SetBusy(false);
			_status.Text = $"Готово: скопировано {copied}, обновлено {updated}, " +
				$"удалено {deleted}, ошибок {errors}, {started.Elapsed.TotalSeconds:0.0} с";
			Log($"Итог: скопировано {copied}, обновлено {updated}, удалено {deleted}, " +
				$"ошибок {errors}, {started.Elapsed.TotalSeconds:0.0} с.");
		}
	}

	private async Task<(SyncResult Result, HostKeyInfo? NewHostKey)> SyncOneAsync(
		SyncLink link, bool dryRun, bool interactive, CancellationToken cancellationToken)
	{
		var credentials = ResolveCredentials(link, interactive);

		// Автозапуск не показывает окон: неподтверждённый ключ сервера
		// пропускаем без сетевой попытки, пока пользователь не запустит вручную.
		if (!interactive && link.UsesSsh && !SshHostKey.LooksValid(link.HostKeyFingerprint))
		{
			throw new InvalidOperationException(
				"ключ SSH-сервера ещё не подтверждён. Запустите синхронизацию вручную.");
		}

		var manifest = _manifestStore.Load(link.Id);

		var outcome = await RunOnceAsync(link, credentials, manifest, dryRun, interactive, cancellationToken);
		SaveHostKey(link, outcome.NewHostKey);

		// Сервер отклонил вход — возможно, пароль сменился. Убираем секрет из
		// памяти и в ручном режиме один раз спрашиваем заново.
		if (outcome.Result.AuthenticationFailed && link.UsesSsh)
		{
			_sshCredentials.Remove(link);

			if (!interactive)
			{
				Log($"Связь «{link.Name}»: SSH-сервер отклонил вход. " +
					"Пароль будет запрошен при ручном запуске.");
			}
			else
			{
				Log($"Связь «{link.Name}»: SSH-сервер отклонил вход, запрашиваю данные заново.");
				credentials = PromptSshCredentials(link);
				if (credentials is null)
					throw new OperationCanceledException("Ввод пароля SSH отменён.");

				_sshCredentials.Set(link, credentials);
				outcome = await RunOnceAsync(link, credentials, manifest, dryRun, interactive,
					cancellationToken);
				SaveHostKey(link, outcome.NewHostKey);

				if (outcome.Result.AuthenticationFailed)
				{
					_sshCredentials.Remove(link);
					Log($"Связь «{link.Name}»: вход снова отклонён, данные не сохранены.");
				}
			}
		}

		return outcome;
	}

	// TOFU: сохраняем подтверждённый ключ сразу после попытки, чтобы повторный
	// ввод пароля не требовал подтверждать тот же ключ ещё раз.
	private void SaveHostKey(SyncLink link, HostKeyInfo? hostKey)
	{
		if (hostKey is null)
			return;

		if (string.Equals(link.HostKeyFingerprint, hostKey.Fingerprint, StringComparison.Ordinal) &&
			string.Equals(link.HostKeyAlgorithm, hostKey.Algorithm, StringComparison.OrdinalIgnoreCase))
		{
			return;
		}

		link.HostKeyAlgorithm = hostKey.Algorithm;
		link.HostKeyFingerprint = hostKey.Fingerprint;
		SaveLinks();
	}

	private SshCredentials? ResolveCredentials(SyncLink link, bool interactive)
	{
		if (!link.UsesSsh)
			return null;

		if (_sshCredentials.TryGet(link, out var credentials))
			return credentials;

		if (!interactive)
		{
			throw new InvalidOperationException(
				"нужен пароль SSH. Запустите синхронизацию вручную — пароль хранится только в памяти.");
		}

		credentials = PromptSshCredentials(link);
		if (credentials is null)
			throw new OperationCanceledException("Ввод пароля SSH отменён.");

		_sshCredentials.Set(link, credentials);
		return credentials;
	}

	private Task<(SyncResult Result, HostKeyInfo? NewHostKey)> RunOnceAsync(
		SyncLink link,
		SshCredentials? credentials,
		SyncManifest? manifest,
		bool dryRun,
		bool interactive,
		CancellationToken cancellationToken)
	{
		var progress = new Progress<SyncProgress>(OnProgress);
		var hostKeyPrompt = interactive ? new Func<HostKeyInfo, bool>(ConfirmHostKey) : null;

		return Task.Run(() =>
		{
			using var ssh = link.UsesSsh
				? SshFileSystem.ForLink(link, credentials!, hostKeyPrompt)
				: null;

			IFileSystem master = link.MasterIsRemote
				? ssh!
				: new LocalFileSystem(link.MasterPath);
			IFileSystem target = link.TargetIsRemote
				? ssh!
				: new LocalFileSystem(link.TargetPath);

			var engine = new SyncEngine(master, target,
				link.UseRecycleBin && !link.TargetIsRemote ? RecycleBin.TryDelete : null);

			var result = engine.Run(link, manifest, progress, cancellationToken, dryRun);
			return (Result: result, NewHostKey: ssh?.HostKey);
		}, cancellationToken);
	}

	private SshCredentials? PromptSshCredentials(SyncLink link)
	{
		using var dialog = new SshCredentialsDialog(link);
		return dialog.ShowDialog(this) == DialogResult.OK ? dialog.Credentials : null;
	}

	// Вызывается из фонового потока при первом подключении к серверу.
	private bool ConfirmHostKey(HostKeyInfo info)
	{
		if (IsDisposed || !IsHandleCreated)
			return false;

		if (InvokeRequired)
		{
			try
			{
				return (bool)Invoke(new Func<HostKeyInfo, bool>(ConfirmHostKey), info);
			}
			catch (ObjectDisposedException)
			{
				return false;
			}
			catch (InvalidOperationException)
			{
				return false;
			}
		}

		var text =
			$"Сервер: {info.Host}:{info.Port}{Environment.NewLine}" +
			$"Алгоритм: {info.Algorithm}{Environment.NewLine}" +
			$"Отпечаток: {info.Fingerprint}{Environment.NewLine}{Environment.NewLine}" +
			"Доверять этому ключу? Отпечаток будет сохранён в настройках связи. " +
			"При смене ключа синхронизация будет заблокирована.";

		return MessageBox.Show(this, text, "Проверка ключа SSH",
			MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
	}

	private void OnProgress(SyncProgress progress)
	{
		switch (progress.Phase)
		{
			case SyncPhase.Scanning:
				_progress.Style = ProgressBarStyle.Marquee;
				_status.Text = "Сканирование: " + (progress.CurrentPath ?? "");
				break;

			case SyncPhase.Hashing:
				SetPercent(progress);
				_status.Text = $"Хеширование: {progress.CurrentPath}" +
					(progress.TotalFiles > 0 ? $" ({progress.ProcessedFiles}/{progress.TotalFiles})" : "");
				break;

			case SyncPhase.Applying:
				SetPercent(progress);
				_status.Text = "Синхронизация: " + (progress.CurrentPath ?? "");
				break;

			case SyncPhase.Completed:
				_progress.Style = ProgressBarStyle.Continuous;
				_progress.Value = _progress.Maximum;
				break;
		}
	}

	private void SetPercent(SyncProgress progress)
	{
		_progress.Style = ProgressBarStyle.Continuous;

		var percent = progress.TotalBytes > 0
			? (int)Math.Clamp(progress.ProcessedBytes * 100 / progress.TotalBytes, 0, 100)
			: 0;

		_progress.Value = Math.Clamp(percent * _progress.Maximum / 100, _progress.Minimum, _progress.Maximum);
	}

	private void SetBusy(bool busy)
	{
		_busy = busy;
		_cancel.Enabled = busy;
		_progress.Visible = busy;
		UseWaitCursor = busy;

		if (!busy)
		{
			_progress.Style = ProgressBarStyle.Continuous;
			_progress.Value = 0;
		}

		UpdateButtons();
	}

	private void LogResult(SyncLink link, SyncResult result)
	{
		var suffix = result.Cancelled ? " (отменено)" : "";
		Log($"{link.Name}: {result.Summary}{suffix} за {result.Elapsed.TotalSeconds:0.0} с.");

		foreach (var message in result.Messages.Take(20))
			Log("   " + message);

		if (result.Messages.Count > 20)
			Log($"   … ещё {result.Messages.Count - 20} сообщений");
	}

	// ---------- Прочее ----------

	private void OnShown(object? sender, EventArgs e)
	{
		try
		{
			_split.SplitterDistance = Math.Max(120, _split.Height - 190);
		}
		catch
		{
			// Маленькое окно — оставляем размер по умолчанию.
		}

		if (_linkStore.LastError is not null)
		{
			MessageBox.Show(this, "Не удалось прочитать links.json:\n" + _linkStore.LastError,
				"FolderSync", MessageBoxButtons.OK, MessageBoxIcon.Warning);
		}

		Log($"Загружено связей: {_links.Count}.");

		var startup = _links.Where(l => l.Enabled && l.SyncOnStartup).ToList();
		if (startup.Count > 0)
			_ = SyncLinksAsync(startup, auto: true);
	}

	private void ApplyTimer()
	{
		_timer.Stop();

		if (_settings.IntervalHours > 0)
		{
			_timer.Interval = Math.Clamp(_settings.IntervalHours, 1, 168) * 3_600_000;
			_timer.Start();
		}

		_intervalLabel.Text = _settings.IntervalHours > 0
			? $"Авто: каждые {_settings.IntervalHours} ч"
			: "Авто: выключено";
	}

	private void EditSettings()
	{
		using var dialog = new SettingsDialog(_settings.IntervalHours);
		if (dialog.ShowDialog(this) != DialogResult.OK)
			return;

		_settings.IntervalHours = dialog.IntervalHours;

		try
		{
			_settingsStore.Save(_settings);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			MessageBox.Show(this, "Не удалось сохранить настройки:\n" + ex.Message,
				"FolderSync", MessageBoxButtons.OK, MessageBoxIcon.Error);
		}

		ApplyTimer();
		Log(_settings.IntervalHours > 0
			? $"Интервал автосинхронизации: {_settings.IntervalHours} ч."
			: "Автосинхронизация выключена.");
	}

	private void OpenMasterFolder()
	{
		if (SelectedLink is not { } link)
			return;

		if (link.MasterIsRemote)
		{
			MessageBox.Show(this, "Мастер находится на SSH-сервере — откройте его на сервере:\n" +
				link.MasterDisplay, "FolderSync", MessageBoxButtons.OK, MessageBoxIcon.Information);
			return;
		}

		OpenFolder(link.MasterPath);
	}

	private void OpenTargetFolder()
	{
		if (SelectedLink is not { } link)
			return;

		if (link.TargetIsRemote)
		{
			MessageBox.Show(this, "sync-папка находится на SSH-сервере — откройте её на сервере:\n" +
				link.TargetDisplay, "FolderSync", MessageBoxButtons.OK, MessageBoxIcon.Information);
			return;
		}

		OpenFolder(link.TargetPath);
	}

	private void OpenFolder(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
			return;

		if (!Directory.Exists(path))
		{
			MessageBox.Show(this, "Папка не найдена:\n" + path, "FolderSync",
				MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}

		try
		{
			Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, "Не удалось открыть папку:\n" + ex.Message, "FolderSync",
				MessageBoxButtons.OK, MessageBoxIcon.Error);
		}
	}

	private void ShowHelp()
	{
		MessageBox.Show(this,
			"FolderSync — односторонняя синхронизация папок.\n\n" +
			"• Каждая связь: папка-мастер → sync-папка. Мастер — источник истины.\n" +
			"• «Зеркало» (по умолчанию) удаляет лишнее, но только то, что положил сам синк\n" +
			"  и что никто не менял. Чужое и изменённое остаётся с пометкой конфликта.\n" +
			"• «Склад» только добавляет и обновляет. Удалённые в мастере файлы остаются.\n" +
			"• Зеркало работает и с SSH. Удаление на SSH-цели необратимо — без корзины;\n" +
			"  у локальной sync-папки можно включить корзину Windows.\n" +
			"• SSH: пароль или пароль ключа хранится только в памяти, ключ сервера\n" +
			"  подтверждается при первом подключении; .ppk и ssh-agent не поддерживаются.\n" +
			"• Строгая проверка считает SHA-256 всех файлов мастера при каждом запуске.\n" +
			"  Для SSH-мастера она по умолчанию выключена, иначе каждый запуск качает весь мастер.\n" +
			"• Синхронизация идёт по одной связи и по одному файлу.\n" +
			"• Перед первым зеркалом используйте «Предпросмотр».\n\n" +
			"Настройки: %AppData%\\FolderSync",
			"Как это работает", MessageBoxButtons.OK, MessageBoxIcon.Information);
	}

	private void Log(string message)
	{
		_log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
		_log.SelectionStart = _log.TextLength;
		_log.ScrollToCaret();
	}

	private void OnDragEnter(object? sender, DragEventArgs e)
	{
		if (!_busy && e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
			e.Effect = DragDropEffects.Copy;
	}

	private void OnDragDrop(object? sender, DragEventArgs e)
	{
		if (_busy)
			return;

		if (e.Data?.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths)
			return;

		if (Directory.Exists(paths[0]))
			AddLink(paths[0]);
		else
		{
			MessageBox.Show(this, "Перетащите папку-мастер, а не файл.", "FolderSync",
				MessageBoxButtons.OK, MessageBoxIcon.Information);
		}
	}
}
