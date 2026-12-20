using System;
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

        // M1 基础可用阶段接入 MainForm 后启用
        // Application.Run(new Views.MainForm());
    }
}
