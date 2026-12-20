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

    // ---- N2：Android 11+ 配对与 mDNS ----

    /// <summary>后台自动发现 mDNS 的 connect 服务并自动连接 / 跟随随机端口变化。</summary>
    public bool MdnsAutoConnect { get; init; } = true;

    /// <summary>mDNS 发现轮询间隔（独立于 reconcile 周期，避免每 15 秒调一次 adb mdns）。</summary>
    public TimeSpan MdnsPollInterval { get; init; } = TimeSpan.FromSeconds(30);

    // ---- N3：局域网扫描 ----

    /// <summary>是否允许局域网扫描（默认关，用户在设置里显式开启）。</summary>
    public bool ScanEnabled { get; init; }

    /// <summary>扫描的目标端口（默认 5555）。</summary>
    public int ScanPort { get; init; } = 5555;

    /// <summary>单个 TCP 探测超时（毫秒）。</summary>
    public int ScanTimeoutMs { get; init; } = LanScanner.DefaultTimeoutMs;

    /// <summary>探测并发上限。</summary>
    public int ScanConcurrency { get; init; } = LanScanner.DefaultConcurrency;

    /// <summary>一次最多探测多少个地址（防止误扫大网段）。</summary>
    public int ScanMaxHosts { get; init; } = LanScanner.MaxHosts;
}
