using System.Diagnostics;
using System.Text;

namespace ApkInstaller.Services;

/// <summary>
/// 统一的外部进程调用：捕获 stdout/stderr、支持超时与取消。
/// 所有 adb / aapt 调用都走这里，避免每个服务重复处理进程细节。
/// </summary>
internal static class ProcessRunner
{
    /// <summary>
    /// 运行进程并返回 (exitCode, 合并输出)。超时则 kill 并抛异常。
    /// </summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(
        string exe,
        string arguments,
        CancellationToken ct = default,
        int timeoutMs = 120_000)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();

        // ConfigureAwait(false)：避免 continuation 捕获 UI 的 SynchronizationContext。
        // 构造函数里的 RefreshDevices/LoadRepository 用 GetAwaiter().GetResult() 同步阻塞，
        // 若 continuation 回到 UI 线程而消息循环尚未启动（Application.Run 之前），会死锁。
        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            TryKill(proc);
            throw new TimeoutException($"进程超时（{timeoutMs / 1000}s）：{Path.GetFileName(exe)} {arguments}");
        }
        catch (OperationCanceledException)
        {
            TryKill(proc);
            throw;
        }

        var stdout = await outTask.ConfigureAwait(false);
        var stderr = await errTask.ConfigureAwait(false);
        var output = string.IsNullOrWhiteSpace(stderr) ? stdout : stdout + "\n" + stderr;
        return (proc.ExitCode, output.Trim());
    }

    /// <summary>构造 adb 参数时对含空格的路径加引号。</summary>
    public static string Quote(string value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        return value.Contains(' ') ? $"\"{value}\"" : value;
    }

    private static void TryKill(Process proc)
    {
        try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); }
        catch { /* 进程可能已退出，忽略 */ }
    }
}
