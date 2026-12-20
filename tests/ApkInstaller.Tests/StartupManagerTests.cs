using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class StartupManagerTests
{
    [Fact]
    public void BuildCommand_QuotesPath_AndAddsTrayArgument()
    {
        Assert.Equal("\"C:\\Program Files\\ApkInstaller\\ApkInstaller.exe\" --tray",
            StartupManager.BuildCommand(@"C:\Program Files\ApkInstaller\ApkInstaller.exe"));
        Assert.Equal("\"D:\\tools\\ApkInstaller.exe\"",
            StartupManager.BuildCommand(@"D:\tools\ApkInstaller.exe", false));
        // 已带引号的输入不重复加引号
        Assert.Equal("\"D:\\tools\\ApkInstaller.exe\" --tray",
            StartupManager.BuildCommand("\"D:\\tools\\ApkInstaller.exe\""));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\ApkInstaller\\ApkInstaller.exe\" --tray", @"C:\Program Files\ApkInstaller\ApkInstaller.exe")]
    [InlineData(@"D:\tools\ApkInstaller.exe --tray", @"D:\tools\ApkInstaller.exe")]
    [InlineData(@"D:\tools\ApkInstaller.exe", @"D:\tools\ApkInstaller.exe")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ExtractExecutablePath_HandlesQuotedBareAndEmpty(string? command, string expected)
    {
        Assert.Equal(expected, StartupManager.ExtractExecutablePath(command));
    }

    [Fact]
    public void StartsInTray_DetectsArgument()
    {
        Assert.True(StartupManager.StartsInTray("\"C:\\app\\ApkInstaller.exe\" --tray"));
        Assert.True(StartupManager.StartsInTray("\"C:\\app\\ApkInstaller.exe\" --TRAY"));
        Assert.False(StartupManager.StartsInTray("\"C:\\app\\ApkInstaller.exe\""));
        Assert.False(StartupManager.StartsInTray(null));
    }
}
