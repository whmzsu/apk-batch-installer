using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class AutoUpdateStatusTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 22, 30, 0);

    private static AutoUpdateRunResult Result(int ok = 3, int skip = 12, int fail = 0) =>
        new(ok, skip, fail, 5, 3, false, "定时检查（每 30 分钟）");

    private sealed class FakeAdb : IAdbClient
    {
        public Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DeviceInfo>>(Array.Empty<DeviceInfo>());
        public Task<long?> GetVersionCodeAsync(string serial, string packageName, CancellationToken ct = default) =>
            Task.FromResult<long?>(null);
        public Task<(bool Success, string Output)> InstallAsync(string serial, string apkPath, CancellationToken ct = default) =>
            Task.FromResult((true, "Success"));
        public Task UninstallAsync(string serial, string packageName, CancellationToken ct = default) => Task.CompletedTask;
        public Task LaunchAsync(string serial, string component, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static AutoUpdateContext MakeContext(bool schedule = false) => new()
    {
        Settings = new AppSettings(),
        Adb = new FakeAdb(),
        Parser = new StubParser(),
        History = new HistoryService(Path.Combine(Path.GetTempPath(), $"status-{Guid.NewGuid():N}.csv")),
        Apks = Array.Empty<ApkInfo>(),
        WatchEnabled = !schedule,
        ScheduleEnabled = schedule,
        PollInterval = TimeSpan.FromMilliseconds(10),
        ScheduleInterval = TimeSpan.FromMinutes(1),
    };

    private sealed class StubParser : IApkParser
    {
        public ApkInfo Parse(string apkPath) => new() { Path = apkPath };
    }

    [Fact]
    public void ModeText_CoversAllCombinations()
    {
        Assert.Equal("监听插入设备 + 定时窗口",
            new AutoUpdateStatus(true, true, null, null, null, false).ModeText);
        Assert.Equal("监听插入设备",
            new AutoUpdateStatus(true, false, null, null, null, false).ModeText);
        Assert.Equal("定时窗口",
            new AutoUpdateStatus(false, true, null, null, null, false).ModeText);
        Assert.Equal("未启用",
            new AutoUpdateStatus(false, false, null, null, null, false).ModeText);
    }

    [Fact]
    public void ShortText_ShowsLastRunAndNextSchedule()
    {
        Assert.Equal("自动更新: 未启用",
            new AutoUpdateStatus(false, false, null, null, null, false).ShortText(Now));
        Assert.Equal("自动更新: 正在推送…",
            new AutoUpdateStatus(true, false, null, null, null, true).ShortText(Now));

        var status = new AutoUpdateStatus(true, true, Now.AddMinutes(-10), Result(), Now.AddMinutes(20), false);
        var text = status.ShortText(Now);
        Assert.Contains("上次 22:20 成功3/跳过12/失败0", text);
        Assert.Contains("下次 22:50", text);

        var waiting = new AutoUpdateStatus(true, true, null, null, Now.AddMinutes(5), false);
        Assert.Contains("尚未完成过一轮", waiting.ShortText(Now));
    }

    [Fact]
    public void DetailText_ContainsLastRunNextScheduleAndResult()
    {
        var status = new AutoUpdateStatus(true, true, Now.AddMinutes(-10), Result(), Now.AddMinutes(20), false);
        var detail = status.DetailText(Now);
        Assert.Contains("模式: 监听插入设备 + 定时窗口", detail);
        Assert.Contains("本轮结果: 成功 3 / 跳过 12 / 失败 0", detail);
        Assert.Contains("上次完成: 2026-12-20 22:20:00", detail);
        Assert.Contains("下次预计: 2026-12-20 22:50:00（约 20 分钟后）", detail);

        var empty = new AutoUpdateStatus(false, false, null, null, null, false);
        Assert.Contains("本轮结果: 尚未完成过一轮", empty.DetailText(Now));
        Assert.Contains("下次预计: 无定时窗口", empty.DetailText(Now));
    }

    [Fact]
    public async Task Service_GetStatus_ReflectsCompletedRun_AndFiresStatusChanged()
    {
        var clockNow = Now;
        var changes = 0;
        var service = new AutoUpdateService(() => MakeContext(), () => false, clock: () => clockNow);
        service.StatusChanged += () => changes++;

        var settings = new AppSettings { AutoWatchEnabled = true, AutoScheduleEnabled = false };
        var before = service.GetStatus(settings);
        Assert.True(before.Enabled);
        Assert.Null(before.LastRunAt);
        Assert.False(before.Pushing);

        var ctx = MakeContext();
        await service.RunTargetsAsync(ctx,
            new[] { new DeviceInfo { Serial = "SER-1", State = "device" } }, "测试");

        var after = service.GetStatus(settings);
        Assert.NotNull(after.LastResult);
        Assert.Equal(Now, after.LastRunAt);
        Assert.False(after.Pushing);
        Assert.Null(after.NextScheduleAt); // 未启用定时窗口
        Assert.True(changes >= 2);        // 开始推送 + 完成推送
        service.Dispose();
    }

    [Fact]
    public async Task Service_GetStatus_NextScheduleAt_FollowsInterval()
    {
        var clockNow = Now;
        var service = new AutoUpdateService(() => MakeContext(schedule: true), () => false,
            clock: () => clockNow);
        var settings = new AppSettings { AutoScheduleEnabled = true, AutoScheduleMinutes = 1 };

        await service.PollOnceAsync();           // 首轮只记起点
        clockNow = clockNow.AddMinutes(2);
        await service.PollOnceAsync();           // 定时到期，刷新起点

        var status = service.GetStatus(settings);
        Assert.Equal(clockNow.AddMinutes(1), status.NextScheduleAt);
        service.Dispose();
    }
}
