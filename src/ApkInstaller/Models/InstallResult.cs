namespace ApkInstaller.Models;

/// <summary>
/// 单个「设备 × APK」安装任务的结果。
/// 对应脚本 install_one 输出的一行 status|serial|name|msg。
/// </summary>
public sealed class InstallResult
{
    public required string Serial { get; init; }
    public required string ApkName { get; init; }
    public required InstallStatus Status { get; init; }

    /// <summary>成功/失败/跳过的详细说明，如 Success 或错误码。</summary>
    public string Message { get; init; } = string.Empty;

    public DateTime Timestamp { get; init; } = DateTime.Now;
}

/// <summary>
/// 安装任务状态。Dry-run 的 WILL 与同版本 SKIP 都保留，
/// 与脚本的四维统计口径一致。
/// </summary>
public enum InstallStatus
{
    Ok,
    Skip,
    Fail,
    Will
}
