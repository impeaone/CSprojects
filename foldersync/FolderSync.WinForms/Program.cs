namespace FolderSync.WinForms;

internal static class Program
{
	[STAThread]
	private static void Main()
	{
		// Один экземпляр: два одновременно идущих синка только мешают друг другу.
		using var mutex = new Mutex(initiallyOwned: true, "FolderSync.SingleInstance", out var created);
		if (!created)
		{
			MessageBox.Show("FolderSync уже запущен.", "FolderSync",
				MessageBoxButtons.OK, MessageBoxIcon.Information);
			return;
		}

		ApplicationConfiguration.Initialize();
		Application.Run(new MainForm());
	}
}
