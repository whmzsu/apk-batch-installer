using System.Globalization;
using System.Text;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// 安装历史 CSV，与脚本 install-history.csv 同格式同列顺序，GUI 与脚本可共用。
/// 列：时间,结果,设备,包名,版本码,版本名,APK,详情
/// </summary>
public sealed class HistoryService
{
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

    /// <summary>读取全部历史；文件不存在返回空列表。</summary>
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

    private static string StatusText(InstallStatus s) => s switch
    {
        InstallStatus.Ok => "成功",
        InstallStatus.Skip => "跳过",
        InstallStatus.Fail => "失败",
        InstallStatus.Will => "将装",
        _ => s.ToString(),
    };

    private static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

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
                else if (c == ',') { cells.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
        }
        cells.Add(sb.ToString());
        return cells.ToArray();
    }
}
