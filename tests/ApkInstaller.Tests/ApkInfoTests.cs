using ApkInstaller.Models;
using Xunit;

namespace ApkInstaller.Tests;

public class ApkInfoTests : IDisposable
{
    private readonly string _tempFile = Path.Combine(Path.GetTempPath(), $"apk-size-{Guid.NewGuid():N}.apk");

    public void Dispose()
    {
        if (File.Exists(_tempFile)) File.Delete(_tempFile);
    }

    [Fact]
    public void SizeText_FormatsHumanReadable()
    {
        var apk = new ApkInfo { Path = _tempFile };
        Assert.Equal("-", apk.SizeText); // 文件不存在

        File.WriteAllBytes(_tempFile, new byte[512]);
        Assert.Equal(512, apk.SizeBytes);
        Assert.Equal("512 B", apk.SizeText);

        File.WriteAllBytes(_tempFile, new byte[2 * 1024]);
        Assert.Equal("2.0 KB", apk.SizeText);

        File.WriteAllBytes(_tempFile, new byte[3 * 1024 * 1024]);
        Assert.Equal("3.0 MB", apk.SizeText);
    }
}
