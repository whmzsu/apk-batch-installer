using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// 封装对 adb.exe 的所有进程调用。
/// 移植自脚本的 get_devices / device_version_code / launch_app / install_one。
/// </summary>
public interface IAdbClient
{
    /// <summary>列出当前连接设备及其状态（对应 adb devices）。</summary>
    Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(CancellationToken ct = default);

    /// <summary>查询设备上某包的 versionCode（对应 dumpsys package）。未安装返回 null。</summary>
    Task<long?> GetVersionCodeAsync(string serial, string packageName, CancellationToken ct = default);

    /// <summary>安装 APK（对应 adb install -r）。返回原始输出与是否成功。</summary>
    Task<(bool Success, string Output)> InstallAsync(string serial, string apkPath, CancellationToken ct = default);

    /// <summary>卸载指定包（回滚用，会丢数据）。</summary>
    Task UninstallAsync(string serial, string packageName, CancellationToken ct = default);

    /// <summary>拉起 App 主 Activity（对应 am start）。</summary>
    Task LaunchAsync(string serial, string component, CancellationToken ct = default);
}
