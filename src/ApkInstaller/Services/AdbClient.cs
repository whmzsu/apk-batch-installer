using System.Globalization;
using System.Text.RegularExpressions;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// adb.exe 进程封装。移植脚本的 get_devices / device_version_code / install_one / launch_app，
/// 并包含网络 ADB（connect / disconnect / tcpip / usb / 读取 Wi‑Fi IP 与硬件序列号）能力。
/// </summary>
public sealed class AdbClient : IAdbClient, INetworkAdbClient
{
    private readonly string _adbExe;
    private readonly int _timeoutMs;
    private readonly int _networkTimeoutMs;
    private const int ConnectTimeoutMs = 8_000;
    private const int ShortShellTimeoutMs = 12_000;
    private const int PairTimeoutMs = 12_000;
    private const int MdnsTimeoutMs = 8_000;

    public AdbClient(string adbExe, int timeoutMs = 120_000, int networkTimeoutMs = 300_000)
    {
        _adbExe = adbExe;
        _timeoutMs = timeoutMs;
        _networkTimeoutMs = networkTimeoutMs;
    }

    public async Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(CancellationToken ct = default)
    {
        var (_, output) = await ProcessRunner.RunAsync(_adbExe, "devices", ct, _timeoutMs).ConfigureAwait(false);
        var result = new List<DeviceInfo>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            var serial = line[..tab].Trim();
            var state = line[(tab + 1)..].Trim();
            if (serial.Length == 0 || serial.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase))
                continue;
            result.Add(new DeviceInfo { Serial = serial, State = state });
        }
        return result;
    }

    public async Task<long?> GetVersionCodeAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var args = $"-s {ProcessRunner.Quote(serial)} shell dumpsys package {ProcessRunner.Quote(packageName)}";
        var (_, output) = await ProcessRunner.RunAsync(_adbExe, args, ct, _timeoutMs).ConfigureAwait(false);
        var m = Regex.Match(output, @"versionCode=(\d+)");
        return m.Success ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    public async Task<(bool Success, string Output)> InstallAsync(string serial, string apkPath, CancellationToken ct = default)
    {
        var args = $"-s {ProcessRunner.Quote(serial)} install -r {ProcessRunner.Quote(apkPath)}";
        // 无线链路更慢，网络设备单独使用更长的超时（默认 300 秒）
        var timeout = NetworkAdbTarget.IsNetworkSerial(serial) ? _networkTimeoutMs : _timeoutMs;
        var (code, output) = await ProcessRunner.RunAsync(_adbExe, args, ct, timeout).ConfigureAwait(false);
        var flat = Flatten(output);
        // adb 部分失败场景返回码为 0，故同时看输出里是否含 Failure
        var success = code == 0 && !flat.Contains("Failure", StringComparison.OrdinalIgnoreCase);
        return (success, flat);
    }

    public async Task UninstallAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var args = $"-s {ProcessRunner.Quote(serial)} uninstall {ProcessRunner.Quote(packageName)}";
        await ProcessRunner.RunAsync(_adbExe, args, ct, _timeoutMs).ConfigureAwait(false);
    }

    public async Task LaunchAsync(string serial, string component, CancellationToken ct = default)
    {
        var args = $"-s {ProcessRunner.Quote(serial)} shell am start -n {ProcessRunner.Quote(component)}";
        await ProcessRunner.RunAsync(_adbExe, args, ct, _timeoutMs).ConfigureAwait(false);
    }

    /// <summary>读取设备型号与系统版本（列表可选展示）。</summary>
    public async Task<(string? Model, string? Android)> GetDevicePropsAsync(string serial, CancellationToken ct = default)
    {
        var s = ProcessRunner.Quote(serial);
        var (_, modelOut) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell getprop ro.product.model", ct, ShortShellTimeoutMs).ConfigureAwait(false);
        var (_, androidOut) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell getprop ro.build.version.release", ct, ShortShellTimeoutMs).ConfigureAwait(false);
        return (FirstLine(modelOut), FirstLine(androidOut));
    }

    // ---------- 网络 ADB ----------

    public async Task<AdbCommandResult> ConnectAsync(string endpoint, CancellationToken ct = default)
    {
        try
        {
            var (code, output) = await ProcessRunner.RunAsync(_adbExe, $"connect {ProcessRunner.Quote(endpoint)}", ct, ConnectTimeoutMs).ConfigureAwait(false);
            return AdbOutputParser.ParseConnect(code, output);
        }
        catch (TimeoutException)
        {
            return new AdbCommandResult(false, $"连接超时（{ConnectTimeoutMs / 1000} 秒）");
        }
    }

    public async Task DisconnectAsync(string endpoint, CancellationToken ct = default)
    {
        try
        {
            await ProcessRunner.RunAsync(_adbExe, $"disconnect {ProcessRunner.Quote(endpoint)}", ct, ConnectTimeoutMs).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // 清理残留条目失败不影响后续流程
        }
    }

    public async Task<AdbCommandResult> TcpipAsync(string serial, int port, CancellationToken ct = default)
    {
        try
        {
            var args = $"-s {ProcessRunner.Quote(serial)} tcpip {port}";
            var (code, output) = await ProcessRunner.RunAsync(_adbExe, args, ct, ShortShellTimeoutMs).ConfigureAwait(false);
            return AdbOutputParser.ParseTcpip(code, output);
        }
        catch (TimeoutException)
        {
            return new AdbCommandResult(false, $"开启 TCP 模式超时（{ShortShellTimeoutMs / 1000} 秒）");
        }
    }

    public async Task<AdbCommandResult> UsbAsync(string serial, CancellationToken ct = default)
    {
        try
        {
            var args = $"-s {ProcessRunner.Quote(serial)} usb";
            var (code, output) = await ProcessRunner.RunAsync(_adbExe, args, ct, ShortShellTimeoutMs).ConfigureAwait(false);
            return AdbOutputParser.ParseUsb(code, output);
        }
        catch (TimeoutException)
        {
            return new AdbCommandResult(false, $"切回 USB 模式超时（{ShortShellTimeoutMs / 1000} 秒）");
        }
    }

    public async Task<string?> GetWifiIpAsync(string serial, CancellationToken ct = default)
    {
        var s = ProcessRunner.Quote(serial);
        try
        {
            var (_, addrOut) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell ip -o -4 addr show", ct, ShortShellTimeoutMs).ConfigureAwait(false);
            var ip = AdbOutputParser.ParseWifiIp(addrOut);
            if (ip != null) return ip;

            var (_, routeOut) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell ip route get 8.8.8.8", ct, ShortShellTimeoutMs).ConfigureAwait(false);
            ip = AdbOutputParser.ParseRouteSourceIp(routeOut);
            if (ip != null) return ip;

            var (_, propOut) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell getprop dhcp.wlan0.ipaddress", ct, ShortShellTimeoutMs).ConfigureAwait(false);
            var val = FirstLine(propOut);
            return string.IsNullOrWhiteSpace(val) || val == "0.0.0.0" ? null : val;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> GetHardwareSerialAsync(string serial, CancellationToken ct = default)
    {
        var s = ProcessRunner.Quote(serial);
        try
        {
            var (_, out1) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell getprop ro.serialno", ct, ShortShellTimeoutMs).ConfigureAwait(false);
            var serialNo = FirstLine(out1);
            if (!string.IsNullOrWhiteSpace(serialNo)) return serialNo;
            var (_, out2) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell getprop ro.boot.serialno", ct, ShortShellTimeoutMs).ConfigureAwait(false);
            return FirstLine(out2);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    // ---------- N2：Android 11+ 无线调试配对与 mDNS ----------

    public async Task<AdbCommandResult> PairAsync(string endpoint, string code, CancellationToken ct = default)
    {
        try
        {
            var args = $"pair {ProcessRunner.Quote(endpoint)} {ProcessRunner.Quote(code)}";
            var (exitCode, output) = await ProcessRunner.RunAsync(_adbExe, args, ct, PairTimeoutMs).ConfigureAwait(false);
            return AdbOutputParser.ParsePair(exitCode, output);
        }
        catch (TimeoutException)
        {
            return new AdbCommandResult(false, $"配对超时（{PairTimeoutMs / 1000} 秒），请确认配对码未过期");
        }
    }

    public async Task<IReadOnlyList<MdnsService>> ListMdnsServicesAsync(CancellationToken ct = default)
    {
        try
        {
            var (_, output) = await ProcessRunner.RunAsync(_adbExe, "mdns services", ct, MdnsTimeoutMs).ConfigureAwait(false);
            return AdbOutputParser.ParseMdnsServices(output);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Array.Empty<MdnsService>();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 旧版 adb 无 mdns 子命令、或 mDNS 被防火墙拦截：降级为空列表，由手填配对兜底
            return Array.Empty<MdnsService>();
        }
    }

    private static string? FirstLine(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var line = s.Split('\n')[0].TrimEnd('\r').Trim();
        return line.Length == 0 ? null : line;
    }

    internal static string Flatten(string s) =>
        string.IsNullOrEmpty(s) ? "" : s.Replace("\r", " ").Replace("\n", " ").Trim();
}
