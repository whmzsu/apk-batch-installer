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

    [Fact]
    public void Append_EscapesNewlines_KeepsOnePhysicalLinePerRecord()
    {
        var svc = new HistoryService(_tempFile);
        svc.Append(R(InstallStatus.Fail, "Failure [INSTALL_FAILED_X]\r\n原因：签名不一致\n建议：先卸载"), Apk());
        svc.Append(R(InstallStatus.Ok, "Success"), Apk());

        Assert.Equal(3, File.ReadAllLines(_tempFile, System.Text.Encoding.UTF8).Length);
        var rows = svc.ReadAll();
        Assert.Equal(3, rows.Count);
        Assert.DoesNotContain("\n", rows[1][7]);
        Assert.DoesNotContain("\r", rows[1][7]);
        Assert.Contains("原因：签名不一致", rows[1][7]);
        Assert.Contains("建议：先卸载", rows[1][7]);
        Assert.Equal("Success", rows[2][7]);
    }

    [Fact]
    public void ReadRecent_ReturnsLastRowsInOrder_AndMarksTruncated()
    {
        var svc = new HistoryService(_tempFile);
        for (var i = 0; i < 30; i++) svc.Append(R(InstallStatus.Ok, $"msg-{i}"), Apk());

        var page = svc.ReadRecent(5);

        Assert.True(page.Truncated);
        Assert.Equal(6, page.Rows.Count);
        Assert.Equal("时间", page.Rows[0][0]);
        Assert.Equal("msg-25", page.Rows[1][7]);
        Assert.Equal("msg-29", page.Rows[5][7]);
    }

    [Fact]
    public void ReadRecent_WithoutTruncation_ReturnsAll()
    {
        var svc = new HistoryService(_tempFile);
        svc.Append(R(InstallStatus.Skip, "one"), Apk());
        svc.Append(R(InstallStatus.Fail, "two"), Apk());

        var page = svc.ReadRecent(100);

        Assert.False(page.Truncated);
        Assert.Equal(3, page.Rows.Count);
        Assert.Equal("跳过", page.Rows[1][1]);
        Assert.Equal("two", page.Rows[2][7]);
    }

    [Fact]
    public void ReadRecent_MissingFileReturnsEmpty()
    {
        var svc = new HistoryService(_tempFile);
        var page = svc.ReadRecent(10);
        Assert.Empty(page.Rows);
        Assert.False(page.Truncated);
    }

    [Fact]
    public void ReadRecent_TailScanKeepsMultibyteTextIntact()
    {
        var svc = new HistoryService(_tempFile);
        for (var i = 0; i < 400; i++)
            svc.Append(R(InstallStatus.Fail, $"第 {i} 次失败：设备未授权·点允许；建议：在设备屏幕上点允许 USB 调试"), Apk());

        var page = svc.ReadRecent(3);

        Assert.True(page.Truncated);
        Assert.Equal(4, page.Rows.Count);
        Assert.Equal("第 399 次失败：设备未授权·点允许；建议：在设备屏幕上点允许 USB 调试", page.Rows[3][7]);
    }
}
