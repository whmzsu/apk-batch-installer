namespace ApkInstaller.Models;

/// <summary>
/// 一台已连接设备的状态快照。
/// 对应脚本 --list 输出中的一个条目。
/// </summary>
public sealed class DeviceInfo
{
    /// <summary>adb devices 输出的序列号。</summary>
    public required string Serial { get; init; }

    /// <summary>设备状态：device / offline / unauthorized。</summary>
    public required string State { get; init; }

    /// <summary>设备型号（如 SM-T500），来自 getprop ro.product.model。</summary>
    public string? Model { get; set; }

    /// <summary>Android 版本，来自 getprop ro.build.version.release。</summary>
    public string? AndroidVersion { get; set; }

    /// <summary>是否在线可操作（State == "device"）。</summary>
    public bool IsOnline => State == "device";
}
