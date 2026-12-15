using FolderSync.Core;

namespace FolderSync.WinForms;

// Разовый запрос секрета. Ничего не сохраняет: результат уходит в SshCredentialCache.
internal sealed class SshCredentialsDialog : Form
{
	private readonly SyncLink _link;
	private readonly TextBox _secret = new()
	{
		UseSystemPasswordChar = true,
		Dock = DockStyle.Fill
	};

	public SshCredentialsDialog(SyncLink link)
	{
		_link = link;

		Text = "Пароль SSH";
		FormBorderStyle = FormBorderStyle.FixedDialog;
		StartPosition = FormStartPosition.CenterParent;
		ShowInTaskbar = false;
		MinimizeBox = false;
		MaximizeBox = false;
		AutoScaleMode = AutoScaleMode.Dpi;
		ClientSize = new Size(460, 190);

		var layout = new TableLayoutPanel
		{
			Dock = DockStyle.Fill,
			ColumnCount = 1,
			Padding = new Padding(16, 14, 16, 8)
		};

		var who = link.SshAuth == SshAuthMode.Password
			? $"Пароль для {link.SshUsername}@{link.SshHost}:{link.SshPort}"
			: $"Пароль ключа {Path.GetFileName(link.SshKeyPath)} (пусто, если ключ без пароля)";

		layout.Controls.Add(new Label
		{
			Text = who,
			AutoSize = true,
			MaximumSize = new Size(420, 0),
			Margin = new Padding(3, 3, 3, 8)
		});
		layout.Controls.Add(_secret);
		layout.Controls.Add(new Label
		{
			Text = "Секрет хранится только до закрытия программы и не записывается в links.json.",
			AutoSize = true,
			MaximumSize = new Size(420, 0),
			ForeColor = Color.FromArgb(100, 100, 100),
			Margin = new Padding(3, 8, 3, 3)
		});

		var buttons = new FlowLayoutPanel
		{
			Dock = DockStyle.Bottom,
			Height = 52,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Padding(0, 10, 12, 0)
		};

		var ok = new Button { Text = "Подключиться", AutoSize = true, DialogResult = DialogResult.OK };
		var cancel = new Button { Text = "Отмена", AutoSize = true, DialogResult = DialogResult.Cancel };
		buttons.Controls.AddRange([cancel, ok]);

		Controls.Add(layout);
		Controls.Add(buttons);
		AcceptButton = ok;
		CancelButton = cancel;
	}

	public SshCredentials Credentials => _link.SshAuth == SshAuthMode.Password
		? SshCredentials.ForPassword(_secret.Text)
		: SshCredentials.ForKey(_link.SshKeyPath, _secret.Text);
}
