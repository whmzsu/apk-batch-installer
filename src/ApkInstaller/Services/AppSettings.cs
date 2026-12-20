using System.Text.Json;

namespace ApkInstaller.Services;

/// <summary>
/// appsettings.json 的强类型配置 + 加载器。
/// 发布日期：从 exe 所在目录读取；开发期：从当前目录读取。
/// </summary>
public sealed class AppSettings
{
    public string AdbPath { get; set; } = "adb";
    public string AaptPath { get; set; } = "";
    public string ApkDirectory { get; set; } = "apks";
    public string HistoryFile { get; set; } = "install-history.csv";
    public int Jobs { get; set; } = 1;
    public int WatchIntervalSeconds { get; set; } = 3;
    public bool ForceReinstall { get; set; }
    public bool SkipVersionCheck { get; set; }
    public bool DryRun { get; set; }
    public bool LaunchAfterInstall { get; set; }

    /// <summary>相对路径统一基于 exe 所在目录解析。</summary>
    public string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        return Path.IsPathRooted(path)
            ? path
            : Path.Combine(AppContext.BaseDirectory, path);
    }

    public string ResolvedApkDirectory => ResolvePath(ApkDirectory);
    public string ResolvedHistoryFile => ResolvePath(HistoryFile);

    public static AppSettings Load()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "appsettings.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json"),
        };
        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<AppSettings>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                }) ?? new AppSettings();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"读取配置失败 {path}: {ex.Message}");
            }
        }
        return new AppSettings();
    }

    public void Save(string path)
    {
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}
