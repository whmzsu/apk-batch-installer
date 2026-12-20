using System.Windows.Forms;

namespace ApkInstaller;

internal static class Program
{
    /// <summary>
    /// 应用程序入口点。
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        // DPI 感知必须在 EnableVisualStyles() 与创建任何窗口之前设置，
        // 否则 SetHighDpiMode 会被运行时忽略，高缩放下界面会模糊/错位。
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 未处理异常统一兜底：WinForms 默认会弹「继续 / 退出」原始异常对话框，
        // 长期无人值守时既挡住界面又看不出原因。这里改为写 error.log + 界面日志一行。
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportUnhandled("界面线程", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            ReportUnhandled("后台线程", e.ExceptionObject as Exception ??
                new Exception(e.ExceptionObject?.ToString() ?? "未知错误"));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ReportUnhandled("后台任务", e.Exception);
            e.SetObserved();
        };

        // 开机自启（--tray）静默启动：不弹主窗口，只留托盘图标，后台自动更新照常运行。
        var startInTray = Array.Exists(args, a =>
            string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
        Application.Run(new Views.MainForm(startInTray));
    }

    /// <summary>把完整堆栈落到 exe 同目录 error.log，并在主界面日志区留一行提示。</summary>
    private static void ReportUnhandled(string source, Exception ex)
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "error.log");
            var entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex}{Environment.NewLine}";
            // 异常日志也要有上界：超过 512 KB 时只保留尾部 256 KB，避免异常风暴撑爆磁盘
            var existing = File.Exists(file) ? File.ReadAllText(file) : "";
            if (existing.Length > 512 * 1024) existing = existing[^(256 * 1024)..];
            File.WriteAllText(file, existing + entry);
        }
        catch { /* 日志写不了也不能让兜底逻辑再抛一次 */ }

        try
        {
            var main = Application.OpenForms.OfType<Views.MainForm>().FirstOrDefault();
            if (main == null || main.IsDisposed) return;
            if (main.InvokeRequired)
            {
                try { main.BeginInvoke(new Action(() => main.ReportInternalError(ex))); }
                catch (InvalidOperationException) { }
            }
            else main.ReportInternalError(ex);
        }
        catch { /* 窗体正在关闭 */ }
    }
}
