using System.Text.Json;
using System.Text.Json.Serialization;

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

    /// <summary>APK 扫描目录列表（可多个，一行一个）。</summary>
    public List<string> ApkDirectories { get; set; } = new();

    /// <summary>旧版单目录配置，仅用于读取旧 appsettings.json 时迁移进 ApkDirectories，保存时不再写出。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ApkDirectory { get; set; }

    /// <summary>是否递归扫描 APK 目录的子目录。</summary>
    public bool ScanSubdirectories { get; set; }

    /// <summary>APK 目录里文件有变动（拷入/替换/删除 APK）时自动同步仓库，免去手动点「刷新仓库」。</summary>
    public bool AutoRefreshRepository { get; set; } = true;

    /// <summary>旧版拖拽额外 APK 路径；首次加载时会自动迁移进仓库文件（RepositoryFile）。</summary>
    public List<string> ExtraApkPaths { get; set; } = new();

    /// <summary>从设备列表删除（隐藏）的设备序列号；刷新设备后仍不显示，可右键「恢复已隐藏设备」恢复。</summary>
    public List<string> IgnoredDeviceSerials { get; set; } = new();

    /// <summary>APK 仓库（条目清单 + 元数据缓存）文件。</summary>
    public string RepositoryFile { get; set; } = "apk-repository.json";

    public string HistoryFile { get; set; } = "install-history.csv";

    /// <summary>设备别名 / 分组 / 标签文件。</summary>
    public string DeviceLabelFile { get; set; } = "device-labels.json";
    public int Jobs { get; set; } = 1;

    /// <summary>监听模式轮询 adb devices 的间隔（秒）。</summary>
    public int WatchIntervalSeconds { get; set; } = 3;
    public bool ForceReinstall { get; set; }
    public bool SkipVersionCheck { get; set; }
    public bool DryRun { get; set; }
    public bool LaunchAfterInstall { get; set; }

    // ---- 自动更新（M1.1）----

    /// <summary>监听模式：插入/接入设备后经防抖自动检查并更新。</summary>
    public bool AutoWatchEnabled { get; set; }

    /// <summary>发现新设备后等待多少秒再开始安装（等授权/系统就绪，防抖）。</summary>
    public int AutoWatchDebounceSeconds { get; set; } = 5;

    /// <summary>定时窗口：每隔 N 分钟对所有在线设备检查一次更新。</summary>
    public bool AutoScheduleEnabled { get; set; }

    /// <summary>定时检查间隔（分钟）。</summary>
    public int AutoScheduleMinutes { get; set; } = 30;

    /// <summary>灰度发布：每批先推 N 台，全部无失败才推剩余；0 = 不启用。</summary>
    public int AutoCanaryCount { get; set; }

    /// <summary>自动更新装完后启动 App（默认关闭，避免每台设备被拉起）。</summary>
    public bool AutoUpdateLaunch { get; set; }

    /// <summary>自动更新干跑：只记录会装/跳过什么，不真正安装、不写历史。</summary>
    public bool AutoUpdateDryRun { get; set; }

    // ---- 网络 ADB ----

    /// <summary>后台检查/重连已保存网络设备的间隔（秒）。</summary>
    public int NetworkReconnectIntervalSeconds { get; set; } = 15;

    /// <summary>「USB 一键转无线」默认使用的 adb tcpip 端口。</summary>
    public int NetworkTcpipPort { get; set; } = 5555;

    /// <summary>网络设备安装超时（秒）：无线链路比 USB 慢，单独放宽。</summary>
    public int NetworkInstallTimeoutSeconds { get; set; } = 300;

    /// <summary>N2：后台自动发现 mDNS 的无线调试连接服务，并跟随随机端口变化。</summary>
    public bool NetworkMdnsAutoConnect { get; set; } = true;

    /// <summary>N2：mDNS 发现轮询间隔（秒），独立于网络设备重连周期。</summary>
    public int NetworkMdnsPollSeconds { get; set; } = 30;

    /// <summary>N3：允许局域网扫描（默认关，显式点击才执行扫描）。</summary>
    public bool NetworkScanEnabled { get; set; }

    /// <summary>N3：单个 TCP 探测超时（毫秒）。</summary>
    public int NetworkScanTimeoutMs { get; set; } = 300;

    /// <summary>N3：探测并发上限。</summary>
    public int NetworkScanConcurrency { get; set; } = 64;

    /// <summary>网络设备列表文件（默认 exe 同目录 network-adb.json）。</summary>
    [JsonIgnore]
    public string ResolvedNetworkAdbFile => Path.Combine(AppContext.BaseDirectory, "network-adb.json");

    // ---- 系统托盘 / 界面布局（M4 + P2）----

    /// <summary>启用托盘常驻：关闭/最小化收进托盘，后台自动更新继续运行。</summary>
    public bool TrayEnabled { get; set; } = true;

    /// <summary>最小化时收进托盘（不显示任务栏按钮）。</summary>
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>点关闭按钮时收进托盘而不是退出（托盘菜单「退出」才是真正退出）。</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>托盘气泡通知：自动更新完成、异常时提示。</summary>
    public bool TrayBalloonEnabled { get; set; } = true;

    /// <summary>随 Windows 登录自启（HKCU Run，带 --tray 参数静默启动）。</summary>
    public bool RunAtStartup { get; set; }

    /// <summary>主区左侧「设备」栏宽度占比（%），拖拽分隔条后持久化。</summary>
    public int DeviceColumnPercent { get; set; } = 28;

    /// <summary>主区中间「APK」栏占剩余宽度（设备栏之外）的比例（%），拖拽分隔条后持久化。</summary>
    public int ApkColumnPercent { get; set; } = 44;

    /// <summary>底部「日志/统计/历史/版本看板」面板高度，拖拽分隔条后持久化。</summary>
    public int BottomPaneHeight { get; set; } = 210;

    /// <summary>底部面板是否折叠（折叠后主区占满窗体高度）。</summary>
    public bool BottomPaneCollapsed { get; set; }

    /// <summary>相对路径统一基于 exe 所在目录解析。</summary>
    public string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        return Path.IsPathRooted(path)
            ? path
            : Path.Combine(AppContext.BaseDirectory, path);
    }

    /// <summary>解析后的 APK 目录列表（去空、去重、相对路径基于 exe 所在目录）。</summary>
    [JsonIgnore]
    public IReadOnlyList<string> ResolvedApkDirectories
    {
        get
        {
            var list = new List<string>();
            foreach (var raw in ApkDirectories)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var resolved = ResolvePath(raw.Trim());
                if (!list.Contains(resolved, StringComparer.OrdinalIgnoreCase)) list.Add(resolved);
            }
            return list;
        }
    }

    [JsonIgnore]
    public string ResolvedRepositoryFile => ResolvePath(RepositoryFile);

    [JsonIgnore]
    public string ResolvedHistoryFile => ResolvePath(HistoryFile);

    [JsonIgnore]
    public string ResolvedDeviceLabelFile => ResolvePath(DeviceLabelFile);

    /// <summary>规范化配置：清理/去重目录、迁移旧版 ApkDirectory、没有任何目录时补默认 "apks"。</summary>
    public void Normalize()
    {
        var cleaned = new List<string>();
        if (ApkDirectories != null)
        {
            foreach (var raw in ApkDirectories)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var trimmed = raw.Trim();
                if (!cleaned.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) cleaned.Add(trimmed);
            }
        }
        if (cleaned.Count == 0 && !string.IsNullOrWhiteSpace(ApkDirectory))
            cleaned.Add(ApkDirectory.Trim());
        if (cleaned.Count == 0) cleaned.Add("apks");
        ApkDirectories = cleaned;
        ApkDirectory = null;
        ExtraApkPaths ??= new List<string>();
        IgnoredDeviceSerials = (IgnoredDeviceSerials ?? new List<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (WatchIntervalSeconds < 1) WatchIntervalSeconds = 3;
        if (WatchIntervalSeconds > 3600) WatchIntervalSeconds = 3600;
        if (AutoWatchDebounceSeconds < 0) AutoWatchDebounceSeconds = 0;
        if (AutoWatchDebounceSeconds > 600) AutoWatchDebounceSeconds = 600;
        if (AutoScheduleMinutes < 1) AutoScheduleMinutes = 30;
        if (AutoScheduleMinutes > 1440) AutoScheduleMinutes = 1440;
        if (AutoCanaryCount < 0) AutoCanaryCount = 0;
        if (NetworkReconnectIntervalSeconds < 3) NetworkReconnectIntervalSeconds = 15;
        if (NetworkReconnectIntervalSeconds > 3600) NetworkReconnectIntervalSeconds = 3600;
        if (NetworkTcpipPort < 1 || NetworkTcpipPort > 65535) NetworkTcpipPort = 5555;
        if (NetworkInstallTimeoutSeconds < 10) NetworkInstallTimeoutSeconds = 300;
        if (NetworkInstallTimeoutSeconds > 3600) NetworkInstallTimeoutSeconds = 3600;
        if (NetworkMdnsPollSeconds < 5) NetworkMdnsPollSeconds = 30;
        if (NetworkMdnsPollSeconds > 3600) NetworkMdnsPollSeconds = 3600;
        if (NetworkScanTimeoutMs < 50) NetworkScanTimeoutMs = 300;
        if (NetworkScanTimeoutMs > 5000) NetworkScanTimeoutMs = 5000;
        if (NetworkScanConcurrency < 1) NetworkScanConcurrency = 64;
        if (NetworkScanConcurrency > 256) NetworkScanConcurrency = 256;
        if (DeviceColumnPercent < 15) DeviceColumnPercent = 28;
        if (DeviceColumnPercent > 60) DeviceColumnPercent = 60;
        if (ApkColumnPercent < 20) ApkColumnPercent = 44;
        if (ApkColumnPercent > 80) ApkColumnPercent = 80;
        if (BottomPaneHeight < 120) BottomPaneHeight = 210;
        if (BottomPaneHeight > 600) BottomPaneHeight = 600;
    }

    /// <summary>
    /// 解析 adb 可执行文件。GUI 进程不继承 Git Bash 的 PATH，且 ~/bin/adb 是 shell 脚本
    /// 无法被 Process.Start 直接执行，故先探测常见真实 exe 位置，再回退到配置值。
    /// </summary>
    [JsonIgnore]
    public string ResolvedAdbPath => ResolveTool("adb.exe", AdbPath);

    /// <summary>解析 aapt（APK 元数据解析用），同样自动探测 SDK 常见位置。</summary>
    [JsonIgnore]
    public string ResolvedAaptPath => ResolveTool("aapt.exe", AaptPath);

    private static string ResolveTool(string exeName, string configured)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new List<string>();

        // 配置里若给了绝对路径且存在，优先用
        if (!string.IsNullOrWhiteSpace(configured) && Path.IsPathRooted(configured) && File.Exists(configured))
            candidates.Add(configured);

        // SDK 根目录候选：环境变量 → 默认安装位置（不写死任何本机绝对路径）
        var sdkRoots = new List<string>();
        foreach (var envName in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            var root = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(root)) sdkRoots.Add(root.Trim());
        }
        sdkRoots.Add(Path.Combine(local, "Android", "Sdk"));
        sdkRoots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "Local", "Android", "Sdk"));

        foreach (var root in sdkRoots.Distinct(StringComparer.OrdinalIgnoreCase))
            candidates.Add(Path.Combine(root, "platform-tools", exeName));

        if (exeName.Equals("aapt.exe", StringComparison.OrdinalIgnoreCase))
        {
            // aapt 在 build-tools/<版本>/ 下，挑版本号最大的
            foreach (var root in sdkRoots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var btRoot = Path.Combine(root, "build-tools");
                if (!Directory.Exists(btRoot)) continue;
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
                var settings = JsonSerializer.Deserialize<AppSettings>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                }) ?? new AppSettings();
                settings.Normalize();
                return settings;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"读取配置失败 {path}: {ex.Message}");
            }
        }
        var fallback = new AppSettings();
        fallback.Normalize();
        return fallback;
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
        var clone = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        clone.Normalize();
        return clone;
    }
}
