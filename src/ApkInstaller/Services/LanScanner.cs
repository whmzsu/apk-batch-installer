using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ApkInstaller.Services;

/// <summary>本机活动网卡所在的 IPv4 网段（N3 只扫 /24，不做跨网段 / 公网）。</summary>
public sealed record LanSubnet(uint NetworkAddress, int PrefixLength)
{
    public string Display => $"{LanScanner.ToIp(NetworkAddress)}/{PrefixLength}";
}

/// <summary>扫描进度（用于界面进度文字）。</summary>
public sealed record LanScanProgress(int Done, int Total);

/// <summary>
/// N3 局域网扫描：枚举本机活动网卡所在 /24，小并发 TCP 探测指定端口（默认 5555，超时 300ms）。
/// 纯函数（网段展开）与可注入 probe 便于单测；真正的 socket 探测不经过 adb。
/// </summary>
public static class LanScanner
{
    public const int DefaultTimeoutMs = 300;
    public const int DefaultConcurrency = 64;
    public const int MaxHosts = 1024;

    /// <summary>枚举本机活动网卡的 IPv4 网段（跳过 loopback / APIPA），去重并按地址排序。</summary>
    public static IReadOnlyList<LanSubnet> GetLocalSubnets()
    {
        var result = new List<LanSubnet>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var bytes = ua.Address.GetAddressBytes();
                    if (bytes[0] == 127) continue;                       // loopback
                    if (bytes[0] == 169 && bytes[1] == 254) continue;   // APIPA，未拿到 DHCP
                    var raw = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
                    // 无论网卡掩码如何，只扫主机所在的 /24，避免一次探测上万个地址
                    var prefix = ua.PrefixLength is >= 24 and <= 30 ? ua.PrefixLength : 24;
                    var mask = uint.MaxValue << (32 - prefix);
                    var network = raw & mask;
                    if (!result.Any(s => s.NetworkAddress == network && s.PrefixLength == prefix))
                        result.Add(new LanSubnet(network, prefix));
                }
            }
        }
        catch
        {
            // 网卡枚举在某些环境（无网络 / 权限受限）会失败：返回已收集到的结果
        }
        return result.OrderBy(s => s.NetworkAddress).ToList();
    }

    /// <summary>把网段展开为待探测的 IPv4 主机地址（排除网络号与广播地址），总数量受 MaxHosts 限制。</summary>
    public static IReadOnlyList<string> EnumerateHosts(IEnumerable<LanSubnet> subnets, int maxHosts = MaxHosts)
    {
        if (maxHosts < 1) maxHosts = MaxHosts;
        var result = new List<string>();
        foreach (var subnet in subnets)
        {
            var prefix = subnet.PrefixLength is >= 24 and <= 30 ? subnet.PrefixLength : 24;
            var size = 1 << (32 - prefix);
            if (size <= 2) continue;
            var first = subnet.NetworkAddress + 1;
            var last = subnet.NetworkAddress + (uint)size - 2;
            for (var ip = first; ip <= last; ip++)
            {
                if (result.Count >= maxHosts) return result;
                result.Add(ToIp(ip));
            }
        }
        return result;
    }

    /// <summary>
    /// 并发 TCP 探测端口。返回端口开放的 IPv4 列表；probe 可注入以便测试。
    /// </summary>
    public static async Task<IReadOnlyList<string>> ScanAsync(
        IReadOnlyList<string> hosts,
        int port,
        int timeoutMs = DefaultTimeoutMs,
        int maxConcurrency = DefaultConcurrency,
        CancellationToken ct = default,
        IProgress<LanScanProgress>? progress = null,
        Func<string, int, int, CancellationToken, Task<bool>>? probe = null)
    {
        if (hosts.Count == 0) return Array.Empty<string>();
        if (timeoutMs < 50) timeoutMs = 50;
        if (maxConcurrency < 1) maxConcurrency = 1;
        probe ??= TcpProbeAsync;

        using var gate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var done = 0;
        var tasks = new List<Task<(string Ip, bool Open)>>(hosts.Count);
        foreach (var ip in hosts)
        {
            var host = ip;
            tasks.Add(ProbeOneAsync(host));
        }
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.Where(r => r.Open).Select(r => r.Ip).ToList();

        async Task<(string Ip, bool Open)> ProbeOneAsync(string ip)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                bool open;
                try { open = await probe(ip, port, timeoutMs, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { open = false; }
                catch { open = false; }
                return (ip, open);
            }
            finally
            {
                gate.Release();
                var current = Interlocked.Increment(ref done);
                progress?.Report(new LanScanProgress(current, hosts.Count));
            }
        }
    }

    private static async Task<bool> TcpProbeAsync(string ip, int port, int timeoutMs, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(ip, port, timeoutCts.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false; // 探测超时
        }
        catch (SocketException)
        {
            return false;
        }
        // 真正的取消（OperationCanceledException 且 ct 已请求）由上层 ScanAsync 传播
    }

    public static string ToIp(uint value) =>
        $"{(value >> 24) & 255}.{(value >> 16) & 255}.{(value >> 8) & 255}.{value & 255}";

    public static uint ParseIp(string ip)
    {
        var parts = IPAddress.Parse(ip).GetAddressBytes();
        return ((uint)parts[0] << 24) | ((uint)parts[1] << 16) | ((uint)parts[2] << 8) | parts[3];
    }
}
