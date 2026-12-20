using ApkInstaller.Models;

namespace ApkInstaller.Models;

/// <summary>版本看板中单个「设备 × 包」的比较结果。</summary>
public enum VersionState
{
    /// <summary>设备已装版本低于仓库版本，需要更新。</summary>
    Outdated,
    /// <summary>设备版本已是最新（含设备版本高于仓库的情况）。</summary>
    UpToDate,
    /// <summary>设备上未安装该包。</summary>
    NotInstalled,
    /// <summary>APK 元数据解析失败或查询失败，无法判断。</summary>
    Unknown
}

/// <summary>版本落后看板的一行：某台设备上某个包的版本对比。</summary>
public sealed class VersionCheckRow
{
    public required string Serial { get; init; }
    public required string ApkName { get; init; }
    public required string PackageName { get; init; }
    public long? DeviceVersionCode { get; init; }
    public long? RepoVersionCode { get; init; }
    public string? RepoVersionName { get; init; }
    public VersionState State { get; init; }

    /// <summary>用于「更新落后设备」时定位要装的 APK。</summary>
    public ApkInfo? Apk { get; init; }

    public bool IsOutdated => State == VersionState.Outdated;

    public string DeviceVersionText => DeviceVersionCode?.ToString() ?? "未安装";

    public string RepoVersionText => RepoVersionCode.HasValue
        ? (string.IsNullOrEmpty(RepoVersionName) ? RepoVersionCode.Value.ToString() : $"{RepoVersionCode} ({RepoVersionName})")
        : "-";

    public string StateText => State switch
    {
        VersionState.Outdated => $"落后 {RepoVersionCode - DeviceVersionCode}",
        VersionState.UpToDate => "最新",
        VersionState.NotInstalled => "未安装",
        _ => "未知",
    };
}
