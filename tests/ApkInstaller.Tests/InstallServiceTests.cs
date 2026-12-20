using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

/// <summary>
/// 用假 AdbClient 验证 InstallService 的调度行为与归档脚本一致。
/// </summary>
public class InstallServiceTests
{
    private sealed class FakeAdb : IAdbClient
    {
        /// <summary>key = serial，value = 该设备已装的 versionCode；不在字典视为未安装。</summary>
        public Dictionary<string, long> Installed { get; } = new();

        /// <summary>这些 (serial, apkName) 会安装失败。</summary>
        public HashSet<(string, string)> FailOn { get; } = new();

        public List<(string Serial, string Apk)> InstallCalls { get; } = new();
        public List<string> UninstallCalls { get; } = new();
        public List<string> LaunchCalls { get; } = new();

        public Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DeviceInfo>>(Array.Empty<DeviceInfo>());

        public Task<long?> GetVersionCodeAsync(string serial, string packageName, CancellationToken ct = default) =>
            Task.FromResult(Installed.TryGetValue(serial, out var v) ? v : (long?)null);

        public Task<(bool Success, string Output)> InstallAsync(string serial, string apkPath, CancellationToken ct = default)
        {
            var name = Path.GetFileName(apkPath);
            lock (InstallCalls)
            {
                InstallCalls.Add((serial, name));
                if (FailOn.Contains((serial, name)))
                    return Task.FromResult((false, "Failure [INSTALL_FAILED_TEST]"));
            }
            Installed[serial] = 99; // 模拟装完后的版本
            return Task.FromResult((true, "Success"));
        }

        public Task UninstallAsync(string serial, string packageName, CancellationToken ct = default)
        {
            UninstallCalls.Add(serial);
            Installed.Remove(serial);
            return Task.CompletedTask;
        }

        public Task LaunchAsync(string serial, string component, CancellationToken ct = default)
        {
            LaunchCalls.Add(serial);
            return Task.CompletedTask;
        }
    }

    private sealed class MemorySource : IApkSource
    {
        private readonly IReadOnlyList<string> _paths;
        public MemorySource(params string[] paths) => _paths = paths;
        public string Name => "测试源";
        public Task<IReadOnlyList<string>> ListApksAsync(CancellationToken ct = default) => Task.FromResult(_paths);
    }

    private sealed class StubParser : IApkParser
    {
        private readonly IReadOnlyList<ApkInfo> _apks;
        public StubParser(IReadOnlyList<ApkInfo> apks) => _apks = apks;
        public int ParseCount { get; private set; }
        public ApkInfo Parse(string apkPath)
        {
            ParseCount++;
            return _apks.First(a => a.Path == apkPath);
        }
    }

    private static ApkInfo MakeApk(string name, string pkg = "com.example.app", long code = 10) => new()
    {
        Path = "/tmp/" + name,
        PackageName = pkg,
        VersionCode = code,
        VersionName = "1.0",
        LaunchActivity = ".MainActivity",
    };

    private static InstallService MakeService(FakeAdb adb, params ApkInfo[] apks)
    {
        var parser = new StubParser(apks);
        var source = new MemorySource(apks.Select(a => a.Path).ToArray());
        var history = new HistoryService(Path.Combine(Path.GetTempPath(), $"never-{Guid.NewGuid():N}.csv"));
        return new InstallService(adb, parser, source, history);
    }

    private static readonly DeviceInfo[] Devices =
    {
        new() { Serial = "D1", State = "device" },
        new() { Serial = "D2", State = "device" },
        new() { Serial = "D3", State = "device" },
    };

    [Fact]
    public async Task SameVersion_IsSkipped()
    {
        var adb = new FakeAdb();
        adb.Installed["D1"] = 10; // 与 APK 相同
        adb.Installed["D2"] = 5;
        var svc = MakeService(adb, MakeApk("app.apk"));

        var summary = await svc.RunAsync(Devices, new InstallOptions { Jobs = 1 });

        Assert.Equal(3, summary.Total);
        Assert.Equal(1, summary.Skip);
        Assert.Equal(2, summary.Ok);
        Assert.DoesNotContain(adb.InstallCalls, c => c.Serial == "D1");
    }

    [Fact]
    public async Task DryRun_DoesNotCallInstall()
    {
        var adb = new FakeAdb();
        var svc = MakeService(adb, MakeApk("app.apk"));

        var summary = await svc.RunAsync(Devices, new InstallOptions { DryRun = true });

        Assert.Equal(3, summary.Will);
        Assert.Empty(adb.InstallCalls);
    }

    [Fact]
    public async Task Failure_RecordsDiagnosedReasonInMessage()
    {
        var adb = new FakeAdb();
        adb.FailOn.Add(("D2", "app.apk"));
        var svc = MakeService(adb, MakeApk("app.apk"));

        var summary = await svc.RunAsync(Devices, new InstallOptions());

        var msg = summary.Failures[0].Message;
        Assert.Contains("INSTALL_FAILED_TEST", msg);   // 保留 adb 原始输出
        Assert.Contains("原因：", msg);                 // 追加人话原因
        Assert.Contains("建议：", msg);
    }

    [Fact]
    public async Task Failure_DoesNotBlockOtherTasks()
    {
        var adb = new FakeAdb();
        adb.FailOn.Add(("D2", "app.apk"));
        var svc = MakeService(adb, MakeApk("app.apk"));

        var summary = await svc.RunAsync(Devices, new InstallOptions());

        Assert.Equal(2, summary.Ok);
        Assert.Equal(1, summary.Fail);
        Assert.Single(summary.Failures);
        Assert.Equal("D2", summary.Failures[0].Serial);
    }

    [Fact]
    public async Task Force_ReinstallsEvenWhenVersionMatches()
    {
        var adb = new FakeAdb();
        adb.Installed["D1"] = 10;
        adb.Installed["D2"] = 10;
        adb.Installed["D3"] = 10;
        var svc = MakeService(adb, MakeApk("app.apk"));

        var summary = await svc.RunAsync(Devices, new InstallOptions { Force = true });

        Assert.Equal(0, summary.Skip);
        Assert.Equal(3, summary.Ok);
        Assert.Equal(3, adb.InstallCalls.Count);
    }

    [Fact]
    public async Task Downgrade_UninstallsFirst()
    {
        var adb = new FakeAdb();
        var svc = MakeService(adb, MakeApk("old.apk", code: 5));

        var summary = await svc.RunAsync(Devices, new InstallOptions
        {
            Downgrade = true,
            DowngradePackage = "com.example.app",
        });

        Assert.Equal(3, adb.UninstallCalls.Count);
        Assert.Equal(3, summary.Ok);
    }

    [Fact]
    public async Task Downgrade_UninstallsOncePerDevice_WithMultipleApks()
    {
        // 回滚的卸载是设备维度动作：勾选 2 个 APK 时每台设备仍只卸载一次
        var adb = new FakeAdb();
        var svc = MakeService(adb, MakeApk("old.apk", code: 5), MakeApk("old2.apk", code: 6));

        var summary = await svc.RunAsync(Devices, new InstallOptions
        {
            Downgrade = true,
            DowngradePackage = "com.example.app",
        });

        Assert.Equal(3, adb.UninstallCalls.Count);
        Assert.Equal(3, adb.UninstallCalls.Distinct().Count());
        Assert.Equal(6, adb.InstallCalls.Count);
        Assert.Equal(6, summary.Ok);
    }

    [Fact]
    public async Task Downgrade_DryRun_DoesNotUninstall()
    {
        var adb = new FakeAdb();
        var svc = MakeService(adb, MakeApk("old.apk", code: 5));

        await svc.RunAsync(Devices, new InstallOptions
        {
            Downgrade = true,
            DowngradePackage = "com.example.app",
            DryRun = true,
        });

        Assert.Empty(adb.UninstallCalls);
        Assert.Empty(adb.InstallCalls);
    }

    [Fact]
    public async Task PreParsedApks_AreReused_WithoutCallingParserAgain()
    {
        // 自动更新把仓库缓存里已解析好的 APK 直接传进来，不应再跑一遍 aapt
        var adb = new FakeAdb();
        var apks = new[] { MakeApk("app.apk") };
        var parser = new StubParser(apks);
        var source = new MemorySource(apks[0].Path);
        var history = new HistoryService(Path.Combine(Path.GetTempPath(), $"never-{Guid.NewGuid():N}.csv"));
        var svc = new InstallService(adb, parser, source, history, preParsedApks: apks);

        var summary = await svc.RunAsync(Devices, new InstallOptions());

        Assert.Equal(3, summary.Ok);
        Assert.Equal(0, parser.ParseCount);
    }

    [Fact]
    public async Task Launch_CallsAmStartAfterInstall()
    {
        var adb = new FakeAdb();
        var svc = MakeService(adb, MakeApk("app.apk"));

        await svc.RunAsync(Devices, new InstallOptions { LaunchAfterInstall = true });

        Assert.Equal(3, adb.LaunchCalls.Count);
    }

    [Fact]
    public async Task RecordSkipHistoryFalse_OmitsSkips_ButKeepsOkAndFail()
    {
        var historyFile = Path.Combine(Path.GetTempPath(), $"apk-skip-{Guid.NewGuid():N}.csv");
        try
        {
            var adb = new FakeAdb();
            adb.Installed["D1"] = 10;                       // 同版本 → 跳过
            adb.FailOn.Add(("D3", "app.apk"));               // 失败
            var apks = new[] { MakeApk("app.apk") };
            var svc = new InstallService(adb, new StubParser(apks),
                new MemorySource(apks[0].Path), new HistoryService(historyFile),
                recordSkipHistory: false);

            var summary = await svc.RunAsync(Devices, new InstallOptions());

            Assert.Equal(1, summary.Skip);
            Assert.Equal(1, summary.Ok);
            Assert.Equal(1, summary.Fail);
            var rows = new HistoryService(historyFile).ReadAll();
            Assert.Equal(3, rows.Count);                    // 表头 + 成功 + 失败
            Assert.DoesNotContain(rows, r => r.Length > 1 && r[1] == "跳过");
        }
        finally { if (File.Exists(historyFile)) File.Delete(historyFile); }
    }

    [Fact]
    public async Task RecordSkipHistoryTrue_WritesSkips()
    {
        var historyFile = Path.Combine(Path.GetTempPath(), $"apk-skip-{Guid.NewGuid():N}.csv");
        try
        {
            var adb = new FakeAdb();
            adb.Installed["D1"] = 10;
            var apks = new[] { MakeApk("app.apk") };
            var svc = new InstallService(adb, new StubParser(apks),
                new MemorySource(apks[0].Path), new HistoryService(historyFile));

            await svc.RunAsync(Devices, new InstallOptions());

            var rows = new HistoryService(historyFile).ReadAll();
            Assert.Contains(rows, r => r.Length > 1 && r[1] == "跳过");
        }
        finally { if (File.Exists(historyFile)) File.Delete(historyFile); }
    }
}
