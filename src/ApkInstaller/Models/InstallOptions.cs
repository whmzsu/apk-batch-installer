namespace ApkInstaller.Models;

/// <summary>
/// 一次安装任务的选项，对应脚本的 --force / --no-version-check / --dry-run / --launch / -j。
/// </summary>
public sealed record InstallOptions
{
    /// <summary>同版本也强制重装（默认跳过）。</summary>
    public bool Force { get; init; }

    /// <summary>完全跳过版本检测，全部重装。</summary>
    public bool NoVersionCheck { get; init; }

    /// <summary>干跑：只预览会装/跳过什么，不真正安装、不写历史。</summary>
    public bool DryRun { get; init; }

    /// <summary>装完自动拉起 App 主 Activity。</summary>
    public bool LaunchAfterInstall { get; init; }

    /// <summary>并发安装数（对应 -j）。</summary>
    public int Jobs { get; init; } = 1;

    /// <summary>是否为回滚（先卸载再装，会丢数据）。</summary>
    public bool Downgrade { get; init; }

    /// <summary>回滚时先卸载的包名。</summary>
    public string? DowngradePackage { get; init; }
}
