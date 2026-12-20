using ApkInstaller.Models;
using Xunit;

namespace ApkInstaller.Tests;

public class InstallSummaryTests
{
    private static InstallResult R(string serial, string apk, InstallStatus status) => new()
    {
        Serial = serial,
        ApkName = apk,
        Status = status,
    };

    [Fact]
    public void Add_CountsFourDimensions()
    {
        var s = new InstallSummary();
        s.Add(R("D1", "a.apk", InstallStatus.Ok));
        s.Add(R("D1", "b.apk", InstallStatus.Skip));
        s.Add(R("D2", "a.apk", InstallStatus.Fail));
        s.Add(R("D2", "b.apk", InstallStatus.Will));

        Assert.Equal(4, s.Total);
        Assert.Equal(1, s.Ok);
        Assert.Equal(1, s.Skip);
        Assert.Equal(1, s.Fail);
        Assert.Equal(1, s.Will);
        Assert.Single(s.Failures);
    }

    [Fact]
    public void Add_GroupsByDeviceAndApk()
    {
        var s = new InstallSummary();
        s.Add(R("D1", "a.apk", InstallStatus.Ok));
        s.Add(R("D1", "b.apk", InstallStatus.Fail));
        s.Add(R("D2", "a.apk", InstallStatus.Ok));

        Assert.Equal(2, s.ByDevice["D1"].Ok + s.ByDevice["D1"].Fail);
        Assert.Equal(1, s.ByDevice["D2"].Ok);
        Assert.Equal(2, s.ByApk["a.apk"].Ok);
        Assert.Equal(1, s.ByApk["b.apk"].Fail);
    }
}
