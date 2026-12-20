using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class VersionCheckerTests
{
    private sealed class FakeAdb : IAdbClient
    {
        public Dictionary<(string Serial, string Package), long> Versions { get; } = new();

        public Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DeviceInfo>>(Array.Empty<DeviceInfo>());

        public Task<long?> GetVersionCodeAsync(string serial, string packageName, CancellationToken ct = default) =>
            Task.FromResult(Versions.TryGetValue((serial, packageName), out var v) ? v : (long?)null);

        public Task<(bool Success, string Output)> InstallAsync(string serial, string apkPath, CancellationToken ct = default) =>
            Task.FromResult((true, "Success"));

        public Task UninstallAsync(string serial, string packageName, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task LaunchAsync(string serial, string component, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private static ApkInfo Apk(string name, string? pkg, long? code) => new()
    {
        Path = @"C:\repo\" + name,
        PackageName = pkg,
        VersionCode = code,
        VersionName = code?.ToString(),
    };

    [Fact]
    public async Task CheckAsync_ClassifiesOutdatedUpToDateAndNotInstalled()
    {
        var adb = new FakeAdb();
        adb.Versions[("D1", "com.app")] = 5;   // 仓库 10 → 落后
        adb.Versions[("D1", "com.lib")] = 3;   // 仓库 3  → 最新
        adb.Versions[("D2", "com.lib")] = 4;   // 设备比仓库新 → 不算落后
        // D2 com.app 未安装

        var devices = new[]
        {
            new DeviceInfo { Serial = "D1", State = "device" },
            new DeviceInfo { Serial = "D2", State = "device" },
            new DeviceInfo { Serial = "D3", State = "offline" },
        };
        var apks = new[]
        {
            Apk("app.apk", "com.app", 10),
            Apk("lib.apk", "com.lib", 3),
        };

        var rows = await new VersionChecker().CheckAsync(adb, devices, apks);

        // D3 离线不参与
        Assert.Equal(4, rows.Count);
        Assert.Equal(VersionState.Outdated, rows.Single(r => r is { Serial: "D1", PackageName: "com.app" }).State);
        Assert.Equal(VersionState.UpToDate, rows.Single(r => r is { Serial: "D1", PackageName: "com.lib" }).State);
        Assert.Equal(VersionState.NotInstalled, rows.Single(r => r is { Serial: "D2", PackageName: "com.app" }).State);
        Assert.Equal(VersionState.UpToDate, rows.Single(r => r is { Serial: "D2", PackageName: "com.lib" }).State);
        Assert.Equal("落后 5", rows.Single(r => r is { Serial: "D1", PackageName: "com.app" }).StateText);
    }

    [Fact]
    public async Task CheckAsync_UnparsedApkIsUnknown()
    {
        var adb = new FakeAdb();
        var devices = new[] { new DeviceInfo { Serial = "D1", State = "device" } };
        var apks = new[] { Apk("bad.apk", null, null) };

        var rows = await new VersionChecker().CheckAsync(adb, devices, apks);

        var row = Assert.Single(rows);
        Assert.Equal(VersionState.Unknown, row.State);
    }

    [Fact]
    public async Task CheckAsync_NoOnlineDevices_ReturnsEmpty()
    {
        var adb = new FakeAdb();
        var devices = new[] { new DeviceInfo { Serial = "D1", State = "unauthorized" } };
        var apks = new[] { Apk("app.apk", "com.app", 1) };

        Assert.Empty(await new VersionChecker().CheckAsync(adb, devices, apks));
    }
}
