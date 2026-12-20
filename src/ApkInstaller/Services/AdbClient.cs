using System.Globalization;
using System.Text.RegularExpressions;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// adb.exe 进程封装。移植脚本的 get_devices / device_version_code / install_one / launch_app。
/// </summary>
public sealed class AdbClient : IAdbClient
{
    private readonly string _adbExe;
    private readonly int _timeoutMs;

    public AdbClient(string adbExe, int timeoutMs = 120_000)
    {
        _adbExe = adbExe;
        _timeoutMs = timeoutMs;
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
        var (code, output) = await ProcessRunner.RunAsync(_adbExe, args, ct, _timeoutMs).ConfigureAwait(false);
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
        var (_, modelOut) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell getprop ro.product.model", ct, _timeoutMs).ConfigureAwait(false);
        var (_, androidOut) = await ProcessRunner.RunAsync(_adbExe, $"-s {s} shell getprop ro.build.version.release", ct, _timeoutMs).ConfigureAwait(false);
        return (FirstLine(modelOut), FirstLine(androidOut));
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
