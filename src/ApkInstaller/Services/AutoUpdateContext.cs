namespace ApkInstaller.Services;

/// <summary>自动更新逻辑级别，UI 侧映射为日志颜色。</summary>
public enum AutoUpdateLogLevel
{
    Info,
    Ok,
    Warn,
    Error
}

/// <summary>
/// 一次轮询/一次自动更新所需的全部上下文快照。
/// 由宿主（主界面）在每次轮询前按当前配置构造，设置保存后下一轮立即生效。
/// </summary>
public sealed class AutoUpdateContext
{
    /// <summary>用于读取任务并发数等基础配置。</summary>
    public required AppSettings Settings { get; init; }

    public required IAdbClient Adb { get; init; }

    public required IApkParser Parser { get; init; }

    public required HistoryService History { get; init; }

    /// <summary>自动更新目标 APK（通常为仓库中每个包的最新版本）。</summary>
    public required IReadOnlyList<Models.ApkInfo> Apks { get; init; }

    /// <summary>监听模式：插入设备自动装。</summary>
    public bool WatchEnabled { get; init; }

    /// <summary>定时窗口：周期检查全部在线设备。</summary>
    public bool ScheduleEnabled { get; init; }

    /// <summary>轮询间隔。</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>新设备防抖等待（等授权/系统就绪）。</summary>
    public TimeSpan Debounce { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>定时检查间隔。</summary>
    public TimeSpan ScheduleInterval { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>灰度发布：每批先推 N 台，全部无失败才推剩余；0 = 不启用。</summary>
    public int CanaryCount { get; init; }

    public bool LaunchAfterInstall { get; init; }

    public bool DryRun { get; init; }

    public int Jobs { get; init; } = 1;

    /// <summary>已隐藏（从列表删除）的设备序列号，自动更新同样跳过。</summary>
    public IReadOnlyCollection<string> IgnoredSerials { get; init; } = Array.Empty<string>();
}

/// <summary>一次自动更新推送的结果摘要。</summary>
public sealed record AutoUpdateRunResult(
    int Ok,
    int Skip,
    int Fail,
    int Devices,
    int Apks,
    bool StoppedAtCanary,
    string Reason)
{
    public int Total => Ok + Skip + Fail;
}
