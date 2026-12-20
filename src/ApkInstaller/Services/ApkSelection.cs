using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>从仓库 APK 集合里为自动更新挑选目标：每个包只取 versionCode 最高的那一个。</summary>
public static class ApkSelection
{
    /// <summary>
    /// 每个包名保留 versionCode 最大的 APK；解析失败（无包名/无 versionCode）的条目被排除。
    /// versionCode 相同时取文件修改时间较新的，再相同按路径排序保证结果稳定。
    /// </summary>
    public static IReadOnlyList<ApkInfo> LatestPerPackage(IEnumerable<ApkInfo> apks)
    {
        return apks
            .Where(a => a.IsParsed)
            .GroupBy(a => a.PackageName!, StringComparer.OrdinalIgnoreCase)
            .Select(g => g
                .OrderByDescending(a => a.VersionCode!.Value)
                .ThenByDescending(a => LastWrite(a.Path))
                .ThenBy(a => a.Path, StringComparer.OrdinalIgnoreCase)
                .First())
            .OrderBy(a => a.PackageName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static DateTime LastWrite(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch { return DateTime.MinValue; }
    }
}
