using System.Text.RegularExpressions;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// adb 文本输出解析。独立成纯函数，便于单元测试覆盖 adb 各种版本的输出差异。
/// </summary>
public static class AdbOutputParser
{
    private static readonly Regex InetLineRegex = new(
        @"^\s*\d+:\s+(\S+)\s+inet\s+(\d{1,3}(?:\.\d{1,3}){3})/",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex RouteSrcRegex = new(
        @"\bsrc\s+(\d{1,3}(?:\.\d{1,3}){3})",
        RegexOptions.Compiled);

    /// <summary>mDNS 服务行里的 IPv4:端口，例如 192.168.1.5:37123。</summary>
    private static readonly Regex MdnsEndpointRegex = new(
        @"(?<host>\d{1,3}(?:\.\d{1,3}){3}):(?<port>\d{1,5})\b",
        RegexOptions.Compiled);

    /// <summary>mDNS 服务类型 token，例如 _adb-tls-connect._tcp。</summary>
    private static readonly Regex MdnsTypeRegex = new(
        @"_adb-tls-(?:connect|pairing)\._tcp",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>解析 adb connect 输出：成功形如 "connected to ip:port"，失败输出多种多样。</summary>
    public static AdbCommandResult ParseConnect(int exitCode, string output)
    {
        var flat = Flatten(output);
        if (flat.Length == 0)
            return new AdbCommandResult(false, exitCode == 0 ? "adb connect 无输出" : $"adb connect 失败（退出码 {exitCode}）");

        if (ContainsAny(flat, "cannot connect", "failed to connect", "unable to connect",
                "connection refused", "no route to host", "timed out", "unknown host", "error:"))
            return new AdbCommandResult(false, flat);

        if (flat.Contains("connected to", StringComparison.OrdinalIgnoreCase))
            return new AdbCommandResult(true, flat);

        return exitCode == 0
            ? new AdbCommandResult(false, $"无法确认连接结果：{flat}")
            : new AdbCommandResult(false, flat);
    }

    /// <summary>解析 adb tcpip 输出：成功形如 "restarting in TCP mode port: 5555"。</summary>
    public static AdbCommandResult ParseTcpip(int exitCode, string output)
    {
        var flat = Flatten(output);
        if (exitCode != 0 || ContainsAny(flat, "error", "failed", "cannot", "protocol fault"))
            return new AdbCommandResult(false, flat.Length > 0 ? flat : $"adb tcpip 失败（退出码 {exitCode}）");
        return new AdbCommandResult(true, flat.Length > 0 ? flat : "已切换到 TCP 模式");
    }

    /// <summary>解析 adb usb 输出。</summary>
    public static AdbCommandResult ParseUsb(int exitCode, string output)
    {
        var flat = Flatten(output);
        if (exitCode != 0 || ContainsAny(flat, "error", "failed", "cannot"))
            return new AdbCommandResult(false, flat.Length > 0 ? flat : $"adb usb 失败（退出码 {exitCode}）");
        return new AdbCommandResult(true, flat.Length > 0 ? flat : "已切换到 USB 模式");
    }

    /// <summary>
    /// 解析 `ip -o -4 addr show` 输出，优先 wlan/eth 网卡，跳过 lo 和回环地址。
    /// 没有可识别地址返回 null。
    /// </summary>
    public static string? ParseWifiIp(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var candidates = new List<(string Iface, string Ip)>();
        foreach (Match m in InetLineRegex.Matches(output))
        {
            var iface = m.Groups[1].Value;
            var ip = m.Groups[2].Value;
            if (iface.Equals("lo", StringComparison.OrdinalIgnoreCase)) continue;
            if (ip.StartsWith("127.", StringComparison.Ordinal)) continue;
            candidates.Add((iface, ip));
        }
        if (candidates.Count == 0) return null;
        var preferred = candidates.FirstOrDefault(c =>
            c.Iface.StartsWith("wlan", StringComparison.OrdinalIgnoreCase) ||
            c.Iface.StartsWith("eth", StringComparison.OrdinalIgnoreCase));
        return preferred.Ip ?? candidates[0].Ip;
    }

    /// <summary>解析 `ip route get 8.8.8.8` 输出里的 src 地址（Wi‑Fi IP 的兜底手段）。</summary>
    public static string? ParseRouteSourceIp(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var m = RouteSrcRegex.Match(output);
        if (!m.Success) return null;
        var ip = m.Groups[1].Value;
        return ip.StartsWith("127.", StringComparison.Ordinal) ? null : ip;
    }

    /// <summary>
    /// 解析 `adb pair host:port code` 输出：成功形如 "Successfully paired to ..."。
    /// adb 失败时退出码也可能是 0，按输出文本判定。
    /// </summary>
    public static AdbCommandResult ParsePair(int exitCode, string output)
    {
        var flat = Flatten(output);
        if (flat.Length == 0)
            return new AdbCommandResult(false, exitCode == 0 ? "adb pair 无输出" : $"adb pair 失败（退出码 {exitCode}）");

        if (ContainsAny(flat, "successfully paired", "already paired"))
            return new AdbCommandResult(true, flat);

        if (ContainsAny(flat, "failed to pair", "unable to pair", "cannot pair",
                "connection refused", "timed out", "error:", "invalid"))
            return new AdbCommandResult(false, flat);

        return new AdbCommandResult(false, $"无法确认配对结果：{flat}");
    }

    /// <summary>
    /// 解析 `adb mdns services` 输出。不同 platform-tools 版本的列顺序不完全一致
    /// （实例名 / 服务类型 / ip:port），故按 token 特征识别而非固定列号。
    /// 只保留 Android 无线调试的 connect / pairing 服务，忽略其它 mDNS 广播。
    /// </summary>
    public static IReadOnlyList<MdnsService> ParseMdnsServices(string? output)
    {
        var result = new List<MdnsService>();
        if (string.IsNullOrWhiteSpace(output)) return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line.StartsWith("List of", StringComparison.OrdinalIgnoreCase)) continue;

            var typeMatch = MdnsTypeRegex.Match(line);
            if (!typeMatch.Success) continue;
            var epMatch = MdnsEndpointRegex.Match(line);
            if (!epMatch.Success) continue;
            if (!int.TryParse(epMatch.Groups["port"].Value, out var port) || port < 1 || port > 65535) continue;
            var host = epMatch.Groups["host"].Value;
            var serviceType = typeMatch.Value.ToLowerInvariant();

            // 剩下的非空 token 里取一个作为实例名（用于配对服务与连接服务的关联）
            var instance = "";
            foreach (var token in line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = token.Trim();
                if (t.Length == 0) continue;
                if (MdnsTypeRegex.IsMatch(t)) continue;
                if (MdnsEndpointRegex.IsMatch(t)) continue;
                if (t.StartsWith("List", StringComparison.OrdinalIgnoreCase)) continue;
                instance = t;
                break;
            }

            var svc = new MdnsService(serviceType, instance, host, port);
            if (seen.Add($"{serviceType}|{svc.Endpoint}")) result.Add(svc);
        }
        return result;
    }

    private static bool ContainsAny(string text, params string[] needles)
    {
        foreach (var n in needles)
        {
            if (text.Contains(n, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string Flatten(string? s) =>
        string.IsNullOrEmpty(s) ? "" : s.Replace("\r", " ").Replace("\n", " ").Trim();
}
