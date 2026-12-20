using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>一次 adb 操作的结果（connect / tcpip / usb），失败时带可读原因。</summary>
public sealed record AdbCommandResult(bool Success, string Message);

/// <summary>
/// 网络 ADB 相关的 adb 命令（与 IAdbClient 分开，便于现有测试假实现不受影响）。
/// </summary>
public interface INetworkAdbClient
{
    /// <summary>adb connect host:port。成功与否按输出文本判定（adb 失败时返回码也可能是 0）。</summary>
    Task<AdbCommandResult> ConnectAsync(string endpoint, CancellationToken ct = default);

    /// <summary>adb disconnect host:port（清理残留 offline 条目等，失败忽略）。</summary>
    Task DisconnectAsync(string endpoint, CancellationToken ct = default);

    /// <summary>adb -s serial tcpip port：把 USB 设备切到 TCP 调试模式。</summary>
    Task<AdbCommandResult> TcpipAsync(string serial, int port, CancellationToken ct = default);

    /// <summary>adb -s serial usb：把网络设备切回 USB 模式。</summary>
    Task<AdbCommandResult> UsbAsync(string serial, CancellationToken ct = default);

    /// <summary>读取设备 Wi‑Fi/以太网 IP（优先 wlan/eth，跳过 lo）。失败返回 null。</summary>
    Task<string?> GetWifiIpAsync(string serial, CancellationToken ct = default);

    /// <summary>读取硬件序列号（ro.serialno，回退 ro.boot.serialno）。</summary>
    Task<string?> GetHardwareSerialAsync(string serial, CancellationToken ct = default);

    /// <summary>读取型号与 Android 版本。</summary>
    Task<(string? Model, string? Android)> GetDevicePropsAsync(string serial, CancellationToken ct = default);

    // ---- N2：Android 11+ 无线调试配对与 mDNS 发现 ----

    /// <summary>adb pair host:port code：用设备屏幕上的 6 位配对码完成 TLS 无线调试配对。（N2）</summary>
    Task<AdbCommandResult> PairAsync(string endpoint, string code, CancellationToken ct = default);

    /// <summary>
    /// adb mdns services：列出局域网内 Android 无线调试服务。（N2）
    /// adb 不支持或执行失败时返回空列表，不抛异常（Windows 防火墙可能拦 mDNS）。
    /// </summary>
    Task<IReadOnlyList<MdnsService>> ListMdnsServicesAsync(CancellationToken ct = default);
}
