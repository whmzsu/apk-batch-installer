using System.Text.Json;

namespace ApkInstaller.Services;

/// <summary>
/// appsettings.json 的强类型配置 + 加载器。
/// 发布日期：从 exe 所在目录读取；开发期：从当前目录读取。
/// </summary>
public sealed class AppSettings
{
    /// <summary>绿色便携：配置文件固定放在 exe 同目录。</summary>
    public static string DefaultConfigPath => Path.Combine(AppContext.BaseDirectory, "appsettings.json");

    public string AdbPath { get; set; } = "adb";
    public string AaptPath { get; set; } = "";
    public string ApkDirectory { get; set; } = "apks";

    /// <summary>是否递归扫描 APK 目录的子目录。</summary>
    public bool ScanSubdirectories { get; set; }

    /// <summary>旧版拖拽额外 APK 路径；首次加载时会自动迁移进仓库文件（RepositoryFile）。</summary>
    public List<string> ExtraApkPaths { get; set; } = new();

    /// <summary>APK 仓库（条目清单 + 元数据缓存）文件。</summary>
    public string RepositoryFile { get; set; } = "apk-repository.json";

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
    public string ResolvedRepositoryFile => ResolvePath(RepositoryFile);
    public string ResolvedHistoryFile => ResolvePath(HistoryFile);

    /// <summary>
    /// 解析 adb 可执行文件。GUI 进程不继承 Git Bash 的 PATH，且 ~/bin/adb 是 shell 脚本
    /// 无法被 Process.Start 直接执行，故先探测常见真实 exe 位置，再回退到配置值。
    /// </summary>
    public string ResolvedAdbPath => ResolveTool("adb.exe", AdbPath);

    /// <summary>解析 aapt（APK 元数据解析用），同样自动探测 SDK 常见位置。</summary>
    public string ResolvedAaptPath => ResolveTool("aapt.exe", AaptPath);

    private static string ResolveTool(string exeName, string configured)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string>();

        // 配置里若给了绝对路径且存在，优先用
        if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathRooted(configured) && File.Exists(configured))
            candidates.Add(configured);

        // 常见安装位置（覆盖本机环境）
        candidates.AddRange(new[]
        {
            $@"D:\workbuddy\common_tools\platform-tools\{exeName}",
            Path.Combine(local, "Android", "Sdk", "platform-tools", exeName),
            Path.Combine(user, "AppData", "Local", "Android", "Sdk", "platform-tools", exeName),
        });
        if (exeName.Equals("aapt.exe", StringComparison.OrdinalIgnoreCase))
        {
            // aapt 在 build-tools/<版本>/ 下，挑版本号最大的
            var btRoot = Path.Combine(local, "Android", "Sdk", "build-tools");
            if (Directory.Exists(btRoot))
            {
                foreach (var d in Directory.GetDirectories(btRoot).OrderByDescending(x => x))
                    candidates.Add(Path.Combine(d, "aapt.exe"));
            }
        }

        var found = candidates.FirstOrDefault(File.Exists);
        if (found != null) return found;

        // 都没找到：回退到配置值（裸名 "adb" 交给系统 PATH，报错时也直观）
        return string.IsNullOrWhiteSpace(configured) ? exeName : configured;
    }

    public static AppSettings Load()
    {
        var candidates = new[]
        {
            DefaultConfigPath,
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

    /// <summary>保存到 exe 同目录的 appsettings.json。</summary>
    public void Save() => Save(DefaultConfigPath);

    /// <summary>深拷贝一份配置，供设置对话框编辑，取消时不影响主界面。</summary>
    public AppSettings Clone()
    {
        var json = JsonSerializer.Serialize(this);
        return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
    }
}
