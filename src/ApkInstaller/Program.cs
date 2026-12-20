using System.Windows.Forms;

namespace ApkInstaller;

internal static class Program
{
    /// <summary>
    /// 应用程序入口点。
    /// </summary>
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.Run(new Views.MainForm());
    }
}
