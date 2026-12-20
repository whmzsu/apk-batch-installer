using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class ApkSelectionTests
{
    private static ApkInfo Apk(string path, string? pkg, long? code) => new()
    {
        Path = path,
        PackageName = pkg,
        VersionCode = code,
        VersionName = code?.ToString(),
    };

    [Fact]
    public void LatestPerPackage_PicksHighestVersionCode()
    {
        var apks = new[]
        {
            Apk(@"C:\repo\app-v1.apk", "com.example.app", 1),
            Apk(@"C:\repo\app-v3.apk", "com.example.app", 3),
            Apk(@"C:\repo\app-v2.apk", "com.example.app", 2),
            Apk(@"C:\repo\other-v7.apk", "com.example.other", 7),
        };

        var picked = ApkSelection.LatestPerPackage(apks);

        Assert.Equal(2, picked.Count);
        Assert.Equal("com.example.app", picked[0].PackageName);
        Assert.Equal(3, picked[0].VersionCode);
        Assert.Equal("com.example.other", picked[1].PackageName);
        Assert.Equal(7, picked[1].VersionCode);
    }

    [Fact]
    public void LatestPerPackage_ExcludesUnparsedApks()
    {
        var apks = new[]
        {
            Apk(@"C:\repo\broken.apk", null, null),
            Apk(@"C:\repo\nocode.apk", "com.example.app", null),
            Apk(@"C:\repo\ok.apk", "com.example.app", 5),
        };

        var picked = ApkSelection.LatestPerPackage(apks);

        var only = Assert.Single(picked);
        Assert.Equal("ok.apk", only.Name);
    }

    [Fact]
    public void LatestPerPackage_PackageNameIsCaseInsensitive()
    {
        var apks = new[]
        {
            Apk(@"C:\repo\a.apk", "com.Example.App", 2),
            Apk(@"C:\repo\b.apk", "COM.EXAMPLE.APP", 9),
        };

        var only = Assert.Single(ApkSelection.LatestPerPackage(apks));
        Assert.Equal(9, only.VersionCode);
    }
}
