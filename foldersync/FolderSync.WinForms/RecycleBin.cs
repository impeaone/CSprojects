using System.Runtime.InteropServices;

namespace FolderSync.WinForms;

// Удаление в корзину через оболочку Windows (без NuGet и без System.Drawing).
// Нужно только для режима «Зеркало» с локальной sync-папкой: «Склад» ничего
// не удаляет, а на SSH-цели корзины нет — там удаление идёт напрямую.
internal static class RecycleBin
{
	private const uint FoDelete = 3;
	private const ushort FofSilent = 0x0004;
	private const ushort FofNoConfirmation = 0x0010;
	private const ushort FofAllowUndo = 0x0040;
	private const ushort FofNoErrorUi = 0x0400;

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct ShFileOperation
	{
		public IntPtr hwnd;
		public uint wFunc;
		public string pFrom;
		public string? pTo;
		public ushort fFlags;
		[MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
		public IntPtr hNameMappings;
		public string? lpszProgressTitle;
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHFileOperation(ref ShFileOperation operation);

	public static bool TryDelete(string path)
	{
		if (!File.Exists(path))
			return false;

		var operation = new ShFileOperation
		{
			wFunc = FoDelete,
			// Оболочке нужен список с двойным нулём на конце.
			pFrom = path + '\0',
			fFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi
		};

		return SHFileOperation(ref operation) == 0 && !operation.fAnyOperationsAborted;
	}
}
