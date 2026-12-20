using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// 封装 aapt 对 APK 的解析。
/// 移植自脚本的 read_apk_meta / find_aapt。
/// <para>
/// 只负责「解析单个 APK 的元数据」；「从哪里枚举 APK」交由 <see cref="IApkSource"/> 处理，
/// 两者组合由 InstallService 完成。
/// </para>
/// </summary>
public interface IApkParser
{
    /// <summary>解析单个 APK；失败返回 IsParsed 为 false 的对象。</summary>
    ApkInfo Parse(string apkPath);
}
