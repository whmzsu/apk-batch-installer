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

        Assert.Equal(4, original.Jobs);
        Assert.True(original.ForceReinstall);
        Assert.Equal(8, clone.Jobs);
        Assert.False(clone.ForceReinstall);
    }
}
