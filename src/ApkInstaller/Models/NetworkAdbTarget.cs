using System.Text.Json.Serialization;

namespace ApkInstaller.Models;

/// <summary>
/// 一台已保存的网络 ADB 设备（ip:端口）。对应 exe 同目录 network-adb.json 中的一条记录。
/// </summary>
public sealed class NetworkAdbTarget
{
    /// <summary>IP 或主机名（统一转小写保存）。</summary>
    public string Host { get; set; } = "";

    /// <summary>TCP 端口（传统 tcpip 默认 5555；Android 11+ 无线调试为随机端口）。</summary>
    public int Port { get; set; } = 5555;

    /// <summary>是否启用自动重连。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>可选备注名。</summary>
    public string? Label { get; set; }

    /// <summary>上次连接时读取的硬件序列号（ro.serialno），用于识别同一台设备。</summary>
    public string? HwSerial { get; set; }

    public string? Model { get; set; }

    public DateTime? LastSeenUtc { get; set; }

    /// <summary>来源：Manual / UsbBootstrap / Pair / Mdns / Scan。</summary>
    public string Source { get; set; } = "Manual";

    [JsonIgnore]
    public string Endpoint => $"{Host}:{Port}";

    public NetworkAdbTarget Clone() => new()
    {
        Host = Host,
        Port = Port,
        Enabled = Enabled,
        Label = Label,
        HwSerial = HwSerial,
        Model = Model,
        LastSeenUtc = LastSeenUtc,
        Source = Source,
    };

    public static bool IsNetworkSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return false;
        var idx = serial.LastIndexOf(':');
        if (idx <= 0 || idx == serial.Length - 1) return false;
        if (serial.IndexOf(':') != idx) return false; // 不支持 IPv6
        if (!int.TryParse(serial[(idx + 1)..], out var port) || port < 1 || port > 65535) return false;
        var host = serial[..idx];
        return IsValidHost(host);
    }

    private static bool IsValidHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253) return false;
        foreach (var ch in host)
        {
            if (!(char.IsLetterOrDigit(ch) || ch == '.' || ch == '-' || ch == '_')) return false;
        }
        return true;
    }

    /// <summary>
    /// 解析 "ip[:port]" 形式（手动批量粘贴用；单行不带端口时使用 defaultPort）。
    /// </summary>
    public static bool TryParseEndpoint(string? text, int defaultPort, out string host, out int port, out string error)
    {
        host = "";
        port = defaultPort;
        error = "";
        var raw = (text ?? "").Trim();
        if (raw.Length == 0) { error = "地址为空"; return false; }

        var idx = raw.LastIndexOf(':');
        if (idx >= 0)
        {
            if (raw.IndexOf(':') != idx) { error = $"「{raw}」格式不支持（仅支持 IPv4 / 主机名，不支持 IPv6）"; return false; }
            host = raw[..idx].Trim();
            var portPart = raw[(idx + 1)..].Trim();
            if (!int.TryParse(portPart, out port) || port < 1 || port > 65535)
            {
                error = $"「{raw}」端口无效（应为 1–65535）";
                return false;
            }
        }
        else
        {
            host = raw;
        }

        if (!IsValidHost(host))
        {
            error = $"「{raw}」主机地址无效";
            return false;
        }
        host = host.ToLowerInvariant();
        return true;
    }
}
