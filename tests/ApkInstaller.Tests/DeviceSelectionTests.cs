using ApkInstaller.Models;
using Xunit;

namespace ApkInstaller.Tests;

public class DeviceSelectionTests
{
    private static DeviceInfo Dev(string serial, string state = "device") =>
        new() { Serial = serial, State = state };

    [Fact]
    public void FirstLoad_KeepsAllOnlineDevicesChecked()
    {
        var visible = new[] { Dev("A"), Dev("B", "offline"), Dev("C") };
        var result = DeviceSelection.RetainChecked(visible, new HashSet<string>(), hadItems: false);

        Assert.Equal(new[] { "A", "C" }, result.OrderBy(x => x));
        Assert.DoesNotContain("B", result); // 离线设备即使首次加载也不勾
    }

    [Fact]
    public void Refresh_KeepsOnlyPreviouslyCheckedDevices()
    {
        var visible = new[] { Dev("A"), Dev("B"), Dev("C"), Dev("D") };
        var previously = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "A", "C" };

        var result = DeviceSelection.RetainChecked(visible, previously, hadItems: true);

        Assert.Equal(new[] { "A", "C" }, result.OrderBy(x => x));
        // 用户此前手动取消勾选的 B、新出现的 D 都保持不勾，避免误装
        Assert.DoesNotContain("B", result);
        Assert.DoesNotContain("D", result);
    }

    [Fact]
    public void Refresh_OfflinedDeviceIsDroppedFromChecks()
    {
        var visible = new[] { Dev("A"), Dev("B", "offline") };
        var previously = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "A", "B" };

        var result = DeviceSelection.RetainChecked(visible, previously, hadItems: true);

        Assert.Contains("A", result);
        Assert.DoesNotContain("B", result);
    }

    [Fact]
    public void SerialComparison_IsCaseInsensitive()
    {
        var visible = new[] { Dev("emulator-5554") };
        var previously = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "EMULATOR-5554" };

        var result = DeviceSelection.RetainChecked(visible, previously, hadItems: true);

        Assert.Contains("emulator-5554", result);
    }

    [Fact]
    public void Refresh_AllUnchecked_StaysAllUnchecked()
    {
        var visible = new[] { Dev("A"), Dev("B") };

        var result = DeviceSelection.RetainChecked(visible, new HashSet<string>(), hadItems: true);

        Assert.Empty(result);
    }
}
