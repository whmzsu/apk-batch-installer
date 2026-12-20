namespace ApkInstaller.Models;

/// <summary>APK 仓库条目的来源：目录扫描或手动拖拽。仓库内所有条目操作一视同仁，来源只用于目录同步。</summary>
public enum ApkSourceKind
{
    /// <summary>由「扫描目录」从当前选定目录同步而来。</summary>
    Directory,

    /// <summary>通过拖拽等方式手动添加的外部 APK。</summary>
    Manual,
}

/// <summary>
/// APK 仓库文件里的一条记录：路径、来源 + 解析结果的缓存（文件大小/修改时间未变时不重复调用 aapt）。
/// </summary>
public sealed class ApkRepositoryEntry
{
    public string Path { get; set; } = "";
    public ApkSourceKind Source { get; set; }

    /// <summary>缓存的文件字节数，用于判断元数据是否过期。</summary>
    public long SizeBytes { get; set; }

    /// <summary>缓存的文件最后写入时间（UTC Ticks），用于判断元数据是否过期。</summary>
    public long LastWriteUtcTicks { get; set; }

    public string? PackageName { get; set; }
    public long? VersionCode { get; set; }
    public string? VersionName { get; set; }
    public string? LaunchActivity { get; set; }

    public ApkInfo ToApkInfo() => new()
    {
        Path = Path,
        PackageName = PackageName,
        VersionCode = VersionCode,
        VersionName = VersionName,
        LaunchActivity = LaunchActivity,
    };
}

/// <summary>加载仓库文件后的统计；Changed 表示需要回写文件（清理了失效条目或刷新了元数据）。</summary>
public sealed record RepositoryLoadResult(int Count, int Pruned, int Refreshed, bool Changed);

/// <summary>「扫描目录」一次同步的结果：新增 / 更新 / 移除（仅目录来源条目）。</summary>
public sealed record DirectorySyncResult(int Added, int Updated, int Removed)
{
    public int Total => Added + Updated + Removed;
    public bool Changed => Total > 0;
}

/// <summary>刷新仓库（校验文件存在 + 元数据过期重解析）的结果。</summary>
public sealed record RepositoryRefreshResult(int Updated, int Removed)
{
    public bool Changed => Updated > 0 || Removed > 0;
}
