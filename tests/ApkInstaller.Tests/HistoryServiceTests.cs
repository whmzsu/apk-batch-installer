using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class HistoryServiceTests : IDisposable
{
    private readonly string _tempFile = Path.Combine(Path.GetTempPath(), $"apk-history-{Guid.NewGuid():N}.csv");

    public void Dispose()
    {
        if (File.Exists(_tempFile)) File.Delete(_tempFile);
    }

    private static InstallResult R(InstallStatus status, string msg) => new()
    {
        Serial = "DEV001",
        ApkName = "app.apk",
        Status = status,
        Message = msg,
    };

    private static ApkInfo Apk() => new()
    {
        Path = "/tmp/app.apk",
        PackageName = "com.example.app",
        VersionCode = 42,
        VersionName = "1.2.3",
    };

    [Fact]
    public void Append_WritesHeaderThenRows()
    {
        var svc = new HistoryService(_tempFile);
        svc.Append(R(InstallStatus.Ok, "Success"), Apk());
        svc.Append(R(InstallStatus.Fail, "Failure [INSTALL_FAILED_TEST, \"quoted\"]"), Apk());

        var rows = svc.ReadAll();
        Assert.Equal(3, rows.Count);
        Assert.Equal("时间", rows[0][0]);
        Assert.Equal("DEV001", rows[1][2]);
        Assert.Equal("com.example.app", rows[1][3]);
        Assert.Equal("42", rows[1][4]);
        Assert.Equal("失败", rows[2][1]);
        Assert.Equal("Failure [INSTALL_FAILED_TEST, \"quoted\"]", rows[2][7]);
    }

    [Fact]
    public void ReadAll_MissingFileReturnsEmpty()
    {
        var svc = new HistoryService(_tempFile);
        Assert.Empty(svc.ReadAll());
    }
}
