using FolderSync.Core;

namespace FolderSync.WinForms;

// Показывает план синхронизации до его выполнения.
// Кнопка «Синхронизировать» доступна, только если есть что делать.
internal sealed class PreviewDialog : Form
{
	private const int MaxLines = 2000;

	public PreviewDialog(SyncLink link, SyncResult result)
	{
		Text = "Предпросмотр — " + link.Name;
		StartPosition = FormStartPosition.CenterParent;
		ShowInTaskbar = false;
		MinimizeBox = false;
		MaximizeBox = false;
		AutoScaleMode = AutoScaleMode.Dpi;
		ClientSize = new Size(880, 580);

		var header = new Label
		{
			Dock = DockStyle.Top,
			Height = 88,
			Padding = new Padding(12, 10, 12, 4),
			Text = BuildHeader(link, result)
		};

		var text = new RichTextBox
		{
			Dock = DockStyle.Fill,
			ReadOnly = true,
			WordWrap = false,
			BorderStyle = BorderStyle.None,
			BackColor = Color.FromArgb(248, 249, 250),
			Font = new Font("Consolas", 9.5f),
			Text = BuildBody(result)
		};

		var buttons = new FlowLayoutPanel
		{
			Dock = DockStyle.Bottom,
			Height = 54,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Padding(0, 10, 14, 0)
		};

		var close = new Button { Text = "Закрыть", AutoSize = true, DialogResult = DialogResult.Cancel };
		var run = new Button
		{
			Text = "Синхронизировать",
			AutoSize = true,
			Enabled = result.Plan?.HasChanges == true
		};
		run.Click += (_, _) =>
		{
			DialogResult = DialogResult.OK;
			Close();
		};

		buttons.Controls.AddRange([close, run]);
		Controls.Add(text);
		Controls.Add(buttons);
		Controls.Add(header);

		AcceptButton = run;
		CancelButton = close;
	}

	private static string BuildHeader(SyncLink link, SyncResult result)
	{
		var mode = link.Mode.ToRussian();
		var summary = result.Plan?.Summary ?? "план не построен";
		return $"Связь «{link.Name}»   ·   {mode}{Environment.NewLine}" +
			$"Мастер: {link.MasterDisplay}{Environment.NewLine}" +
			$"sync-папка: {link.TargetDisplay}{Environment.NewLine}" +
			$"План: {summary}";
	}

	private static string BuildBody(SyncResult result)
	{
		var lines = new List<string>();

		if (result.Plan is null)
		{
			lines.Add("План не построен.");
			return string.Join(Environment.NewLine, lines);
		}

		var actionable = result.Plan.Steps;

		if (actionable.Count == 0)
		{
			lines.Add("Изменений нет — всё уже синхронизировано.");
		}
		else
		{
			var shown = 0;
			foreach (var step in actionable)
			{
				if (shown >= MaxLines)
				{
					lines.Add($"… ещё {actionable.Count - shown} действий");
					break;
				}

				lines.Add(Prefix(step.Kind) + " " + step.RelativePath +
					(step.Detail is null ? "" : "   — " + step.Detail));
				shown++;
			}

			lines.Add("");
			lines.Add($"К копированию: {result.Plan.CopyBytes / 1024.0 / 1024.0:0.##} МБ.");
		}

		var problems = result.Messages.Count > 0
			? result.Messages
			: new List<string>();

		if (problems.Count > 0)
		{
			lines.Add("");
			lines.Add("Замечания:");
			foreach (var message in problems.Take(200))
				lines.Add("  " + message);
		}

		return string.Join(Environment.NewLine, lines);
	}

	private static string Prefix(SyncStepKind kind) => kind switch
	{
		SyncStepKind.CreateDirectory => "[папка]",
		SyncStepKind.CopyNew => "[+]    ",
		SyncStepKind.CopyChanged => "[~]    ",
		SyncStepKind.DeleteFile => "[-]    ",
		SyncStepKind.DeleteDirectory => "[-папка]",
		SyncStepKind.Conflict => "[!]    ",
		_ => "[=]    "
	};
}
