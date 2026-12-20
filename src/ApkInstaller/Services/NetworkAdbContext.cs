namespace ApkInstaller.Services;

/// <summary>网络设备当前连接状态（运行态，不写入文件）。</summary>
public enum NetworkTargetStatus
{
    /// <summary>已停用自动重连（或已切回 USB / 用户手动断开）。</summary>
    Disabled,
    /// <summary>尚未尝试连接。</summary>
    Idle,
    /// <summary>正在连接（短暂过渡态）。</summary>
    Connecting,
    /// <summary>已在线，可正常安装。</summary>
    Online,
    /// <summary>连接失败，等待下一次重试（退避 5s→60s）。</summary>
    Backoff,
    /// <summary>设备处于未授权状态，不自动重试。</summary>
    Unauthorized,
}

public sealed record NetworkTargetState(
    NetworkTargetStatus Status,
    int ConsecutiveFailures = 0,
    DateTime? NextAttemptUtc = null,
    string? Message = null);

public sealed record NetworkBootstrapResult(bool Success, string Message, string? Endpoint = null);

/// <summary>NetworkAdbService 每轮 reconcile / 操作时需要的运行环境快照。</summary>
public sealed class NetworkAdbContext
{
    public required IAdbClient Adb { get; init; }

    public required INetworkAdbClient NetworkAdb { get; init; }

    /// <summary>安装/卸载任务进行中：此时不做重连，避免与任务抢设备。</summary>
    public bool IsBusy { get; init; }

    public TimeSpan ReconnectInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>已隐藏（从设备列表删除）的设备序列号（网络设备即 ip:port）。</summary>
    public IReadOnlyCollection<string> IgnoredSerials { get; init; } = Array.Empty<string>();
}
