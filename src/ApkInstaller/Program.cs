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
        // DPI 感知必须在 EnableVisualStyles() 与创建任何窗口之前设置，
        // 否则 SetHighDpiMode 会被运行时忽略，高缩放下界面会模糊/错位。
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Views.MainForm());
    }
}
