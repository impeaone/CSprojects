namespace FolderSync.WinForms;

// Настройки приложения: пока только глобальный интервал фоновой синхронизации.
internal sealed class SettingsDialog : Form
{
	private readonly NumericUpDown _hours = new()
	{
		Minimum = 0,
		Maximum = 168,
		Width = 80,
		TextAlign = HorizontalAlignment.Right
	};

	public int IntervalHours => (int)_hours.Value;

	public SettingsDialog(int intervalHours)
	{
		Text = "Настройки";
		FormBorderStyle = FormBorderStyle.FixedDialog;
		StartPosition = FormStartPosition.CenterParent;
		ShowInTaskbar = false;
		MinimizeBox = false;
		MaximizeBox = false;
		AutoScaleMode = AutoScaleMode.Dpi;
		ClientSize = new Size(430, 170);

		var hint = new Label
		{
			Text = "0 — синхронизировать только вручную.\n" +
				"Таймер работает, пока приложение открыто. Если синхронизация\n" +
				"ещё идёт, следующий тик пропускается.",
			AutoSize = true,
			Location = new Point(16, 58),
			ForeColor = Color.FromArgb(90, 90, 90)
		};

		var caption = new Label
		{
			Text = "Интервал фоновой синхронизации, часы:",
			AutoSize = true,
			Location = new Point(16, 20)
		};

		_hours.Location = new Point(280, 17);
		_hours.Value = Math.Clamp(intervalHours, 0, 168);

		var buttons = new FlowLayoutPanel
		{
			FlowDirection = FlowDirection.RightToLeft,
			Dock = DockStyle.Bottom,
			Height = 46,
			Padding = new Padding(0, 8, 16, 0)
		};

		var ok = new Button { Text = "Сохранить", DialogResult = DialogResult.OK, AutoSize = true };
		var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
		buttons.Controls.AddRange([cancel, ok]);

		Controls.AddRange([caption, _hours, hint, buttons]);
		AcceptButton = ok;
		CancelButton = cancel;
	}
}
