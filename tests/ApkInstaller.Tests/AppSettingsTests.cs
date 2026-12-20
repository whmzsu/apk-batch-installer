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
}
