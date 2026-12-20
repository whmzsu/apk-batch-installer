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
            ApkDirectory = @"D:\devices\apks-current",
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

        Assert.Equal(4, original.Jobs);
        Assert.True(original.ForceReinstall);
        Assert.Equal(8, clone.Jobs);
        Assert.False(clone.ForceReinstall);
        // 设置页通过 Clone 编辑：APK 目录与额外路径必须保留且互不影响
        Assert.Equal(@"D:\devices\apks-current", clone.ApkDirectory);
        Assert.Equal("my-apk-repository.json", clone.RepositoryFile);
        Assert.True(clone.ScanSubdirectories);
        Assert.Single(original.ExtraApkPaths);
        Assert.Equal(2, clone.ExtraApkPaths.Count);
    }
}
