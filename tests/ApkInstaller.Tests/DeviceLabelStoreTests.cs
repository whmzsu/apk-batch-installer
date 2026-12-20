using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class DeviceLabelStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"apk-labels-{Guid.NewGuid():N}");
    private readonly string _file;

    public DeviceLabelStoreTests()
    {
        Directory.CreateDirectory(_dir);
        _file = Path.Combine(_dir, "device-labels.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* 临时目录清理失败不影响测试 */ }
    }

    private static DeviceLabel Label(string serial, string? alias = null, string? group = null,
        string? hw = null, params string[] tags) => new()
    {
        Serial = serial,
        Alias = alias,
        Group = group,
        HwSerial = hw,
        Tags = tags.ToList(),
    };

    [Fact]
    public void DisplayName_PrefersAliasThenLiveModelThenCachedModel()
    {
        var label = new DeviceLabel { Serial = "S1", Model = "SM-T500", Alias = "前台-1" };
        Assert.Equal("前台-1", label.DisplayName("Pixel 7"));

        label.Alias = null;
        Assert.Equal("Pixel 7", label.DisplayName("Pixel 7"));
        Assert.Equal("SM-T500", label.DisplayName(null));

        label.Alias = "  ";
        label.Model = null;
        Assert.Empty(label.DisplayName());
    }

    [Fact]
    public void GroupAndTagsText_JoinsGroupAndDistinctTags()
    {
        var label = Label("S1", group: "门店 A", tags: new[] { "常用", "测试机", "常用" });
        Assert.Equal("门店 A · 常用 · 测试机", label.GroupAndTagsText());
        Assert.Empty(Label("S1").GroupAndTagsText());
    }

    [Fact]
    public void Normalize_TrimsAndDeduplicatesTags()
    {
        var label = Label("  S1  ", alias: "  前台-1  ", group: "  门店 A  ", hw: " HW1 ",
            tags: new[] { " 常用 ", "常用", "", "测试机" });
        label.Normalize();
        Assert.Equal("S1", label.Serial);
        Assert.Equal("前台-1", label.Alias);
        Assert.Equal("门店 A", label.Group);
        Assert.Equal("HW1", label.HwSerial);
        Assert.Equal(new[] { "常用", "测试机" }, label.Tags);
    }

    [Fact]
    public void ParseTags_SplitsCommonSeparatorsAndDeduplicates()
    {
        var tags = DeviceLabelStore.ParseTags("常用,测试机；柜台 A、备用 常用");
        Assert.Equal(new[] { "常用", "测试机", "柜台", "A", "备用" }, tags);
        Assert.Empty(DeviceLabelStore.ParseTags(null));
        Assert.Empty(DeviceLabelStore.ParseTags("  ,  ; "));
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var store = new DeviceLabelStore(_file);
        store.Upsert(Label("S1", "前台-1", "门店 A", "HW1", "常用"));
        store.Save();

        Assert.True(File.Exists(_file));
        Assert.DoesNotContain("\"Devices\": null", File.ReadAllText(_file));
        var loaded = new DeviceLabelStore(_file);
        var label = loaded.Find("S1");
        Assert.NotNull(label);
        Assert.Equal("前台-1", label!.Alias);
        Assert.Equal("门店 A", label.Group);
        Assert.Equal(new[] { "常用" }, label.Tags);
        Assert.Equal("HW1", label.HwSerial);
    }

    [Fact]
    public void Load_CorruptFileBacksUpAndStartsEmpty()
    {
        File.WriteAllText(_file, "{ not json");
        var store = new DeviceLabelStore(_file);

        Assert.Empty(store.Devices);
        Assert.Contains("读取设备标签文件失败", store.LoadWarning);
        Assert.Equal("{ not json", File.ReadAllText(_file + ".corrupt"));
    }

    [Fact]
    public void Load_IgnoresEntriesWithoutSerial()
    {
        File.WriteAllText(_file,
            "{\"Version\":1,\"Devices\":[{\"Serial\":\"\"},{\"Serial\":\"S1\",\"Alias\":\"A\"},{\"Serial\":\"s1\",\"Alias\":\"B\"}]}");
        var store = new DeviceLabelStore(_file);
        Assert.Single(store.Devices);
        Assert.Equal("A", store.Devices[0].Alias);
    }

    [Fact]
    public void Find_IsCaseInsensitive()
    {
        var store = new DeviceLabelStore(_file);
        store.Upsert(Label("ABC123", alias: "柜台机"));
        Assert.Equal("柜台机", store.Find("abc123")?.Alias);
        Assert.Null(store.Find("OTHER"));
        Assert.Null(store.Find(null));
    }

    [Fact]
    public void Resolve_FallsBackToHardwareSerial()
    {
        var store = new DeviceLabelStore(_file);
        store.Upsert(Label("192.168.1.5:5555", alias: "柜台机", hw: "HW777"));

        var found = store.Resolve("192.168.1.5:37891", "HW777");
        Assert.NotNull(found);
        Assert.Equal("柜台机", found!.Alias);
        Assert.Null(store.Resolve("192.168.1.5:37891", null));
        Assert.Null(store.Resolve("192.168.1.5:37891", "OTHER"));
    }

    [Fact]
    public void Upsert_MigratesSerialWhenHardwareSerialMatches()
    {
        var store = new DeviceLabelStore(_file);
        store.Upsert(Label("192.168.1.5:5555", alias: "柜台机", group: "门店 A", hw: "HW777", "常用"));
        store.Save();

        // Android 11+ 无线调试端口轮换：同一台硬件换了 ip:port
        store.Upsert(Label("192.168.1.5:41234", alias: "柜台机", group: "门店 A", hw: "HW777", "常用"));
        store.Save();

        Assert.Single(store.Devices);
        Assert.Equal("192.168.1.5:41234", store.Devices[0].Serial);
        Assert.Null(store.Find("192.168.1.5:5555"));
        Assert.Equal("柜台机", new DeviceLabelStore(_file).Find("192.168.1.5:41234")?.Alias);
    }

    [Fact]
    public void Upsert_ReplacesWholeLabel_AndRemoveClears()
    {
        var store = new DeviceLabelStore(_file);
        store.Upsert(Label("S1", "旧别名", "旧分组", "HW1", "常用"));
        store.Upsert(Label("S1", group: "新分组"));
        Assert.Single(store.Devices);
        Assert.Null(store.Devices[0].Alias);
        Assert.Equal("新分组", store.Devices[0].Group);
        Assert.Empty(store.Devices[0].Tags);
        Assert.Equal("HW1", store.Devices[0].HwSerial);

        store.Remove(new[] { "s1" });
        Assert.Empty(store.Devices);
    }

    [Fact]
    public void Upsert_EmptySerialThrows()
    {
        var store = new DeviceLabelStore(_file);
        Assert.Throws<ArgumentException>(() => store.Upsert(Label("  ")));
    }

    [Fact]
    public void GroupsAndTags_AreSortedAndDistinct()
    {
        var store = new DeviceLabelStore(_file);
        store.Upsert(Label("S1", group: "门店 B", tags: new[] { "常用", "备用" }));
        store.Upsert(Label("S2", group: "门店 A", tags: new[] { "常用", "测试机" }));
        store.Upsert(Label("S3", group: "门店 a"));

        Assert.Equal(new[] { "门店 A", "门店 B" }, store.Groups);
        Assert.Equal(new[] { "备用", "常用", "测试机" }, store.Tags);
    }

    [Fact]
    public void Save_RaisesChanged()
    {
        var store = new DeviceLabelStore(_file);
        var fired = 0;
        store.Changed += () => fired++;
        store.Upsert(Label("S1", alias: "A"));
        Assert.Equal(0, fired);       // Upsert 只改内存，不落盘
        store.Save();
        Assert.Equal(1, fired);
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var original = Label("S1", "前台", "门店 A", "HW1", "常用");
        var copy = original.Clone();
        copy.Alias = "后台";
        copy.Tags.Add("备用");
        Assert.Equal("前台", original.Alias);
        Assert.Single(original.Tags);
    }
}
