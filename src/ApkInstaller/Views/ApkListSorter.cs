using ApkInstaller.Models;
using System.Collections;

namespace ApkInstaller.Views;

/// <summary>
/// APK 列表列头点击排序器。按列索引从 ListViewItem.Tag 取 ApkInfo 比较：
/// versionCode 与大小按数值排，其余按字符串（忽略大小写）排。
/// </summary>
public sealed class ApkListSorter : IComparer
{
    private readonly int _column;
    private readonly bool _ascending;

    public ApkListSorter(int column, bool ascending)
    {
        _column = column;
        _ascending = ascending;
    }

    public int Compare(object? x, object? y)
    {
        if (x is not ListViewItem a || y is not ListViewItem b) return 0;
        var result = CompareCore(a.Tag as ApkInfo, b.Tag as ApkInfo);
        return _ascending ? result : -result;
    }

    private int CompareCore(ApkInfo? a, ApkInfo? b)
    {
        if (a is null && b is null) return 0;
        if (a is null) return -1;
        if (b is null) return 1;

        return _column switch
        {
            0 => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
            1 => string.Compare(a.PackageName ?? "", b.PackageName ?? "", StringComparison.OrdinalIgnoreCase),
            2 => string.Compare(a.VersionName ?? "", b.VersionName ?? "", StringComparison.OrdinalIgnoreCase),
            3 => (a.VersionCode ?? 0).CompareTo(b.VersionCode ?? 0),
            4 => a.SizeBytes.CompareTo(b.SizeBytes),
            5 => ComparePath(a.Path, b.Path),
            _ => 0,
        };
    }

    /// <summary>
    /// 按路径排序：先按所在目录排，同一目录内再按文件名排。
    /// 直接比较整条路径会因分隔符与字符混排打乱目录分组（如 "D:\a\b\z" vs "D:\a\b2\a"）。
    /// </summary>
    private static int ComparePath(string? pathA, string? pathB)
    {
        var a = pathA ?? "";
        var b = pathB ?? "";
        var dirCmp = string.Compare(Path.GetDirectoryName(a) ?? "", Path.GetDirectoryName(b) ?? "",
            StringComparison.OrdinalIgnoreCase);
        if (dirCmp != 0) return dirCmp;
        return string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
    }
}
