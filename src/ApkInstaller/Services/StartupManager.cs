using Microsoft.Win32;

namespace ApkInstaller.Services;

/// <summary>
/// 开机自启：写 HKCU\Software\Microsoft\Windows\CurrentVersion\Run（免管理员、只影响当前用户）。
/// 注册表读写之外的部分是纯函数，便于单测覆盖命令构造与解析。
/// </summary>
public static class StartupManager
{
    public const string AppName = "ApkInstaller";
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string TrayArgument = "--tray";

    /// <summary>构造自启命令；路径统一加引号，避免空格路径被截断。</summary>
    public static string BuildCommand(string exePath, bool startInTray = true)
    {
        var path = (exePath ?? "").Trim().Trim('"').Trim();
        return "\"" + path + "\"" + (startInTray ? " " + TrayArgument : "");
    }

    /// <summary>从自启命令里提取可执行文件路径（兼容带引号 / 不带引号 / 带参数）。</summary>
    public static string ExtractExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return "";
        var text = command.Trim();
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end].Trim() : text.Trim('"').Trim();
        }
        var space = text.IndexOf(' ');
        return (space > 0 ? text[..space] : text).Trim();
    }

    /// <summary>命令是否带静默托盘启动参数。</summary>
    public static bool StartsInTray(string? command) =>
        (command ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Contains(TrayArgument, StringComparer.OrdinalIgnoreCase);

    /// <summary>注册表里当前的自启命令（不存在或读取失败返回 null）。</summary>
    public static string? GetCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(AppName) as string;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("读取开机自启设置失败：" + ex.Message, ex);
        }
    }

    /// <summary>按设置打开/关闭自启；重复设置同一状态无副作用。</summary>
    public static void SetEnabled(bool enabled, string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true)
                            ?? throw new InvalidOperationException("无法打开注册表自启项");
            if (!enabled)
            {
                key.DeleteValue(AppName, false);
                return;
            }
            key.SetValue(AppName, BuildCommand(exePath, true), RegistryValueKind.String);
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidOperationException("写入开机自启设置失败：" + ex.Message, ex);
        }
    }

    /// <summary>当前是否已启用自启（且指向本程序）。</summary>
    public static bool IsEnabled(string exePath)
    {
        var command = GetCommand();
        if (string.IsNullOrWhiteSpace(command)) return false;
        var path = ExtractExecutablePath(command);
        return path.Length > 0 && string.Equals(path, exePath.Trim().Trim('"'),
            StringComparison.OrdinalIgnoreCase);
    }
}
