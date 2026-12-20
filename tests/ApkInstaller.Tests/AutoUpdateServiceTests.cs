using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class AutoUpdateServiceTests
{
    private sealed class FakeAdb : IAdbClient
    {
        public List<DeviceInfo> Devices { get; } = new();
        public Dictionary<string, long> Installed { get; } = new();
        public HashSet<(string, string)> FailOn { get; } = new();
        public List<(string Serial, string Apk)> InstallCalls { get; } = new();

        public Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DeviceInfo>>(Devices.ToList());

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
            Installed[serial] = 99;
            return Task.FromResult((true, "Success"));
        }

        public Task UninstallAsync(string serial, string packageName, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task LaunchAsync(string serial, string component, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class StubParser : IApkParser
    {
        private readonly IReadOnlyList<ApkInfo> _apks;
        public StubParser(IReadOnlyList<ApkInfo> apks) => _apks = apks;
        public ApkInfo Parse(string apkPath) => _apks.First(a => a.Path == apkPath);
    }

    private static ApkInfo Apk(string name, string pkg = "com.example.app", long code = 10) => new()
    {
        Path = Path.Combine(Path.GetTempPath(), name),
        PackageName = pkg,
        VersionCode = code,
        VersionName = "1.0",
    };

    private static DeviceInfo Online(string serial) => new() { Serial = serial, State = "device" };

    private static AutoUpdateContext MakeContext(
        FakeAdb adb,
        ApkInfo[] apks,
        bool watch = true,
        bool schedule = false,
        TimeSpan? debounce = null,
        TimeSpan? scheduleInterval = null,
        int canary = 0,
        IReadOnlyCollection<string>? ignored = null)
    {
        return new AutoUpdateContext
        {
            Settings = new AppSettings(),
            Adb = adb,
            Parser = new StubParser(apks),
            History = new HistoryService(Path.Combine(Path.GetTempPath(), $"auto-{Guid.NewGuid():N}.csv")),
            Apks = apks,
            WatchEnabled = watch,
            ScheduleEnabled = schedule,
            PollInterval = TimeSpan.FromMilliseconds(50),
            Debounce = debounce ?? TimeSpan.FromSeconds(5),
            ScheduleInterval = scheduleInterval ?? TimeSpan.FromMinutes(30),
            CanaryCount = canary,
            Jobs = 1,
            IgnoredSerials = ignored ?? Array.Empty<string>(),
        };
    }

    [Fact]
    public async Task NetworkOperationBusy_MakesAutoUpdateYield_WithoutConsumingPending()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        var adb = new FakeAdb();
        adb.Devices.Add(Online("D1"));
        var ctx = MakeContext(adb, new[] { Apk("app.apk") }, debounce: TimeSpan.FromSeconds(5));
        var networkBusy = true;
        using var svc = new AutoUpdateService(() => ctx, () => false, () => now, isNetworkBusy: () => networkBusy);

        await svc.PollOnceAsync();                  // 发现设备，进入防抖
        now = now.AddSeconds(6);
        await svc.PollOnceAsync();                  // 到点，但网络设备正在 connect/disconnect → 让路
        Assert.Empty(adb.InstallCalls);

        networkBusy = false;
        await svc.PollOnceAsync();                  // 不消耗 pending，下一轮补装
        Assert.Single(adb.InstallCalls);
    }

    [Fact]
    public async Task RunTargets_MarksCoordinatorBusyForWholePush()
    {
        var adb = new FakeAdb();
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks);
        var coordinator = new TaskCoordinator();
        using var svc = new AutoUpdateService(() => ctx, () => false, coordinator: coordinator);

        var observed = new List<bool>();
        svc.ResultReported += _ => observed.Add(coordinator.IsBusy);

        Assert.False(coordinator.IsBusy);
        var result = await svc.RunTargetsAsync(ctx, new[] { Online("D1") }, "测试");

        Assert.Equal(1, result.Total);
        Assert.Single(observed);
        Assert.True(observed[0]);      // 逐条结果回传时仍处于忙状态
        Assert.False(coordinator.IsBusy); // 推送结束后释放
    }

    [Fact]
    public async Task Watch_WaitsForDebounce_ThenInstallsOnlyNewDevice()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        var adb = new FakeAdb();
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => now);

        adb.Devices.Add(Online("D1"));
        await svc.PollOnceAsync();                 // t=0 发现设备，进入防抖等待
        Assert.Empty(adb.InstallCalls);

        now = now.AddSeconds(3);
        await svc.PollOnceAsync();                 // t=3 < 5 仍在防抖
        Assert.Empty(adb.InstallCalls);

        now = now.AddSeconds(2);
        await svc.PollOnceAsync();                 // t=5 到点安装
        Assert.Single(adb.InstallCalls);
        Assert.Equal("D1", adb.InstallCalls[0].Serial);

        now = now.AddMinutes(1);
        await svc.PollOnceAsync();                 // 已处理过，不重复触发
        Assert.Single(adb.InstallCalls);
    }

    [Fact]
    public async Task Watch_ReplugTriggersAgain_ButOfflineCancelsPending()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        var adb = new FakeAdb();
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => now);

        adb.Devices.Add(Online("D1"));
        await svc.PollOnceAsync();
        now = now.AddSeconds(6);
        await svc.PollOnceAsync();
        Assert.Single(adb.InstallCalls);

        // 拔掉再插上（防抖未到又拔出 → 取消）
        adb.Devices.Clear();
        await svc.PollOnceAsync();
        adb.Devices.Add(Online("D1"));
        await svc.PollOnceAsync();
        adb.Devices.Clear();
        await svc.PollOnceAsync();
        now = now.AddSeconds(10);
        await svc.PollOnceAsync();
        Assert.Single(adb.InstallCalls);           // 拔出后不再补装

        // 再次插上并等待防抖 → 再次触发
        adb.Devices.Add(Online("D1"));
        await svc.PollOnceAsync();
        now = now.AddSeconds(6);
        await svc.PollOnceAsync();
        Assert.Equal(2, adb.InstallCalls.Count);
    }

    [Fact]
    public async Task UnauthorizedDevice_EmitsStateChangeOnce_AndAgainOnTransition()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        var adb = new FakeAdb();
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => now);
        var events = new List<string>();
        svc.DeviceStateChanged += d => events.Add($"{d.Serial}:{d.State}");

        adb.Devices.Add(new DeviceInfo { Serial = "U1", State = "unauthorized" });
        await svc.PollOnceAsync();
        await svc.PollOnceAsync();                 // 状态未变，不重复通知
        Assert.Equal(new[] { "U1:unauthorized" }, events);
        Assert.Empty(adb.InstallCalls);

        adb.Devices[0] = Online("U1");             // 手机上点了「允许」→ 状态变为 device
        await svc.PollOnceAsync();
        Assert.Equal(new[] { "U1:unauthorized", "U1:device" }, events);
        Assert.Empty(adb.InstallCalls);            // 进入防抖等待，尚未安装

        now = now.AddSeconds(6);
        await svc.PollOnceAsync();
        Assert.Single(adb.InstallCalls);
    }

    [Fact]
    public async Task Watch_SkipsIgnoredDevices()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        var adb = new FakeAdb();
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks, ignored: new[] { "D1" });
        using var svc = new AutoUpdateService(() => ctx, () => false, () => now);

        adb.Devices.Add(Online("D1"));
        await svc.PollOnceAsync();
        now = now.AddSeconds(10);
        await svc.PollOnceAsync();

        Assert.Empty(adb.InstallCalls);
    }

    [Fact]
    public async Task Watch_WaitsWhileManualTaskIsBusy()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        var adb = new FakeAdb();
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks);
        var busy = true;
        using var svc = new AutoUpdateService(() => ctx, () => busy, () => now);

        adb.Devices.Add(Online("D1"));
        await svc.PollOnceAsync();
        now = now.AddSeconds(10);
        await svc.PollOnceAsync();                 // 手动任务进行中 → 让路，且不消耗 pending
        Assert.Empty(adb.InstallCalls);

        busy = false;
        await svc.PollOnceAsync();                 // 手动任务结束，下一轮立即补装
        Assert.Single(adb.InstallCalls);
    }

    [Fact]
    public async Task Schedule_RunsEveryIntervalForAllOnlineDevices()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        var adb = new FakeAdb { Devices = { Online("D1"), Online("D2") } };
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks, watch: false, schedule: true, scheduleInterval: TimeSpan.FromMinutes(30));
        using var svc = new AutoUpdateService(() => ctx, () => false, () => now);

        await svc.PollOnceAsync();                 // 初始化定时起点，不立即执行
        Assert.Empty(adb.InstallCalls);

        now = now.AddMinutes(29);
        await svc.PollOnceAsync();
        Assert.Empty(adb.InstallCalls);

        now = now.AddMinutes(1);
        await svc.PollOnceAsync();
        Assert.Equal(2, adb.InstallCalls.Count);

        now = now.AddMinutes(29);
        await svc.PollOnceAsync();
        Assert.Equal(2, adb.InstallCalls.Count);

        now = now.AddMinutes(1);
        await svc.PollOnceAsync();
        Assert.Equal(4, adb.InstallCalls.Count);
    }

    [Fact]
    public async Task Canary_StopsRemainingDevicesWhenFirstBatchFails()
    {
        var adb = new FakeAdb { Devices = { Online("D1"), Online("D2"), Online("D3") } };
        adb.FailOn.Add(("D1", "app.apk"));
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks, watch: false, canary: 1);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => DateTime.Now);

        var result = await svc.RunTargetsAsync(ctx, adb.Devices.ToList(), "测试灰度");

        Assert.True(result.StoppedAtCanary);
        Assert.Equal(1, result.Fail);
        Assert.Equal(3, result.Devices);
        Assert.Equal(new[] { "D1" }, adb.InstallCalls.Select(c => c.Serial).ToArray());
    }

    [Fact]
    public async Task Canary_PushesRemainingDevicesAfterBatchSucceeds()
    {
        var adb = new FakeAdb { Devices = { Online("D1"), Online("D2"), Online("D3") } };
        var apks = new[] { Apk("app.apk") };
        var ctx = MakeContext(adb, apks, watch: false, canary: 1);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => DateTime.Now);

        var result = await svc.RunTargetsAsync(ctx, adb.Devices.ToList(), "测试灰度");

        Assert.False(result.StoppedAtCanary);
        Assert.Equal(3, result.Ok);
        Assert.Equal(new[] { "D1", "D2", "D3" }, adb.InstallCalls.Select(c => c.Serial).OrderBy(s => s).ToArray());
    }

    [Fact]
    public async Task SameVersionIsSkipped_OnScheduledPass()
    {
        var adb = new FakeAdb { Devices = { Online("D1") } };
        adb.Installed["D1"] = 10;                  // 与仓库 APK versionCode 相同
        var apks = new[] { Apk("app.apk", code: 10) };
        var ctx = MakeContext(adb, apks, watch: false, canary: 0);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => DateTime.Now);

        var result = await svc.RunTargetsAsync(ctx, adb.Devices.ToList(), "测试同版本");

        Assert.Equal(0, result.Ok);
        Assert.Equal(1, result.Skip);
        Assert.Empty(adb.InstallCalls);
    }

    [Fact]
    public async Task EmptyRepository_LogsWarningAndDoesNotInstall()
    {
        var adb = new FakeAdb { Devices = { Online("D1") } };
        var apks = Array.Empty<ApkInfo>();
        var ctx = MakeContext(adb, apks, watch: false);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => DateTime.Now);
        AutoUpdateRunResult? completed = null;
        svc.RunCompleted += r => completed = r;

        var result = await svc.RunTargetsAsync(ctx, adb.Devices.ToList(), "测试空仓库");

        Assert.Empty(adb.InstallCalls);
        Assert.Equal(0, result.Total);
        Assert.NotNull(completed);
    }

    [Fact]
    public async Task RunTargets_DoesNotFloodHistoryWithSkips()
    {
        var adb = new FakeAdb { Devices = { Online("D1") } };
        adb.Installed["D1"] = 10;                    // 与仓库版本相同 → 定时巡检只产生跳过
        var ctx = MakeContext(adb, new[] { Apk("app.apk", code: 10) }, watch: false);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => DateTime.Now);
        try
        {
            var result = await svc.RunTargetsAsync(ctx, adb.Devices.ToList(), "定时检查");

            Assert.Equal(1, result.Skip);
            var rows = ctx.History.ReadAll();
            Assert.Empty(rows);                      // 一次 Append 都没有，文件根本不会创建
        }
        finally { if (File.Exists(ctx.History.FilePath)) File.Delete(ctx.History.FilePath); }
    }

    [Fact]
    public async Task RunTargets_StillRecordsFailuresInHistory()
    {
        var adb = new FakeAdb { Devices = { Online("D1") } };
        adb.FailOn.Add(("D1", "app.apk"));
        var ctx = MakeContext(adb, new[] { Apk("app.apk") }, watch: false);
        using var svc = new AutoUpdateService(() => ctx, () => false, () => DateTime.Now);
        try
        {
            var result = await svc.RunTargetsAsync(ctx, adb.Devices.ToList(), "定时检查");

            Assert.Equal(1, result.Fail);
            var rows = ctx.History.ReadAll();
            Assert.Equal(2, rows.Count);              // 表头 + 失败记录
            Assert.Equal("失败", rows[1][1]);
            Assert.Contains("INSTALL_FAILED_TEST", rows[1][7]);
        }
        finally { if (File.Exists(ctx.History.FilePath)) File.Delete(ctx.History.FilePath); }
    }
}
