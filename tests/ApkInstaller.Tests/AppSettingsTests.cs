using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class AppSettingsTests : IDisposable
{
    private readonly string _tempFile = Path.Combine(Path.GetTempPath(), $"apk-settings-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_tempFile)) File.Delete(_tempFile);
    }

    [Fact]
    public void Save_WritesConfig_And_Clone_IsIndependent()
    {
        var original = new AppSettings
        {
            AdbPath = @"C:\tools\adb.exe",
            AaptPath = @"C:\tools\aapt.exe",
            ApkDirectories = new List<string> { @"D:\devices\apks-current", @"D:\devices\apks-archive" },
            ScanSubdirectories = true,
            ExtraApkPaths = new List<string> { @"D:\extra\a.apk" },
            IgnoredDeviceSerials = new List<string> { "SER-1" },
            RepositoryFile = "my-apk-repository.json",
            Jobs = 4,
            ForceReinstall = true,
        };

        original.Save(_tempFile);

        Assert.True(File.Exists(_tempFile));
        var json = File.ReadAllText(_tempFile);
        Assert.Contains("C:\\\\tools\\\\adb.exe", json);
        Assert.Contains("\"Jobs\": 4", json);

        var clone = original.Clone();
        clone.Jobs = 8;
        clone.ForceReinstall = false;
        clone.ExtraApkPaths.Add(@"D:\extra\b.apk");
        clone.ApkDirectories.Add(@"D:\devices\apks-extra");
        clone.IgnoredDeviceSerials.Add("SER-2");

        Assert.Equal(4, original.Jobs);
        Assert.True(original.ForceReinstall);
        Assert.Equal(8, clone.Jobs);
        Assert.False(clone.ForceReinstall);
        // 设置页通过 Clone 编辑：APK 目录列表与额外路径必须保留且互不影响
        Assert.Equal(new[] { @"D:\devices\apks-current", @"D:\devices\apks-archive" }, original.ApkDirectories);
        Assert.Equal(3, clone.ApkDirectories.Count);
        Assert.Equal(@"D:\devices\apks-current", clone.ApkDirectories[0]);
        Assert.Equal("my-apk-repository.json", clone.RepositoryFile);
        Assert.True(clone.ScanSubdirectories);
        Assert.Single(original.ExtraApkPaths);
        Assert.Equal(2, clone.ExtraApkPaths.Count);
        // 设备隐藏名单同样不能因设置页编辑被串改
        Assert.Equal(new[] { "SER-1" }, original.IgnoredDeviceSerials);
        Assert.Equal(2, clone.IgnoredDeviceSerials.Count);
    }

    [Fact]
    public void Normalize_CleansIgnoredDeviceSerials()
    {
        var s = new AppSettings { IgnoredDeviceSerials = new List<string> { " ABC ", "", "   ", "ABC", "DEF" } };
        s.Normalize();
        Assert.Equal(new[] { "ABC", "DEF" }, s.IgnoredDeviceSerials);
    }

    [Fact]
    public void Normalize_MigratesLegacySingleDirectory_AndDeduplicates()
    {
        var legacy = new AppSettings { ApkDirectory = @"D:\old\apks" };
        legacy.Normalize();
        Assert.Equal(new[] { @"D:\old\apks" }, legacy.ApkDirectories);
        Assert.Null(legacy.ApkDirectory);

        var multi = new AppSettings
        {
            ApkDirectories = new List<string> { " apks ", "", @"D:\b", "APKS", @"D:\b" },
        };
        multi.Normalize();
        Assert.Equal(new[] { "apks", @"D:\b" }, multi.ApkDirectories);

        var empty = new AppSettings();
        empty.Normalize();
        Assert.Equal(new[] { "apks" }, empty.ApkDirectories);
    }

    [Fact]
    public void AutoRefreshRepository_DefaultsTrue_AndPersists()
    {
        var s = new AppSettings();
        Assert.True(s.AutoRefreshRepository);

        s.AutoRefreshRepository = false;
        s.Save(_tempFile);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_tempFile))!;
        Assert.False(loaded.AutoRefreshRepository);

        // 旧配置文件没有该字段时默认开启
        File.WriteAllText(_tempFile, "{\"Jobs\": 2}");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_tempFile))!;
        Assert.True(legacy.AutoRefreshRepository);
    }

    [Fact]
    public void TrayAndPaneSettings_HaveSafeDefaults_AndAreClamped()
    {
        var s = new AppSettings();
        Assert.True(s.TrayEnabled);
        Assert.True(s.MinimizeToTray);
        Assert.True(s.CloseToTray);
        Assert.True(s.TrayBalloonEnabled);
        Assert.False(s.RunAtStartup);
        Assert.Equal(28, s.DeviceColumnPercent);
        Assert.Equal(44, s.ApkColumnPercent);
        Assert.Equal(210, s.BottomPaneHeight);
        Assert.False(s.BottomPaneCollapsed);

        s.RunAtStartup = true;
        s.DeviceColumnPercent = 35;
        s.ApkColumnPercent = 50;
        s.BottomPaneHeight = 420;
        s.BottomPaneCollapsed = true;
        s.Save(_tempFile);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_tempFile))!;
        Assert.True(loaded.RunAtStartup);
        Assert.Equal(35, loaded.DeviceColumnPercent);
        Assert.Equal(50, loaded.ApkColumnPercent);
        Assert.Equal(420, loaded.BottomPaneHeight);
        Assert.True(loaded.BottomPaneCollapsed);

        var bad = new AppSettings { DeviceColumnPercent = 0, ApkColumnPercent = 0, BottomPaneHeight = 0 };
        bad.Normalize();
        Assert.Equal(28, bad.DeviceColumnPercent);
        Assert.Equal(44, bad.ApkColumnPercent);
        Assert.Equal(210, bad.BottomPaneHeight);
        bad.DeviceColumnPercent = 99;
        bad.ApkColumnPercent = 99;
        bad.BottomPaneHeight = 9999;
        bad.Normalize();
        Assert.Equal(60, bad.DeviceColumnPercent);
        Assert.Equal(80, bad.ApkColumnPercent);
        Assert.Equal(600, bad.BottomPaneHeight);
    }

    [Fact]
    public void AutoUpdateSettings_ArePersisted_AndClampedByNormalize()
    {
        var original = new AppSettings
        {
            AutoWatchEnabled = true,
            WatchIntervalSeconds = 2,
            AutoWatchDebounceSeconds = 7,
            AutoScheduleEnabled = true,
            AutoScheduleMinutes = 15,
            AutoCanaryCount = 2,
            AutoUpdateLaunch = true,
            AutoUpdateDryRun = true,
        };
        original.Save(_tempFile);

        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_tempFile))!;
        loaded.Normalize();
        Assert.True(loaded.AutoWatchEnabled);
        Assert.Equal(2, loaded.WatchIntervalSeconds);
        Assert.Equal(7, loaded.AutoWatchDebounceSeconds);
        Assert.True(loaded.AutoScheduleEnabled);
        Assert.Equal(15, loaded.AutoScheduleMinutes);
        Assert.Equal(2, loaded.AutoCanaryCount);
        Assert.True(loaded.AutoUpdateLaunch);
        Assert.True(loaded.AutoUpdateDryRun);

        var bad = new AppSettings
        {
            WatchIntervalSeconds = 0,
            AutoWatchDebounceSeconds = -5,
            AutoScheduleMinutes = 0,
            AutoCanaryCount = -1,
        };
        bad.Normalize();
        Assert.Equal(3, bad.WatchIntervalSeconds);
        Assert.Equal(0, bad.AutoWatchDebounceSeconds);
        Assert.Equal(30, bad.AutoScheduleMinutes);
        Assert.Equal(0, bad.AutoCanaryCount);
    }
}
