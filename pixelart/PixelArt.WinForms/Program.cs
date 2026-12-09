namespace PixelArt.WinForms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        System.Windows.Forms.Application.Run(new EditorForm(args.FirstOrDefault()));
    }
}
