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
}
