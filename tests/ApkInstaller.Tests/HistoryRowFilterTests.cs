using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class HistoryRowFilterTests
{
    private static readonly string[] Header =
        { "时间", "结果", "设备", "包名", "版本码", "版本名", "APK", "详情" };

    private static readonly string[][] Rows =
    {
        new[] { "2026-12-20 22:01:00", "成功", "SER-1", "com.example.app", "10", "1.0", "app-v10.apk", "" },
        new[] { "2026-12-20 22:02:00", "失败", "SER-2", "com.example.other", "11", "1.1", "other-v11.apk", "INSTALL_FAILED_VERSION_DOWNGRADE：建议卸载后重装" },
        new[] { "2026-12-20 22:03:00", "跳过", "192.168.1.20:5555", "com.example.app", "10", "1.0", "app-v10.apk", "同版本跳过" },
    };

    [Fact]
    public void EmptyKeyword_MatchesEverything_AndReturnsOriginalList()
    {
        Assert.True(HistoryRowFilter.Matches(Header, null));
        Assert.True(HistoryRowFilter.Matches(Rows[0], "   "));
        Assert.Same(Rows, HistoryRowFilter.Filter(Rows, ""));
    }

    [Fact]
    public void Matches_IsCaseInsensitive_AndSearchesAllColumns()
    {
        Assert.True(HistoryRowFilter.Matches(Rows[1], "install_failed_version"));
        Assert.True(HistoryRowFilter.Matches(Rows[2], "192.168.1.20"));
        Assert.True(HistoryRowFilter.Matches(Rows[0], "ser-1"));
        Assert.False(HistoryRowFilter.Matches(Rows[0], "SER-2"));
    }

    [Fact]
    public void Filter_ReturnsOnlyMatchingRows()
    {
        Assert.Equal(2, HistoryRowFilter.Filter(Rows, "com.example.app").Count);
        Assert.Single(HistoryRowFilter.Filter(Rows, "失败"));
        Assert.Empty(HistoryRowFilter.Filter(Rows, "不存在的设备"));
    }
}
