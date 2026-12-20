using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// 封装 aapt 对 APK 的解析。
/// 移植自脚本的 read_apk_meta / find_aapt。
/// </summary>
public interface IApkParser
{
    /// <summary>扫描目录下所有 .apk 并解析元数据。</summary>
    IReadOnlyList<ApkInfo> ScanDirectory(string directory);

    /// <summary>解析单个 APK；失败返回 IsParsed 为 false 的对象。</summary>
    ApkInfo Parse(string apkPath);
}
