namespace ApkInstaller.Models;

/// <summary>adb mdns services 支持的两种服务类型。</summary>
public static class MdnsServiceTypes
{
    public const string Connect = "_adb-tls-connect._tcp";
    public const string Pairing = "_adb-tls-pairing._tcp";
}

/// <summary>
/// `adb mdns services` 发现的一条服务。Android 11+ 无线调试使用随机端口，
/// 每次开关无线调试 / 重启都可能变化，靠 connect 服务自动跟随端口。
/// </summary>
public sealed record MdnsService(string ServiceType, string InstanceName, string Host, int Port)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsConnect => ServiceType.StartsWith("_adb-tls-connect", StringComparison.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPairing => ServiceType.StartsWith("_adb-tls-pairing", StringComparison.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public string Endpoint => $"{Host}:{Port}";
}
