namespace ApkInstaller.Services;

/// <summary>历史页关键字定位（P2）：纯函数，界面只负责把过滤后的行填进表格。</summary>
public static class HistoryRowFilter
{
    /// <summary>一行里任一单元格包含关键字即命中；空白关键字命中全部。</summary>
    public static bool Matches(IReadOnlyList<string> row, string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        var needle = keyword.Trim();
        foreach (var cell in row)
        {
            if (cell != null && cell.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>过滤数据行（不含表头）；返回只读列表，空关键字时直接返回原列表。</summary>
    public static IReadOnlyList<string[]> Filter(IReadOnlyList<string[]> rows, string? keyword)
    {
        if (rows == null) return Array.Empty<string[]>();
        if (string.IsNullOrWhiteSpace(keyword)) return rows;
        return rows.Where(r => Matches(r, keyword)).ToList();
    }
}
