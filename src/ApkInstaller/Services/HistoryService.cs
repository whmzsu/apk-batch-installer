using System.Globalization;
using System.Text;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>历史页一次加载的结果；Truncated 表示文件里还有更早的记录未显示。</summary>
public sealed record HistoryPage(IReadOnlyList<string[]> Rows, bool Truncated);

/// <summary>
/// 安装历史 CSV，与脚本 install-history.csv 同格式同列顺序，GUI 与脚本可共用。
/// 列：时间,结果,设备,包名,版本码,版本名,APK,详情
/// 详情可能含 adb 的多行输出，写入时把换行转义成字面 \n，保证「一条记录 = 物理一行」。
/// </summary>
public sealed class HistoryService
{
    /// <summary>界面一次最多显示的记录数（不含表头）。</summary>
    public const int DefaultMaxRecords = 2000;

    private readonly string _file;
    private static readonly string[] Header =
        { "时间", "结果", "设备", "包名", "版本码", "版本名", "APK", "详情" };

    public HistoryService(string file)
    {
        _file = file;
    }

    public string FilePath => _file;

    public void Append(InstallResult result, ApkInfo? apk)
    {
        var dir = Path.GetDirectoryName(_file);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (!File.Exists(_file))
            File.AppendAllText(_file, string.Join(",", Header.Select(Quote)) + "\n", Encoding.UTF8);

        var line = string.Join(",", new[]
        {
            Quote(result.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")),
            Quote(StatusText(result.Status)),
            Quote(result.Serial),
            Quote(apk?.PackageName ?? ""),
            Quote(apk?.VersionCode?.ToString(CultureInfo.InvariantCulture) ?? ""),
            Quote(apk?.VersionName ?? ""),
            Quote(result.ApkName),
            Quote(result.Message),
        });
        File.AppendAllText(_file, line + "\n", Encoding.UTF8);
    }

    /// <summary>读取全部历史（小规模文件或测试用）；界面请用 <see cref="ReadRecent"/>。</summary>
    public IReadOnlyList<string[]> ReadAll()
    {
        var rows = new List<string[]>();
        if (!File.Exists(_file)) return rows;
        foreach (var line in File.ReadAllLines(_file, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            rows.Add(ParseCsvLine(line));
        }
        return rows;
    }

    /// <summary>
    /// 只从文件尾部倒序读取最近 maxRecords 条记录，不把整个 CSV 读进内存，也不在 UI 线程上遍历全文件。
    /// 返回的行按文件顺序（表头在最前），更早的记录由 Truncated 标记。
    /// </summary>
    public HistoryPage ReadRecent(int maxRecords = DefaultMaxRecords)
    {
        if (maxRecords < 1) maxRecords = 1;
        if (!File.Exists(_file)) return new HistoryPage(Array.Empty<string[]>(), false);

        // 多取一行：用于判断表头是否也在读取范围内，并丢弃从文件中间开始的不完整首行
        var lines = ReadTailLines(maxRecords + 1, out var reachedStart);
        if (lines.Count == 0) return new HistoryPage(Array.Empty<string[]>(), false);

        if (reachedStart && ParseCsvLine(lines[0]).FirstOrDefault() == Header[0])
            lines.RemoveAt(0); // 表头，不重复添加

        var truncated = !reachedStart || lines.Count > maxRecords;
        var data = lines.Count > maxRecords
            ? lines.Skip(lines.Count - maxRecords).ToList()
            : lines;

        var rows = new List<string[]>(data.Count + 1) { Header };
        foreach (var line in data)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            rows.Add(ParseCsvLine(line));
        }
        return new HistoryPage(rows, truncated);
    }

    /// <summary>从文件尾部按块倒扫，最多返回 count 行（按文件顺序）。</summary>
    private List<string> ReadTailLines(int count, out bool reachedStart)
    {
        const int BlockSize = 8192;
        using var fs = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long pos = fs.Length;
        var chunks = new List<byte[]>();
        var lineBreaks = 0;
        while (pos > 0)
        {
            var size = (int)Math.Min(BlockSize, pos);
            pos -= size;
            var buf = new byte[size];
            fs.Position = pos;
            fs.ReadExactly(buf, 0, size);
            chunks.Add(buf);
            foreach (var b in buf) if (b == (byte)'\n') lineBreaks++;
            if (lineBreaks >= count + 1) break;
        }
        reachedStart = pos == 0;

        var total = chunks.Sum(c => c.Length);
        var all = new byte[total];
        var offset = 0;
        for (var i = chunks.Count - 1; i >= 0; i--)
        {
            Buffer.BlockCopy(chunks[i], 0, all, offset, chunks[i].Length);
            offset += chunks[i].Length;
        }

        // File.AppendAllText(..., Encoding.UTF8) 首次创建文件会写 BOM；手动倒扫解码要去掉它，
        // 否则表头首列会变成 "\uFEFF时间"，被误当成一条数据记录。
        var text = Encoding.UTF8.GetString(all);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        // 起点在文件中部时首行可能只截到半个 UTF-8 字符 / 半条记录，直接丢弃
        if (!reachedStart && lines.Count > 0) lines.RemoveAt(0);
        if (lines.Count > count) lines = lines.Skip(lines.Count - count).ToList();
        return lines;
    }

    private static string StatusText(InstallStatus s) => s switch
    {
        InstallStatus.Ok => "成功",
        InstallStatus.Skip => "跳过",
        InstallStatus.Fail => "失败",
        InstallStatus.Will => "将装",
        _ => s.ToString(),
    };

    /// <summary>引号按 CSV 规则双写；换行转成字面 \n，避免一条记录跨多个物理行。</summary>
    private static string Quote(string s) =>
        "\"" + s
            .Replace("\r\n", "\\n").Replace("\r", "\\n").Replace("\n", "\\n")
            .Replace("\"", "\"\"") + "\"";

    private static string[] ParseCsvLine(string line)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else sb.Append(c);
            }
            else
            {
                if (c == '"') inQuotes = true;
                else if (c == ',') { cells.Add(Unescape(sb.ToString())); sb.Clear(); }
                else sb.Append(c);
            }
        }
        cells.Add(Unescape(sb.ToString()));
        return cells.ToArray();
    }

    /// <summary>把写入时转义的换行还原成空格，保证表格单元格单行可读。</summary>
    private static string Unescape(string s) => s.Replace("\\n", " ");
}
