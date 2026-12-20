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
        var items = new[] { Item("b.apk"), Item("a.apk"), Item("c.apk") };
        var sorter = new ApkListSorter(5, ascending: true);
        Array.Sort(items, sorter);
        Assert.Equal(new[] { "a.apk", "b.apk", "c.apk" }, Names(items));
    }
}
