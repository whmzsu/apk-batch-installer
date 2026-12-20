using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class LocalDirectoryApkSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"apk-source-{Guid.NewGuid():N}");

    public LocalDirectoryApkSourceTests()
    {
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        File.WriteAllText(Path.Combine(_root, "top.apk"), "");
        File.WriteAllText(Path.Combine(_root, "sub", "nested.apk"), "");
        File.WriteAllText(Path.Combine(_root, "readme.txt"), "");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Default_OnlyTopLevel()
    {
        var result = await new LocalDirectoryApkSource(_root).ListApksAsync();
        Assert.Single(result);
        Assert.EndsWith("top.apk", result[0]);
    }

    [Fact]
    public async Task Recursive_IncludesSubdirectories()
    {
        var result = await new LocalDirectoryApkSource(_root, recursive: true).ListApksAsync();
        Assert.Equal(2, result.Count);
        Assert.Contains(result, p => p.EndsWith("top.apk"));
        Assert.Contains(result, p => p.EndsWith("nested.apk"));
    }
}
