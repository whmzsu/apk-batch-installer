using ApkInstaller.Models;
using ApkInstaller.Views;
using Xunit;

namespace ApkInstaller.Tests;

public class ApkListSorterTests
{
    private static ListViewItem Item(string name, string? pkg = null, string? ver = null, long? code = null, long size = 0)
    {
        var path = Path.Combine(Path.GetTempPath(), name);
        var apk = new ApkInfo
        {
            Path = path,
            PackageName = pkg,
            VersionName = ver,
            VersionCode = code,
        };
        return new ListViewItem(name) { Tag = apk };
    }

    private static string[] Names(ListViewItem[] items) => items.Select(i => i.Text).ToArray();

    [Fact]
    public void SortsByName_AscendingAndDescending()
    {
        var items = new[] { Item("b.apk"), Item("a.apk"), Item("c.apk") };
        var asc = new ApkListSorter(0, ascending: true);
        var desc = new ApkListSorter(0, ascending: false);

        var a = (ListViewItem[])items.Clone();
        var d = (ListViewItem[])items.Clone();
        Array.Sort(a, asc);
        Array.Sort(d, desc);
        Assert.Equal(new[] { "a.apk", "b.apk", "c.apk" }, Names(a));
        Assert.Equal(new[] { "c.apk", "b.apk", "a.apk" }, Names(d));
    }

    [Fact]
    public void SortsVersionCode_ByNumberNotText()
    {
        var items = new[] { Item("9.apk", code: 9), Item("10.apk", code: 10), Item("2.apk", code: 2) };
        var sorter = new ApkListSorter(3, ascending: true);
        Array.Sort(items, sorter);
        Assert.Equal(new[] { "2.apk", "9.apk", "10.apk" }, Names(items));
    }

    [Fact]
    public void SortsByFullPath_Column5()
    {
        // 先按目录分组排序，同一目录内再按文件名排序
        ListViewItem At(string path) => new(Path.GetFileName(path)) { Tag = new ApkInfo { Path = path } };
        var items = new[]
        {
            At(@"D:\apks\z-dir\b.apk"),
            At(@"D:\apks\a-dir\z.apk"),
            At(@"D:\apks\a-dir\a.apk"),
            At(@"D:\apks\b2\a.apk"),
        };
        Array.Sort(items, new ApkListSorter(5, ascending: true));
        Assert.Equal(
            new[] { @"D:\apks\a-dir\a.apk", @"D:\apks\a-dir\z.apk", @"D:\apks\b2\a.apk", @"D:\apks\z-dir\b.apk" },
            items.Select(i => ((ApkInfo)i.Tag!).Path));
    }

    [Fact]
    public void SortsSize_ByBytesNotFormattedText()
    {
        // 不同单位（B/KB/MB）混排时必须按真实字节数比较，而不是按显示文本
        var dir = Path.Combine(Path.GetTempPath(), "apk-sort-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var big = Path.Combine(dir, "big.apk");
            var small = Path.Combine(dir, "small.apk");
            var mid = Path.Combine(dir, "mid.apk");
            File.WriteAllBytes(big, new byte[3 * 1024 * 1024]);
            File.WriteAllBytes(small, new byte[900]);
            File.WriteAllBytes(mid, new byte[2 * 1024]);

            ListViewItem Make(string p) => new(Path.GetFileName(p)) { Tag = new ApkInfo { Path = p } };
            var items = new[] { Make(big), Make(small), Make(mid) };
            Array.Sort(items, new ApkListSorter(4, ascending: true));

            Assert.Equal(new[] { "small.apk", "mid.apk", "big.apk" }, Names(items));
            Assert.Equal("900 B", ((ApkInfo)items[0].Tag!).SizeText);
            Assert.Equal("2.0 KB", ((ApkInfo)items[1].Tag!).SizeText);
            Assert.Equal("3.0 MB", ((ApkInfo)items[2].Tag!).SizeText);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
