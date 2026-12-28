using ApkInstaller.Models;
using ApkInstaller.Services;

namespace ApkInstaller.Views;

/// <summary>
/// 主界面：左设备 / 中 APK / 右任务控制，底部日志-统计-历史 Tab。
/// M1 基础可用，覆盖脚本全部功能（设备发现/版本/批量装/跳过/并发/干跑/强制/自启/统计/历史/回滚）。
/// 1.6.0：菜单栏 + 快捷键、底部面板可拖拽/折叠、托盘常驻与开机自启。
/// </summary>
public sealed class MainForm : Form
{
    private AppSettings _settings = null!;
    private AdbClient _adb = null!;
    private ApkParser _parser = null!;
    private HistoryService _history = null!;
    private ApkRepository _repo = null!;
    private DeviceLabelStore _labels = null!;

    private readonly ListView _deviceList = new();
    private readonly ListView _apkList = new();
    private readonly RichTextBox _log = new();
    private readonly DataGridView _statsGrid = new();
    private readonly DataGridView _historyGrid = new();
    private TabPage _historyPage = null!;
    private readonly ToolStripStatusLabel _statusLabel = new() { Text = "就绪" };
    private readonly Button _btnRefresh = new();
    private readonly Button _btnNetwork = new();
    private readonly Button _btnScan = new();
    private readonly Button _btnRescan = new();
    private readonly Button _btnSettings = new();
    private readonly ToolStripStatusLabel _statusHint = new() { ForeColor = Color.DimGray };
    private readonly ToolStripStatusLabel _statusAuto = new() { ForeColor = Color.DimGray };
    private readonly ToolStripStatusLabel _statusAlert = new() { ForeColor = Color.Firebrick };
    private readonly ToolStripStatusLabel _progressLabel = new() { Visible = false };
    private readonly ToolStripProgressBar _statusProgress = new()
    {
        Visible = false, Style = ProgressBarStyle.Continuous, Minimum = 0, Maximum = 100, Width = 120,
    };
    private readonly Label _deviceEmptyHint = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false,
        ForeColor = Color.DimGray, BackColor = SystemColors.Window,
        Text = "还没有检测到设备\n\n请检查 USB 连接与「USB 调试」授权，\n或点下方「刷新设备」/「网络设备...」添加无线设备",
    };
    private readonly Label _apkEmptyHint = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false,
        ForeColor = Color.DimGray, BackColor = SystemColors.Window, AllowDrop = true,
        Text = "APK 仓库还是空的\n\n点「添加目录...」选择 APK 目录，或直接把 APK 文件拖到这里\n（只记录路径，不移动文件）",
    };
    private bool _dependencyIssue;
    private readonly Button _btnStart = new();
    private readonly Button _btnCancel = new();
    private readonly Button _btnRollback = new();
    private readonly NumericUpDown _jobs = new();
    private readonly CheckBox _chkRecursive = new();
    private readonly CheckBox _chkForce = new();
    private readonly CheckBox _chkNoVer = new();
    private readonly CheckBox _chkDry = new();
    private readonly CheckBox _chkLaunch = new();
    private readonly CheckBox _chkWatching = new();
    private readonly TextBox _dirBox = new();
    private readonly TabControl _tabs = new();
    private readonly SplitContainer _outerSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
    private readonly SplitContainer _innerSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
    private bool _applyingColumnSplits;
    private readonly Splitter _bottomSplitter = new() { Dock = DockStyle.Bottom, Height = 6 };
    private readonly ToolTip _tips = new() { AutoPopDelay = 8000, InitialDelay = 400, ReshowDelay = 200 };
    private readonly TextBox _historyFilter = new();
    private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 5000 };
    private IReadOnlyList<string[]> _historyRows = Array.Empty<string[]>();
    private string[]? _historyHeader;
    private bool _historyTruncated;
    private AutoUpdateStatus? _autoStatus;

    // 版本看板（M1.1）
    private readonly DataGridView _versionGrid = new();
    private readonly Button _btnCheckVersions = new();
    private readonly Button _btnUpdateOutdated = new();
    private readonly Label _versionSummary = new();
    private IReadOnlyList<VersionCheckRow> _versionRows = Array.Empty<VersionCheckRow>();
    private bool _checkingVersions;

    // 自动更新（M1.1）
    private AutoUpdateService? _autoUpdate;

    // 网络 ADB（N1）
    private NetworkAdbService? _networkAdb;
    private bool _syncingNetworkRows;
    private bool _networkSyncPending;
    private readonly Dictionary<string, string> _usbHwCache = new(StringComparer.Ordinal);

    // 统一「任务忙」信号：手动安装 / 自动更新推送登记 scope，网络设备重连与界面按钮据此让路
    private readonly TaskCoordinator _taskBusy = new();
    private bool _manualBusy;
    private bool _repoBusy;
    private bool _loadingSettings;
    private CancellationTokenSource? _cts;
    private IReadOnlyList<ApkInfo> _apks = Array.Empty<ApkInfo>();
    /// <summary>仓库每包最新 APK 的快照，供后台自动更新上下文读取（UI 线程写入、后台线程只读引用）。</summary>
    private IReadOnlyList<ApkInfo> _autoApks = Array.Empty<ApkInfo>();
    private List<string> _apkDirs = new();
    private ListViewColumnSizer? _deviceSizer;
    private ListViewColumnSizer? _apkSizer;
    private int _apkSortColumn = -1;
    private bool _apkSortAscending = true;
    private RepositoryWatcher? _repoWatcher;
    private bool _repoRescanPending;
    private bool _refreshingDevices;
    private bool _cancelling;
    private readonly HashSet<string> _loggedUnauthorized = new(StringComparer.Ordinal);
    private const string UnauthorizedTip =
        "设备未授权：请在手机/平板屏幕上点「允许 USB 调试」（建议勾选「始终允许」）。" +
        "授权后会自动识别，无需重插。";
    private static readonly string[] ApkHeaders = { "APK 文件", "包名", "版本名", "versionCode", "大小", "绝对路径" };

    // ---- 菜单栏 / 系统托盘（P2 + M4）----
    private readonly MenuStrip _menu = new();
    private readonly ToolStripMenuItem _groupMenuItem = new("按分组勾选") { Tag = "groups" };
    private NotifyIcon? _trayIcon;
    private ContextMenuStrip? _trayMenu;
    private ToolStripMenuItem? _trayStatusItem;
    private ToolStripMenuItem? _trayWatchItem;
    private readonly bool _startInTray;
    private bool _allowClose;
    private bool _trayHintShown;
    private bool _syncingTrayWatch;

    public MainForm(bool startInTray = false)
    {
        _startInTray = startInTray;
        _settings = AppSettings.Load();
        _labels = new DeviceLabelStore(_settings.ResolvedDeviceLabelFile);
        _labels.Changed += () =>
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(RefreshDeviceLabelColumns)); }
                catch (InvalidOperationException) { }
                return;
            }
            RefreshDeviceLabelColumns();
        };

        Text = $"APK 批量安装器  v{typeof(MainForm).Assembly.GetName().Version}";
        Width = 1180;
        Height = 760;
        MinimumSize = new Size(980, 620);
        StartPosition = FormStartPosition.CenterScreen;
        // 让控件位置/尺寸/列宽随系统 DPI 缩放；字体继承系统默认（中文 Windows 为微软雅黑），
        // 避免硬编码字号在高缩放下显得过小。配合 Program.cs 的 PerMonitorV2。
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildUi();

        // 统一忙信号：自动更新推送（后台线程）开始/结束时同步主界面按钮可用性
        _taskBusy.Changed += () =>
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(UpdateBusyControls)); }
                catch (InvalidOperationException) { }
                return;
            }
            UpdateBusyControls();
        };

        // 网络设备服务：启动时立即加载 network-adb.json，首次显示后开始后台重连循环
        _networkAdb = new NetworkAdbService(_settings.ResolvedNetworkAdbFile, BuildNetworkContext);
        _networkAdb.Log += OnNetworkLog;
        _networkAdb.Changed += OnNetworkChanged;

        ApplySettings(_settings, refresh: true);

        // 列宽自适应：窗体首次显示后按实际可用宽度分配，之后随窗口缩放保持比例
        Shown += (_, _) =>
        {
            ApplyColumnWidths();
            ApplyBottomPaneState();
            SetupTray();
            UpdateAutoRuntimeStatus();
            if (_labels.LoadWarning != null) LogLine(_labels.LoadWarning, Color.Orange);
            if (_networkAdb?.LoadWarning != null) LogLine(_networkAdb.LoadWarning, Color.Orange);
            if (_networkAdb is { TargetCount: > 0 })
                LogLine($"网络设备：已加载 {_networkAdb.TargetCount} 个保存的无线设备，后台自动重连", Color.DimGray);
            _networkAdb?.Start();
            // 开机自启（--tray）：只留托盘图标，后台循环照常运行
            if (_startInTray && _settings.TrayEnabled) HideToTray(showTip: false);
        };
        Resize += (_, _) =>
        {
            ApplyColumnWidths();
            if (_settings.MinimizeToTray && _settings.TrayEnabled &&
                WindowState == FormWindowState.Minimized && !_startInTray)
                HideToTray(showTip: false);
        };
        // 关闭按钮：托盘启用时收进托盘（后台自动更新不中断），托盘菜单「退出」才真正退出
        FormClosing += (_, e) =>
        {
            if (_allowClose || !_settings.TrayEnabled || !_settings.CloseToTray ||
                e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            HideToTray(showTip: true);
        };
        _statusTimer.Tick += (_, _) => UpdateAutoRuntimeStatus();
        _statusTimer.Start();
        // 关闭时停止自动更新轮询并取消手动任务（避免后台 adb 进程残留）
        FormClosed += (_, _) =>
        {
            _statusTimer.Stop();
            _statusTimer.Dispose();
            _tips.Dispose();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
            _autoUpdate?.Dispose();
            _autoUpdate = null;
            _networkAdb?.Dispose();
            _networkAdb = null;
            _repoWatcher?.Dispose();
            _repoWatcher = null;
        };
    }

    /// <summary>把配置应用到服务与控制，保存设置后调用以立即生效。</summary>
    private void ApplySettings(AppSettings settings, bool refresh = true)
    {
        _loadingSettings = true;
        try
        {
            ApplySettingsCore(settings, refresh);
        }
        finally
        {
            _loadingSettings = false;
        }
    }

    private void ApplySettingsCore(AppSettings settings, bool refresh)
    {
        _settings = settings;
        // 网络设备安装链路更慢：给它单独的安装超时（默认 300 秒），USB 仍用 120 秒
        _adb = new AdbClient(settings.ResolvedAdbPath, 120_000, Math.Max(10, settings.NetworkInstallTimeoutSeconds) * 1000);
        _parser = new ApkParser(settings.ResolvedAaptPath);
        _history = new HistoryService(settings.ResolvedHistoryFile);
        _apkDirs = settings.ResolvedApkDirectories.ToList();

        _dirBox.Text = string.Join(Environment.NewLine, _apkDirs);
        _jobs.Value = Math.Max(_jobs.Minimum, Math.Min(_jobs.Maximum, settings.Jobs));
        _chkRecursive.Checked = settings.ScanSubdirectories;
        _chkForce.Checked = settings.ForceReinstall;
        _chkNoVer.Checked = settings.SkipVersionCheck;
        _chkDry.Checked = settings.DryRun;
        _chkLaunch.Checked = settings.LaunchAfterInstall;
        _chkWatching.Checked = settings.AutoWatchEnabled;
        UpdateAutoStatus();
        ApplyTraySettings();

        if (!refresh) return;
        RefreshDevices();
        LoadRepository();
        RestartRepositoryWatcher();
        RestartAutoUpdate();
    }

    // ---------- 自动更新（M1.1）----------

    /// <summary>按当前配置构造自动更新上下文快照：每轮轮询都会重新读取，设置保存后立即生效。</summary>
    private AutoUpdateContext BuildAutoContext()
    {
        var s = _settings;
        // 用仓库刷新时算好的快照，避免后台轮询线程与仓库文件同步并发读同一个可变列表
        var apks = _autoApks;

        return new AutoUpdateContext
        {
            Settings = s,
            Adb = _adb,
            Parser = _parser,
            History = _history,
            Apks = apks,
            WatchEnabled = s.AutoWatchEnabled,
            ScheduleEnabled = s.AutoScheduleEnabled,
            PollInterval = TimeSpan.FromSeconds(Math.Max(1, s.WatchIntervalSeconds)),
            Debounce = TimeSpan.FromSeconds(Math.Max(0, s.AutoWatchDebounceSeconds)),
            ScheduleInterval = TimeSpan.FromMinutes(Math.Max(1, s.AutoScheduleMinutes)),
            CanaryCount = Math.Max(0, s.AutoCanaryCount),
            LaunchAfterInstall = s.AutoUpdateLaunch,
            DryRun = s.AutoUpdateDryRun,
            Jobs = s.Jobs,
            IgnoredSerials = s.IgnoredDeviceSerials.ToList(),
        };
    }

    /// <summary>设置保存 / 仓库加载后重启自动更新轮询循环。</summary>
    private void RestartAutoUpdate()
    {
        _autoUpdate?.Dispose();
        _autoUpdate = null;

        if (!_settings.AutoWatchEnabled && !_settings.AutoScheduleEnabled)
        {
            UpdateAutoStatus();
            UpdateAutoRuntimeStatus();
            SyncTrayWatch();
            return;
        }

        var service = new AutoUpdateService(
            BuildAutoContext,
            () => _cts != null,
            coordinator: _taskBusy,
            isNetworkBusy: () => _networkAdb?.IsOperating ?? false);
        service.Log += (level, message) => LogLine($"[自动更新] {message}", level switch
        {
            AutoUpdateLogLevel.Ok => Color.Green,
            AutoUpdateLogLevel.Warn => Color.Orange,
            AutoUpdateLogLevel.Error => Color.Red,
            _ => Color.DodgerBlue,
        });
        service.ResultReported += r => LogLine(
            $"[自动更新] {r.Serial}  {r.ApkName}  {r.Message}",
            r.Status switch
            {
                InstallStatus.Ok => Color.Green,
                InstallStatus.Skip => Color.Gray,
                InstallStatus.Fail => Color.Red,
                InstallStatus.Will => Color.DodgerBlue,
                _ => Color.Black,
            });
        service.DeviceDetected += OnAutoDeviceDetected;
        service.DeviceStateChanged += OnAutoDeviceStateChanged;
        service.RunCompleted += OnAutoRunCompleted;
        service.StatusChanged += OnAutoStatusChanged;

        _autoUpdate = service;
        service.Start();
        UpdateAutoStatus();
        UpdateAutoRuntimeStatus();
        SyncTrayWatch();
        var mode = new List<string>();
        if (_settings.AutoWatchEnabled) mode.Add("监听插入设备");
        if (_settings.AutoScheduleEnabled) mode.Add($"定时每 {_settings.AutoScheduleMinutes} 分钟");
        LogLine($"[自动更新] 已启动：{string.Join(" + ", mode)}" +
                (_settings.AutoCanaryCount > 0 ? $"，灰度每批 {_settings.AutoCanaryCount} 台" : "") +
                (_settings.AutoUpdateDryRun ? "，干跑" : ""), Color.DodgerBlue);
    }

    private void UpdateAutoStatus()
    {
        var s = _settings;
        var parts = new List<string>();
        if (s.AutoWatchEnabled) parts.Add($"监听中（插入后 {s.AutoWatchDebounceSeconds} 秒）");
        if (s.AutoScheduleEnabled) parts.Add($"定时每 {s.AutoScheduleMinutes} 分钟");
        var auto = parts.Count == 0
            ? "未启用"
            : string.Join(" + ", parts) +
              (s.AutoCanaryCount > 0 ? $" · 灰度 {s.AutoCanaryCount} 台" : "") +
              (s.AutoUpdateDryRun ? " · 干跑" : "");
        var unauthorized = _deviceList.Items.Cast<ListViewItem>()
            .Count(i => i.Tag is DeviceInfo d && d.State == "unauthorized");
        var netSaved = _networkAdb?.TargetCount ?? 0;
        var netOnline = _deviceList.Items.Cast<ListViewItem>()
            .Count(i => i.Tag is DeviceInfo d && d.IsOnline && NetworkAdbTarget.IsNetworkSerial(d.Serial));

        // 提示只留配置信息；自动更新运行态由独立的 _statusAuto 标签展示，这里不再重复
        var hints = new List<string> { $"仓库自动刷新: {(s.AutoRefreshRepository ? "开" : "关")}" };
        if (netSaved > 0) hints.Add($"无线 {netOnline} 在线/{netSaved} 已保存");
        _statusHint.Text = string.Join("   ", hints);
        _statusHint.ToolTipText = "自动更新配置: " + auto;

        var alerts = new List<string>();
        if (unauthorized > 0) alerts.Add($"未授权 {unauthorized} 台：请在设备屏幕点「允许 USB 调试」");
        _dependencyIssue = !ToolAvailable(s.ResolvedAdbPath) || !ToolAvailable(s.ResolvedAaptPath);
        if (_dependencyIssue) alerts.Add("找不到 adb / aapt，点此打开设置");
        _statusAlert.Text = alerts.Count > 0 ? "【" + string.Join(" / ", alerts) + "】" : "";
        _statusAlert.Visible = alerts.Count > 0;
        _statusAlert.IsLink = _dependencyIssue;
    }

    /// <summary>配置值可能是绝对路径、SDK 探测结果或交给 PATH 解析的裸名。</summary>
    private static bool ToolAvailable(string resolved)
    {
        if (File.Exists(resolved)) return true;
        if (Path.IsPathRooted(resolved)) return false;
        var name = resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? resolved : resolved + ".exe";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try { if (File.Exists(Path.Combine(dir.Trim('"'), name))) return true; }
            catch (ArgumentException) { /* PATH 里可能有非法字符条目 */ }
        }
        return false;
    }

    /// <summary>列表为空时给出「下一步做什么」的引导，不做成一片白板。</summary>
    private void UpdateEmptyStates()
    {
        var noDevices = _deviceList.Items.Count == 0;
        if (_deviceEmptyHint.Visible != noDevices)
        {
            _deviceEmptyHint.Visible = noDevices;
            (noDevices ? _deviceEmptyHint : (Control)_deviceList).BringToFront();
        }
        var noApks = _apkList.Items.Count == 0;
        if (_apkEmptyHint.Visible != noApks)
        {
            _apkEmptyHint.Visible = noApks;
            (noApks ? _apkEmptyHint : (Control)_apkList).BringToFront();
        }
    }

    private static string DeviceStateText(string state, string serial)
    {
        var isNetwork = NetworkAdbTarget.IsNetworkSerial(serial);
        return state switch
        {
            "device" => isNetwork ? "在线·无线" : "在线",
            "unauthorized" => "未授权·点允许",
            "offline" => isNetwork ? "离线·无线" : "离线",
            "no permissions" => "无权限",
            _ => isNetwork ? $"{state}·无线" : state,
        };
    }

    private ListViewItem CreateDeviceItem(DeviceInfo device, bool autoCheck)
    {
        var item = new ListViewItem(device.Serial) { Checked = autoCheck && device.IsOnline };
        item.SubItems.Add("");
        item.SubItems.Add("");
        item.SubItems.Add("");
        item.SubItems.Add("");
        ApplyDeviceItem(item, device);
        return item;
    }

    /// <summary>统一刷新设备行的状态文字/别名/分组/颜色/提示（未授权橙色并带指导提示）。</summary>
    private void ApplyDeviceItem(ListViewItem item, DeviceInfo device)
    {
        item.Tag = device;
        while (item.SubItems.Count < 5) item.SubItems.Add("");
        var isNetwork = NetworkAdbTarget.IsNetworkSerial(device.Serial);
        var label = _labels.Resolve(device.Serial, ResolveHwSerial(device.Serial));
        item.SubItems[1].Text = DeviceStateText(device.State, device.Serial);
        // 别名留空时自动用 adb 读到的型号（ro.product.model），无需手工录入
        item.SubItems[2].Text = label?.DisplayName(device.Model) ?? device.Model ?? "";
        item.SubItems[3].Text = label?.GroupAndTagsText() ?? "";
        item.SubItems[4].Text = device.AndroidVersion ?? "";
        string tip;
        if (device.State == "unauthorized")
        {
            item.ForeColor = Color.DarkOrange;
            tip = isNetwork
                ? $"网络设备 {device.Serial} 未授权：请在设备上确认调试授权，或重新用 USB 授权后再试。"
                : UnauthorizedTip;
        }
        else if (isNetwork)
        {
            item.ForeColor = device.State == "offline" ? Color.Gray : SystemColors.ControlText;
            tip = $"网络 ADB 设备：{device.Serial}（在「网络设备...」中管理连接、断开与自动重连）";
            _loggedUnauthorized.Remove(device.Serial);
        }
        else
        {
            item.ForeColor = device.State == "offline" ? Color.Gray : SystemColors.ControlText;
            tip = device.State == "offline" ? "设备离线：检查 USB 线/接口，或重新插拔" : "";
            _loggedUnauthorized.Remove(device.Serial);
        }
        item.ToolTipText = string.IsNullOrEmpty(tip)
            ? BuildLabelTip(device, label)
            : tip + Environment.NewLine + BuildLabelTip(device, label);
    }

    /// <summary>悬停提示里给出别名、型号、分组、标签、硬件序列号与 adb 序列号。</summary>
    private string BuildLabelTip(DeviceInfo device, DeviceLabel? label)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(label?.Alias)) parts.Add($"别名: {label!.Alias}");
        if (!string.IsNullOrWhiteSpace(device.Model)) parts.Add($"型号: {device.Model}");
        if (!string.IsNullOrWhiteSpace(label?.Group)) parts.Add($"分组: {label!.Group}");
        if (label is { Tags.Count: > 0 }) parts.Add($"标签: {string.Join(", ", label.Tags)}");
        var hw = ResolveHwSerial(device.Serial);
        if (!string.IsNullOrWhiteSpace(hw)) parts.Add($"硬件序列号: {hw}");
        parts.Add($"序列号: {device.Serial}");
        return string.Join("  |  ", parts);
    }

    /// <summary>增量插入/更新设备行（不重置其他行勾选）。</summary>
    private void UpsertDeviceRow(DeviceInfo device, bool autoCheck)
    {
        if (_settings.IgnoredDeviceSerials.Contains(device.Serial, StringComparer.Ordinal)) return;
        foreach (ListViewItem existing in _deviceList.Items)
        {
            if (existing.Tag is not DeviceInfo d || !string.Equals(d.Serial, device.Serial, StringComparison.Ordinal)) continue;
            ApplyDeviceItem(existing, device);
            if (device.IsOnline && autoCheck && !existing.Checked) existing.Checked = true;
            UpdateEmptyStates();
            return;
        }
        _deviceList.Items.Add(CreateDeviceItem(device, autoCheck));
        UpdateEmptyStates();
    }

    /// <summary>未授权设备：每台只写一次日志，明确提示在设备屏幕上点「允许 USB 调试」。</summary>
    private void ReportUnauthorized(IEnumerable<DeviceInfo> devices)
    {
        foreach (var d in devices)
        {
            if (d.State != "unauthorized") continue;
            if (_loggedUnauthorized.Add(d.Serial))
            {
                var tip = NetworkAdbTarget.IsNetworkSerial(d.Serial)
                    ? "请在设备上确认调试授权，或重新用 USB 授权后再试"
                    : "请在手机/平板屏幕上点「允许 USB 调试」（建议勾选「始终允许」），授权后会自动识别，无需重插";
                LogLine($"设备 {d.Serial} 未授权：{tip}", Color.DarkOrange);
            }
        }
    }

    /// <summary>监听模式发现新设备：增量加入设备列表（不重置用户已有勾选）。</summary>
    private void OnAutoDeviceDetected(DeviceInfo device)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(() => OnAutoDeviceDetected(device))); }
            catch (InvalidOperationException) { }
            return;
        }
        UpsertDeviceRow(device, autoCheck: true);
        EnrichDevicePropsAsync(new[] { device });
        ReportUnauthorized(new[] { device });
        UpdateAutoStatus();
    }

    /// <summary>自动更新轮询发现设备出现或状态变化（在线/未授权/离线）：刷新对应行并提示未授权。</summary>
    private void OnAutoDeviceStateChanged(DeviceInfo device)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(() => OnAutoDeviceStateChanged(device))); }
            catch (InvalidOperationException) { }
            return;
        }
        UpsertDeviceRow(device, autoCheck: false);
        ReportUnauthorized(new[] { device });
        UpdateAutoStatus();
        // USB 拔掉 / 状态变化后重新同步网络行（若之前因同设备插着 USB 被折叠，此时应恢复显示）
        OnNetworkChanged();
    }

    private void OnAutoRunCompleted(AutoUpdateRunResult result)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(() => OnAutoRunCompleted(result))); }
            catch (InvalidOperationException) { }
            return;
        }
        LoadHistory();
        SetStatus($"自动更新完成（{result.Reason}）：成功 {result.Ok} / 跳过 {result.Skip} / 失败 {result.Fail}" +
                  (result.StoppedAtCanary ? "（灰度拦截，已停止全量）" : ""));
        // 无人值守时不骚扰：只有失败或灰度拦截才弹托盘气泡
        if (result.Fail > 0 || result.StoppedAtCanary)
            ShowBalloon("自动更新需要关注",
                $"成功 {result.Ok} / 跳过 {result.Skip} / 失败 {result.Fail}" +
                (result.StoppedAtCanary ? "，灰度拦截已停止全量" : "") + "；详情见日志/统计页",
                ToolTipIcon.Warning);
        _tabs.Invalidate();
    }

    // ---------- 网络 ADB（N1） ----------

    /// <summary>网络设备服务每轮 reconcile 使用的运行环境：读取当前 adb 实例与设置。</summary>
    private NetworkAdbContext BuildNetworkContext()
    {
        var s = _settings;
        return new NetworkAdbContext
        {
            Adb = _adb,
            NetworkAdb = _adb,
            IsBusy = _taskBusy.IsBusy,
            ReconnectInterval = TimeSpan.FromSeconds(Math.Max(3, s.NetworkReconnectIntervalSeconds)),
            IgnoredSerials = s.IgnoredDeviceSerials.ToList(),
            // N2：Android 11+ 无线调试配对 / mDNS 端口跟随
            MdnsAutoConnect = s.NetworkMdnsAutoConnect,
            MdnsPollInterval = TimeSpan.FromSeconds(Math.Max(5, s.NetworkMdnsPollSeconds)),
            // N3：局域网扫描（默认关，设置里显式开启）
            ScanEnabled = s.NetworkScanEnabled,
            ScanPort = s.NetworkTcpipPort,
            ScanTimeoutMs = s.NetworkScanTimeoutMs,
            ScanConcurrency = s.NetworkScanConcurrency,
        };
    }

    private void OnNetworkLog(AutoUpdateLogLevel level, string message)
    {
        if (IsDisposed) return;
        var color = level switch
        {
            AutoUpdateLogLevel.Ok => Color.Green,
            AutoUpdateLogLevel.Warn => Color.Orange,
            AutoUpdateLogLevel.Error => Color.Red,
            _ => Color.DodgerBlue,
        };
        LogLine($"[网络] {message}", color);
    }

    /// <summary>网络设备状态变化（后台线程）→ 切回 UI 线程增量同步设备列表里的无线行。</summary>
    private async void OnNetworkChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(OnNetworkChanged)); }
            catch (InvalidOperationException) { /* 窗体尚未显示或已关闭 */ }
            return;
        }
        if (_syncingNetworkRows)
        {
            _networkSyncPending = true;
            return;
        }
        _syncingNetworkRows = true;
        try
        {
            do
            {
                _networkSyncPending = false;
                var devices = await _adb.ListDevicesAsync().ConfigureAwait(true);
                FillNetworkProps(devices);
                devices = await DeduplicateTransportsAsync(devices).ConfigureAwait(true);
                SyncNetworkRows(devices);
            } while (_networkSyncPending && !IsDisposed);
        }
        catch (Exception ex)
        {
            LogLine("刷新网络设备列表失败: " + ex.Message, Color.Red);
        }
        finally
        {
            _syncingNetworkRows = false;
        }
    }

    /// <summary>网络设备的型号保存在 network-adb.json 里，列表刷新时补到行上（adb devices 不带型号）。</summary>
    private void FillNetworkProps(IReadOnlyList<DeviceInfo> devices)
    {
        List<NetworkAdbTarget>? targets = null;
        foreach (var d in devices)
        {
            if (!NetworkAdbTarget.IsNetworkSerial(d.Serial)) continue;
            if (string.IsNullOrWhiteSpace(d.Model))
            {
                targets ??= _networkAdb?.GetTargets().ToList();
                var t = targets?.FirstOrDefault(x =>
                    string.Equals(x.Endpoint, d.Serial, StringComparison.OrdinalIgnoreCase));
                if (t != null && !string.IsNullOrWhiteSpace(t.Model)) d.Model = t.Model;
            }
        }
    }

    /// <summary>不额外跑 adb：先看 USB 去重缓存，再看已保存网络设备的硬件序列号。</summary>
    private string? ResolveHwSerial(string serial)
    {
        if (_usbHwCache.TryGetValue(serial, out var hw)) return hw;
        var target = _networkAdb?.GetTargets().FirstOrDefault(t =>
            string.Equals(t.Endpoint, serial, StringComparison.OrdinalIgnoreCase));
        return target?.HwSerial;
    }

    /// <summary>标签数据变化后只重绘设备行的别名/分组列与提示，不重建列表、不动勾选状态。</summary>
    private void RefreshDeviceLabelColumns()
    {
        if (IsDisposed) return;
        _deviceList.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _deviceList.Items)
                if (item.Tag is DeviceInfo d) ApplyDeviceItem(item, d);
        }
        finally
        {
            _deviceList.EndUpdate();
        }
    }

    /// <summary>
    /// 后台补读 adb 的 ro.product.model / ro.build.version.release。
    /// adb devices 不带型号，之前只有网络设备从 network-adb.json 补，USB 设备的型号/Android 列一直空白；
    /// 这里限流并发读取，完成后回 UI 线程增量刷新行（不重置勾选），同时把型号缓存进标签记录。
    /// </summary>
    private async void EnrichDevicePropsAsync(IReadOnlyList<DeviceInfo> snapshot)
    {
        var todo = snapshot
            .Where(d => d.IsOnline && string.IsNullOrWhiteSpace(d.Model))
            .GroupBy(d => d.Serial, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        if (todo.Count == 0) return;

        try
        {
            using var gate = new SemaphoreSlim(4, 4);
            var results = await Task.WhenAll(todo.Select(async d =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    var (model, android) = await _adb.GetDevicePropsAsync(d.Serial).ConfigureAwait(false);
                    return (Device: d, Model: model, Android: android);
                }
                catch { return (Device: d, Model: (string?)null, Android: (string?)null); }
                finally { gate.Release(); }
            })).ConfigureAwait(true);

            var cacheChanged = false;
            foreach (var (d, model, android) in results)
            {
                if (string.IsNullOrWhiteSpace(model)) continue;
                d.Model = model;
                d.AndroidVersion = android;
                var label = _labels.Resolve(d.Serial, ResolveHwSerial(d.Serial));
                if (label != null && !string.Equals(label.Model, model, StringComparison.Ordinal))
                {
                    label.Model = model;
                    cacheChanged = true;
                }
                UpsertDeviceRow(d, autoCheck: false);
            }
            if (cacheChanged) _labels.Save();
        }
        catch (Exception ex)
        {
            LogLine($"读取设备型号失败（不影响安装）：{ex.Message}", Color.DimGray);
        }
    }

    /// <summary>
    /// 同一台设备同时插 USB 又连无线时，adb 会出现两行（USB 序列号 + ip:port）。
    /// 用硬件序列号（ro.serialno）识别后折叠成一行，优先保留更稳更快的 USB 行。
    /// </summary>
    private async Task<IReadOnlyList<DeviceInfo>> DeduplicateTransportsAsync(IReadOnlyList<DeviceInfo> devices)
    {
        var targets = _networkAdb?.GetTargets();
        if (targets == null || targets.Count == 0) return devices;
        var netHw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in targets)
        {
            if (!string.IsNullOrWhiteSpace(t.HwSerial)) netHw[t.Endpoint] = t.HwSerial!;
        }
        if (netHw.Count == 0) return devices;

        var usbOnline = devices.Where(d => d.IsOnline && !NetworkAdbTarget.IsNetworkSerial(d.Serial)).ToList();
        if (usbOnline.Count == 0) return devices;

        // 未缓存的 USB 设备才需要跑 adb getprop；限流并发避免几十台设备串行等待时界面长时间无响应。
        var missing = usbOnline.Where(u => !_usbHwCache.ContainsKey(u.Serial)).ToList();
        if (missing.Count > 0)
        {
            using var gate = new SemaphoreSlim(4, 4);
            var probed = await Task.WhenAll(missing.Select(async u =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    var hw = await _adb.GetHardwareSerialAsync(u.Serial).ConfigureAwait(false);
                    return (Serial: u.Serial, Hw: hw);
                }
                catch { return (Serial: u.Serial, Hw: (string?)null); }
                finally { gate.Release(); }
            })).ConfigureAwait(true);
            // 缓存只在 UI 线程写入（两个调用方都已切回 UI），避免与 ResolveHwSerial 并发读写
            foreach (var (serial, hw) in probed)
                if (!string.IsNullOrWhiteSpace(hw)) _usbHwCache[serial] = hw!;
        }

        var usbHw = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in usbOnline)
            if (_usbHwCache.TryGetValue(u.Serial, out var hw) && !string.IsNullOrWhiteSpace(hw))
                usbHw.Add(hw!);
        if (usbHw.Count == 0) return devices;

        return devices
            .Where(d => !(NetworkAdbTarget.IsNetworkSerial(d.Serial)
                          && netHw.TryGetValue(d.Serial, out var hw)
                          && usbHw.Contains(hw)))
            .ToList();
    }

    /// <summary>
    /// 只更新设备列表里的网络设备行（增加/更新/移除），不动 USB 行与用户的勾选状态。
    /// </summary>
    private void SyncNetworkRows(IReadOnlyList<DeviceInfo> devices)
    {
        var ignored = new HashSet<string>(_settings.IgnoredDeviceSerials, StringComparer.Ordinal);
        var netDevices = devices.Where(d => NetworkAdbTarget.IsNetworkSerial(d.Serial)).ToList();
        var present = new HashSet<string>(netDevices.Select(d => d.Serial), StringComparer.OrdinalIgnoreCase);

        _deviceList.BeginUpdate();
        try
        {
            for (var i = _deviceList.Items.Count - 1; i >= 0; i--)
            {
                if (_deviceList.Items[i].Tag is DeviceInfo d &&
                    NetworkAdbTarget.IsNetworkSerial(d.Serial) &&
                    !present.Contains(d.Serial))
                {
                    _deviceList.Items.RemoveAt(i);
                }
            }
            foreach (var d in netDevices)
            {
                if (ignored.Contains(d.Serial)) continue;
                UpsertDeviceRow(d, autoCheck: true);
            }
        }
        finally
        {
            _deviceList.EndUpdate();
        }
        UpdateEmptyStates();
        ReportUnauthorized(netDevices);
        UpdateAutoStatus();
    }

    private void OpenNetworkForm()
    {
        if (_networkAdb == null) return;
        using var dlg = new NetworkAdbForm(
            _networkAdb, _adb, _settings.NetworkTcpipPort,
            isBusy: () => _taskBusy.IsBusy || _manualBusy || _repoBusy);
        dlg.ShowDialog(this);
        // 对话框关闭后兜底同步一次（防止最后一次 Changed 在关闭瞬间被丢弃）
        OnNetworkChanged();
    }

    // ---------- 版本看板（M1.1）----------

    private void SetupVersionTab()
    {
        var page = new TabPage("版本看板");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
        };
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // AutoSize 列 + Dock=Fill 的按钮会互相收敛到最小宽度、把「更新落后设备」裁掉；
        // 与 1.4.2 修「扫描子目录」同理：按钮自身 AutoSize，列宽按 PreferredSize 固定。
        _btnCheckVersions.Text = "检查版本";
        _btnCheckVersions.AutoSize = true;
        _btnCheckVersions.Dock = DockStyle.None;
        _btnCheckVersions.Anchor = AnchorStyles.Left;
        _btnCheckVersions.Margin = new Padding(4, 3, 4, 3);
        _btnCheckVersions.Click += async (_, _) => await CheckVersionsAsync();
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,
            _btnCheckVersions.PreferredSize.Width + _btnCheckVersions.Margin.Horizontal + 4));
        bar.Controls.Add(_btnCheckVersions, 0, 0);

        _btnUpdateOutdated.Text = "更新落后设备";
        _btnUpdateOutdated.AutoSize = true;
        _btnUpdateOutdated.Dock = DockStyle.None;
        _btnUpdateOutdated.Anchor = AnchorStyles.Left;
        _btnUpdateOutdated.Margin = new Padding(0, 3, 4, 3);
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,
            _btnUpdateOutdated.PreferredSize.Width + _btnUpdateOutdated.Margin.Horizontal + 4));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        _btnUpdateOutdated.Click += async (_, _) => await UpdateOutdatedAsync();
        bar.Controls.Add(_btnUpdateOutdated, 1, 0);

        _versionSummary.Text = "点「检查版本」对比在线设备与仓库最新版本（仅比较每个包的最新 APK）";
        _versionSummary.Dock = DockStyle.Fill;
        _versionSummary.TextAlign = ContentAlignment.MiddleLeft;
        _versionSummary.ForeColor = Color.DimGray;
        _versionSummary.AutoSize = false;
        _versionSummary.Margin = new Padding(8, 0, 8, 0);
        bar.Controls.Add(_versionSummary, 2, 0);

        layout.Controls.Add(bar, 0, 0);

        _versionGrid.Dock = DockStyle.Fill;
        _versionGrid.ReadOnly = true;
        _versionGrid.AllowUserToAddRows = false;
        _versionGrid.AllowUserToDeleteRows = false;
        _versionGrid.RowHeadersVisible = false;
        _versionGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _versionGrid.MultiSelect = false;
        _versionGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _versionGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "serial", HeaderText = "设备", FillWeight = 55 });
        _versionGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "pkg", HeaderText = "包名", FillWeight = 110 });
        _versionGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "device", HeaderText = "设备版本", FillWeight = 45 });
        _versionGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "repo", HeaderText = "仓库版本", FillWeight = 65 });
        _versionGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "state", HeaderText = "状态", FillWeight = 40 });
        _versionGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "apk", HeaderText = "APK 文件", FillWeight = 80 });
        layout.Controls.Add(_versionGrid, 0, 1);

        page.Controls.Add(layout);
        _tabs.TabPages.Add(page);
        UpdateVersionButtons();
    }

    private void UpdateVersionButtons()
    {
        var busy = _manualBusy || _repoBusy || _taskBusy.IsBusy || _checkingVersions;
        _btnCheckVersions.Enabled = !busy;
        _btnUpdateOutdated.Enabled = !busy && _versionRows.Any(r => r.IsOutdated);
    }

    /// <summary>检查版本：对全部可见在线设备 × 仓库每包最新 APK 比较 versionCode。</summary>
    private async Task CheckVersionsAsync()
    {
        if (_checkingVersions) return;
        if (_repo == null) return;

        var apks = ApkSelection.LatestPerPackage(_repo.Entries.Select(e => e.ToApkInfo()));
        if (apks.Count == 0)
        {
            MessageBox.Show(this, "APK 仓库里没有可比较的 APK（需要能解析出包名和 versionCode）。", "版本看板", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _checkingVersions = true;
        UpdateVersionButtons();
        SetStatus("正在检查设备版本…");
        try
        {
            var ignored = new HashSet<string>(_settings.IgnoredDeviceSerials, StringComparer.Ordinal);
            var devices = (await _adb.ListDevicesAsync().ConfigureAwait(true)).Where(d => !ignored.Contains(d.Serial)).ToList();
            var online = devices.Where(d => d.IsOnline).ToList();
            if (online.Count == 0)
            {
                _versionRows = Array.Empty<VersionCheckRow>();
                BindVersionRows();
                _versionSummary.Text = "当前没有在线设备可检查";
                SetStatus("版本检查：没有在线设备");
                return;
            }

            var checker = new VersionChecker();
            var rows = await checker.CheckAsync(_adb, online, apks).ConfigureAwait(true);
            _versionRows = rows;
            BindVersionRows();
            var outdated = rows.Count(r => r.State == VersionState.Outdated);
            var uptodate = rows.Count(r => r.State == VersionState.UpToDate);
            var notInstalled = rows.Count(r => r.State == VersionState.NotInstalled);
            var unknown = rows.Count(r => r.State == VersionState.Unknown);
            _versionSummary.Text = $"{online.Count} 台设备 × {apks.Count} 个包：落后 {outdated} / 最新 {uptodate} / 未安装 {notInstalled} / 未知 {unknown}";
            SetStatus($"版本检查完成：落后 {outdated} 项" + (outdated > 0 ? "，可点「更新落后设备」" : "，全部最新"));
            LogLine($"版本检查：{online.Count} 台设备 × {apks.Count} 个包 → 落后 {outdated}、最新 {uptodate}、未安装 {notInstalled}、未知 {unknown}",
                outdated > 0 ? Color.Orange : Color.Green);
        }
        catch (Exception ex)
        {
            LogLine("检查版本失败: " + ex.Message, Color.Red);
            SetStatus("检查版本失败");
        }
        finally
        {
            _checkingVersions = false;
            UpdateVersionButtons();
        }
    }

    private void BindVersionRows()
    {
        _versionGrid.Rows.Clear();
        foreach (var row in _versionRows)
        {
            var index = _versionGrid.Rows.Add(
                row.Serial,
                row.PackageName,
                row.DeviceVersionText,
                row.RepoVersionText,
                row.StateText,
                row.ApkName);
            var gridRow = _versionGrid.Rows[index];
            gridRow.DefaultCellStyle.ForeColor = row.State switch
            {
                VersionState.Outdated => Color.DarkOrange,
                VersionState.NotInstalled => Color.DimGray,
                VersionState.Unknown => Color.Gray,
                _ => Color.Black,
            };
        }
        UpdateVersionButtons();
    }

    /// <summary>仅对版本看板中标为「落后」的设备 × APK 执行安装（走正常安装管线，写统计/历史）。</summary>
    private async Task UpdateOutdatedAsync()
    {
        var outdated = _versionRows.Where(r => r.IsOutdated && r.Apk != null).ToList();
        if (outdated.Count == 0)
        {
            LogLine("版本看板没有落后的设备（请先点「检查版本」）", Color.DimGray);
            return;
        }

        var devices = outdated.Select(r => r.Serial).Distinct(StringComparer.Ordinal)
            .Select(serial => new DeviceInfo { Serial = serial, State = "device" })
            .ToList();
        var apks = outdated.Select(r => r.Apk!)
            .GroupBy(a => a.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        var preview = string.Join(Environment.NewLine, outdated.Take(10).Select(r => $"{r.Serial}  {r.PackageName}  {r.DeviceVersionText} → {r.RepoVersionCode}"));
        if (outdated.Count > 10) preview += $"{Environment.NewLine}... 等共 {outdated.Count} 项";
        var confirm = MessageBox.Show(this,
            $"将对 {devices.Count} 台设备更新 {apks.Count} 个落后 APK（共 {outdated.Count} 项）：{Environment.NewLine}{Environment.NewLine}" +
            $"{preview}{Environment.NewLine}{Environment.NewLine}确定继续？（同版本安装会自动跳过）",
            "更新落后设备", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        await RunAsync(false, null, devices, apks);
        await CheckVersionsAsync();
    }

    private void OpenSettings()
    {
        // 设置对话框会整体克隆并写回配置，先把当前目录列表同步进去，避免确定后被旧值覆盖
        _settings.ApkDirectories = _apkDirs.ToList();
        using var dlg = new SettingsForm(_settings);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var updated = dlg.Settings;
        try
        {
            updated.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存设置失败: " + ex.Message, "设置", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        ApplySettings(updated);
        LogLine("设置已保存并应用", Color.Green);
    }

    private int Scale(int px96) => (int)Math.Round(px96 * DeviceDpi / 96.0);

    private static int ClampPercent(int value, int min, int max) => Math.Max(min, Math.Min(max, value));

    /// <summary>
    /// 按容器当前宽度设置 SplitContainer 两侧最小尺寸并应用持久化的百分比。
    /// 最小尺寸必须在控件完成布局后设置：构造阶段 Width 尚为默认值，直接设过大会抛 InvalidOperationException。
    /// </summary>
    private static void ApplySplitLayout(SplitContainer split, int min1, int min2, int percent)
    {
        var avail = split.Width - split.SplitterWidth;
        if (avail <= 40) return;
        // 两侧最小尺寸之和不得超过可用宽度，否则 WinForms 会抛异常
        var m1 = Math.Min(min1, avail - 40);
        var m2 = Math.Min(min2, avail - m1);
        split.Panel1MinSize = m1;
        split.Panel2MinSize = m2;
        var dist = (int)Math.Round(avail * percent / 100.0);
        dist = Math.Max(m1, Math.Min(avail - m2, dist));
        if (Math.Abs(split.SplitterDistance - dist) > 1)
            split.SplitterDistance = dist;
    }

    /// <summary>按持久化的百分比设置两层分隔条位置；窗口缩放/设置变更时同步调用。</summary>
    private void ApplyColumnSplits()
    {
        if (_applyingColumnSplits || !_outerSplit.IsHandleCreated || _outerSplit.Width <= 0) return;
        _applyingColumnSplits = true;
        try
        {
            ApplySplitLayout(_outerSplit, Scale(160), Scale(440), _settings.DeviceColumnPercent);
            ApplySplitLayout(_innerSplit, Scale(220), Scale(210), _settings.ApkColumnPercent);
        }
        catch (InvalidOperationException) { /* 句柄正在重建 */ }
        catch (ArgumentOutOfRangeException) { /* 窗口尺寸变化过程中的瞬态值 */ }
        finally { _applyingColumnSplits = false; }
    }

    private void ApplyColumnWidths()
    {
        ApplyColumnSplits();
        _deviceSizer?.Apply();
        _apkSizer?.Apply();
    }

    private void BuildUi()
    {
        // 顶部目录栏：多行文本框（一行一个目录，可手填）+ 右侧按钮列。
        // 标签/按钮用 AutoSize 按字体测量，列宽与栏高随 DPI/字体自动撑开，避免高缩放下按钮文字被裁。
        var top = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(10, 6, 10, 6),
        };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        top.Controls.Add(new Label
        {
            Text = "APK 目录:\n(每行一个)",
            AutoSize = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Left,
            Margin = new Padding(0, 4, 8, 0),
        }, 0, 0);

        _dirBox.Multiline = true;
        _dirBox.AcceptsReturn = true;
        _dirBox.WordWrap = false;
        _dirBox.ScrollBars = ScrollBars.Vertical;
        _dirBox.Dock = DockStyle.Fill;
        _dirBox.MinimumSize = new Size(200, 84);
        _dirBox.Margin = new Padding(0, 0, 8, 0);
        _dirBox.Leave += (_, _) => ApplyDirectoriesFromBox();
        top.Controls.Add(_dirBox, 1, 0);

        var buttonCol = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
        };
        buttonCol.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttonCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        buttonCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        buttonCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        Button MakeTopButton(string text) => new()
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            MinimumSize = new Size(104, 28),
            Margin = new Padding(0, 0, 0, 4),
            TextAlign = ContentAlignment.MiddleCenter,
        };

        var btnAddDir = MakeTopButton("添加目录...");
        btnAddDir.Click += (_, _) => AddDirectoryFromDialog();
        buttonCol.Controls.Add(btnAddDir, 0, 0);

        _btnRescan.Text = "刷新仓库";
        _btnRescan.AutoSize = true;
        _btnRescan.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _btnRescan.Dock = DockStyle.Fill;
        _btnRescan.MinimumSize = new Size(104, 28);
        _btnRescan.Margin = new Padding(0, 0, 0, 4);
        _btnRescan.TextAlign = ContentAlignment.MiddleCenter;
        _btnRescan.Click += (_, _) => RefreshRepository();
        buttonCol.Controls.Add(_btnRescan, 0, 1);

        _btnSettings.Text = "设置";
        _btnSettings.AutoSize = true;
        _btnSettings.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _btnSettings.Dock = DockStyle.Fill;
        _btnSettings.MinimumSize = new Size(104, 28);
        _btnSettings.Margin = new Padding(0);
        _btnSettings.TextAlign = ContentAlignment.MiddleCenter;
        _btnSettings.Click += (_, _) => OpenSettings();
        buttonCol.Controls.Add(_btnSettings, 0, 2);

        top.Controls.Add(buttonCol, 2, 0);

        // 三栏布局：两层垂直 SplitContainer，分隔条可左右拖动，比例持久化到 appsettings.json。
        // 外层：设备 | (APK | 任务控制)；内层：APK | 任务控制。
        // 各面板内部仍用 TableLayoutPanel 分行（标题行 + 内容行 + 底部按钮行），杜绝标题与内容重叠。
        var mainArea = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 6, 10, 6),
        };
        _outerSplit.SplitterWidth = 6;
        _outerSplit.Panel1.Controls.Add(BuildDevicePanel());
        _outerSplit.SplitterMoved += (_, _) =>
        {
            if (_applyingColumnSplits || _outerSplit.Width <= _outerSplit.SplitterWidth) return;
            var available = _outerSplit.Width - _outerSplit.SplitterWidth;
            _settings.DeviceColumnPercent = ClampPercent(
                (int)Math.Round(_outerSplit.SplitterDistance * 100.0 / available), 15, 60);
            SaveSettingsQuietly();
            // 外层变宽/变窄会改变内层容器宽度，需按新宽度重算内层最小尺寸与位置
            _applyingColumnSplits = true;
            try { ApplySplitLayout(_innerSplit, Scale(220), Scale(210), _settings.ApkColumnPercent); }
            finally { _applyingColumnSplits = false; }
            _deviceSizer?.Apply();
            _apkSizer?.Apply();
        };

        _innerSplit.SplitterWidth = 6;
        _innerSplit.Panel1.Controls.Add(BuildApkPanel());
        _innerSplit.Panel2.Controls.Add(BuildTaskPanel());
        _innerSplit.SplitterMoved += (_, _) =>
        {
            if (_applyingColumnSplits || _innerSplit.Width <= _innerSplit.SplitterWidth) return;
            var available = _innerSplit.Width - _innerSplit.SplitterWidth;
            _settings.ApkColumnPercent = ClampPercent(
                (int)Math.Round(_innerSplit.SplitterDistance * 100.0 / available), 20, 80);
            SaveSettingsQuietly();
            _deviceSizer?.Apply();
            _apkSizer?.Apply();
        };
        _outerSplit.Panel2.Controls.Add(_innerSplit);
        mainArea.Controls.Add(_outerSplit);

        // Dock 顺序：Fill 先加入，Top/Bottom 后加入（WinForms 按逆序停靠）
        Controls.Add(mainArea);
        Controls.Add(top);

        // 底部 Tab + 可拖拽分隔条（P2）：Splitter 必须先于 _tabs 加入，才能拖动 _tabs 的高度
        _tabs.Dock = DockStyle.Bottom;
        _tabs.Height = _settings.BottomPaneHeight;
        SetupLogTab();
        SetupStatsTab();
        SetupHistoryTab();
        SetupVersionTab();
        // MinSize 是底方面板最小高度，MinExtra 是主区最小高度
        _bottomSplitter.MinSize = 120;
        _bottomSplitter.MinExtra = 200;
        _bottomSplitter.SplitterMoved += (_, _) =>
        {
            _settings.BottomPaneHeight = Math.Max(120, Math.Min(600, _tabs.Height));
            SaveSettingsQuietly();
            ApplyColumnWidths();
        };
        Controls.Add(_bottomSplitter);
        Controls.Add(_tabs);

        // 状态栏：结果文字 → 进度 → 独立告警 → 自动更新运行态 → 配置概要（Spring 占剩余宽度）
        var status = new StatusStrip();
        status.Items.Add(_statusLabel);
        status.Items.Add(_progressLabel);
        status.Items.Add(_statusProgress);
        _statusAlert.Click += (_, _) => { if (_dependencyIssue) OpenSettings(); };
        status.Items.Add(_statusAlert);
        _statusAuto.Text = "自动更新: 未启用";
        status.Items.Add(_statusAuto);
        _statusHint.Spring = true;
        _statusHint.TextAlign = ContentAlignment.MiddleLeft;
        status.Items.Add(_statusHint);
        Controls.Add(status);

        // 菜单栏最后加入：Dock=Top 时位于窗体最上方（P2：批量操作不再只藏在右键菜单）
        BuildMenuStrip();
        MainMenuStrip = _menu;
        Controls.Add(_menu);
        SetupToolTips();
    }

    // ---------- 菜单栏 / 快捷键 / ToolTip（P2）----------

    private void BuildMenuStrip()
    {
        static ToolStripMenuItem Item(string text, Action onClick, string scope, string? keys = null)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => onClick());
            item.Tag = scope;
            // 只显示快捷键文字、不做自动派发：由 ProcessCmdKey 统一按焦点列表处理，
            // 避免与 TextBox 的 Ctrl+A 冲突，也避免菜单快捷键和自定义处理双重触发。
            if (keys != null) item.ShortcutKeyDisplayString = keys;
            return item;
        }

        var file = new ToolStripMenuItem("文件(&F)");
        file.DropDownItems.Add(Item("设置...", OpenSettings, "always"));
        file.DropDownItems.Add(Item("网络设备...", OpenNetworkForm, "no-busy"));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(Item("退出", ExitApplication, "always", "Alt+F4"));

        var select = new ToolStripMenuItem("选择(&S)");
        select.DropDownItems.Add(Item("全选（当前焦点列表）", () => SetCurrentListChecks(true), "any-list", "Ctrl+A"));
        select.DropDownItems.Add(Item("全不选（当前焦点列表）", () => SetCurrentListChecks(false), "any-list", "Ctrl+Shift+A"));
        select.DropDownItems.Add(Item("反选（当前焦点列表）", InvertCurrentListChecks, "any-list", "Ctrl+I"));
        select.DropDownItems.Add(new ToolStripSeparator());
        select.DropDownItems.Add(_groupMenuItem);
        select.DropDownItems.Add(new ToolStripSeparator());
        select.DropDownItems.Add(Item("设备：全选在线设备", () => SetAllDeviceChecks(true), "device-items"));
        select.DropDownItems.Add(Item("设备：全不选", () => SetAllDeviceChecks(false), "device-items"));
        select.DropDownItems.Add(Item("设备：反选", InvertDeviceChecks, "device-items"));
        select.DropDownItems.Add(new ToolStripSeparator());
        select.DropDownItems.Add(Item("APK：全选", () => SetAllApkChecks(true), "apk-items"));
        select.DropDownItems.Add(Item("APK：全不选", () => SetAllApkChecks(false), "apk-items"));
        select.DropDownItems.Add(Item("APK：反选", InvertApkChecks, "apk-items"));

        var device = new ToolStripMenuItem("设备(&D)");
        device.DropDownItems.Add(Item("刷新设备", RefreshDevices, "no-busy", "F5"));
        device.DropDownItems.Add(Item("编辑别名 / 分组 / 标签...", OpenDeviceLabelForm, "no-busy"));
        device.DropDownItems.Add(new ToolStripSeparator());
        device.DropDownItems.Add(Item("删除高亮设备（仅隐藏）", IgnoreSelectedDevices, "device-selected"));
        device.DropDownItems.Add(Item("删除勾选设备（仅隐藏）", IgnoreCheckedDevices, "device-checked"));
        device.DropDownItems.Add(Item("恢复已隐藏设备", RestoreHiddenDevices, "restore"));

        var apk = new ToolStripMenuItem("仓库(&K)");
        apk.DropDownItems.Add(Item("添加目录...", AddDirectoryFromDialog, "no-busy", "Ctrl+O"));
        apk.DropDownItems.Add(Item("扫描目录", ScanDirectories, "no-busy"));
        apk.DropDownItems.Add(Item("刷新仓库", RefreshRepository, "no-busy", "Ctrl+R"));
        apk.DropDownItems.Add(new ToolStripSeparator());
        apk.DropDownItems.Add(Item("删除高亮条目（保留文件）", RemoveSelectedEntries, "apk-selected"));
        apk.DropDownItems.Add(Item("删除勾选条目（保留文件）", RemoveCheckedEntries, "apk-checked"));

        var view = new ToolStripMenuItem("视图(&V)");
        view.DropDownItems.Add(Item("折叠 / 展开底部面板", ToggleBottomPane, "always", "F6"));
        view.DropDownItems.Add(new ToolStripSeparator());
        for (var i = 0; i < _tabs.TabPages.Count; i++)
        {
            var index = i;
            var name = _tabs.TabPages[i].Text;
            view.DropDownItems.Add(Item(name, () => _tabs.SelectedIndex = index, "always"));
        }

        var help = new ToolStripMenuItem("帮助(&H)");
        help.DropDownItems.Add(Item("关于", ShowAbout, "always", "F1"));

        _menu.Items.AddRange(new ToolStripItem[] { file, select, device, apk, view, help });
        foreach (ToolStripMenuItem top in _menu.Items)
        {
            top.DropDownOpening += (sender, _) =>
            {
                if (sender is not ToolStripMenuItem menu) return;
                if (menu == select) FillGroupMenu();
                ApplyMenuState(menu.DropDownItems);
            };
        }
    }

    private void FillGroupMenu()
    {
        _groupMenuItem.DropDownItems.Clear();
        foreach (var group in _labels.Groups)
        {
            var captured = group;
            _groupMenuItem.DropDownItems.Add(new ToolStripMenuItem(group, null,
                (_, _) => CheckGroup(captured)));
        }
        if (_labels.Groups.Count == 0)
            _groupMenuItem.DropDownItems.Add(new ToolStripMenuItem("（还没有分组，先在「设备」里编辑标注）")
            { Enabled = false });
    }

    private void ApplyMenuState(ToolStripItemCollection items)
    {
        var busy = _manualBusy || _repoBusy || _taskBusy.IsBusy;
        var values = new Dictionary<string, bool>
        {
            ["always"] = true,
            ["no-busy"] = !busy,
            ["any-list"] = _deviceList.Items.Count > 0 || _apkList.Items.Count > 0,
            ["device-items"] = _deviceList.Items.Count > 0,
            ["device-checked"] = _deviceList.CheckedItems.Count > 0,
            ["device-selected"] = _deviceList.SelectedItems.Count > 0,
            ["apk-items"] = _apkList.Items.Count > 0,
            ["apk-checked"] = _apkList.CheckedItems.Count > 0,
            ["apk-selected"] = _apkList.SelectedItems.Count > 0,
            ["groups"] = _labels.Groups.Count > 0,
            ["restore"] = _settings.IgnoredDeviceSerials.Count > 0,
        };
        foreach (ToolStripItem item in items)
        {
            if (item.Tag is string tag && values.TryGetValue(tag, out var enabled))
                item.Enabled = enabled;
        }
    }

    /// <summary>快捷键统一在此派发；文本输入控件保留自己的组合键（如 Ctrl+A 全选文字）。</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (ActiveControl is TextBoxBase or ComboBox)
            return base.ProcessCmdKey(ref msg, keyData);
        switch (keyData)
        {
            case Keys.Control | Keys.A: SetCurrentListChecks(true); return true;
            case Keys.Control | Keys.Shift | Keys.A: SetCurrentListChecks(false); return true;
            case Keys.Control | Keys.I: InvertCurrentListChecks(); return true;
            case Keys.Control | Keys.O: AddDirectoryFromDialog(); return true;
            case Keys.Control | Keys.R: if (!_manualBusy && !_repoBusy && !_taskBusy.IsBusy) RefreshRepository(); return true;
            case Keys.F5: if (!_manualBusy && !_repoBusy && !_taskBusy.IsBusy) RefreshDevices(); return true;
            case Keys.F6: ToggleBottomPane(); return true;
            case Keys.F1: ShowAbout(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Ctrl+A / Ctrl+Shift+A 作用于当前焦点列表；没焦点时默认设备列表。</summary>
    private void SetCurrentListChecks(bool isChecked)
    {
        if (_apkList.ContainsFocus) SetAllApkChecks(isChecked);
        else SetAllDeviceChecks(isChecked);
    }

    private void InvertCurrentListChecks()
    {
        if (_apkList.ContainsFocus) InvertApkChecks();
        else InvertDeviceChecks();
    }

    private void ShowAbout()
    {
        MessageBox.Show(this,
            $"APK 批量安装器 v{typeof(MainForm).Assembly.GetName().Version}\n\n" +
            "USB / 网络 ADB 批量安装与自动更新；不 root、不装设备端 App。\n\n" +
            "快捷键：Ctrl+A 全选 / Ctrl+Shift+A 全不选 / Ctrl+I 反选（作用于焦点列表）\n" +
            "F5 刷新设备 · Ctrl+R 刷新仓库 · Ctrl+O 添加目录 · F6 折叠底部面板 · F1 关于\n\n" +
            "项目主页：github.com/whmzsu/apk-batch-installer",
            "关于", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void SetupToolTips()
    {
        _tips.SetToolTip(_btnRefresh, "重新执行 adb devices 列出当前连接的设备（不改动 APK 仓库）");
        _tips.SetToolTip(_btnNetwork, "网络设备：手动 IP+端口、USB 转无线、Android 11+ 配对、局域网扫描");
        _tips.SetToolTip(_btnScan, "重新枚举已配置的 APK 目录，解析新增/变动的 APK 元数据（较慢）");
        _tips.SetToolTip(_btnRescan, "校验仓库缓存里的路径是否还存在并重载仓库文件，不重新枚举目录");
        _tips.SetToolTip(_btnSettings, "设置：adb/aapt 路径、自动更新、网络 ADB、系统托盘与开机自启");
        _tips.SetToolTip(_dirBox, "一行一个 APK 目录；编辑后离开输入框即自动应用并扫描（有状态栏与日志反馈）");
        _tips.SetToolTip(_chkRecursive, "勾选后连子目录一起扫描；变更会立即重新扫描");
        _tips.SetToolTip(_chkWatching, "插上设备自动检查并安装更新；也可在托盘右键菜单里开关");
        _tips.SetToolTip(_btnStart, "对勾选的设备安装勾选的 APK（同版本默认跳过）");
        _tips.SetToolTip(_btnCancel, "取消当前安装；等待正在执行的 adb 命令结束后停止");
        _tips.SetToolTip(_btnRollback, "先卸载再安装旧版，应用数据会丢失");
        _tips.SetToolTip(_jobs, "同时安装的任务并发数");
        _tips.SetToolTip(_deviceList, "右键或「选择 / 设备」菜单可批量勾选、按分组勾选、编辑别名分组标签");
        _tips.SetToolTip(_apkList, "可直接把 .apk 文件拖进来（只记录路径，不移动文件）");
        _tips.SetToolTip(_historyFilter, "输入关键字后回车或点「筛选」，在最近历史里定位设备/包名/结果/详情");
        _tips.SetToolTip(_bottomSplitter, "拖动可调整底部面板高度；F6 折叠/展开");
        _statusAuto.ToolTipText = "自动更新运行态：上次完成 / 下次预计 / 本轮结果";
    }

    // ---------- 底部面板（P2）----------

    private void ApplyBottomPaneState()
    {
        var collapsed = _settings.BottomPaneCollapsed;
        _tabs.Visible = !collapsed;
        _bottomSplitter.Visible = !collapsed;
        if (!collapsed)
        {
            // 底部面板不能超过当前窗体能给出的高度：小窗口下至少给主区留 ~200px
            var limit = Math.Max(120, Math.Min(600, ClientSize.Height - 360));
            _tabs.Height = Math.Clamp(_settings.BottomPaneHeight, 120, limit);
        }
        PerformLayout();
        ApplyColumnWidths();
    }

    private void ToggleBottomPane()
    {
        _settings.BottomPaneCollapsed = !_settings.BottomPaneCollapsed;
        SaveSettingsQuietly();
        ApplyBottomPaneState();
        SetStatus(_settings.BottomPaneCollapsed
            ? "底部面板已折叠（F6 展开）"
            : "底部面板已展开（可拖动分隔条调整高度）");
    }

    // ---------- 自动更新运行态（P2）----------

    private void OnAutoStatusChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(UpdateAutoRuntimeStatus)); }
            catch (InvalidOperationException) { }
            return;
        }
        UpdateAutoRuntimeStatus();
    }

    private void UpdateAutoRuntimeStatus()
    {
        if (IsDisposed) return;
        var now = DateTime.Now;
        var status = _autoUpdate?.GetStatus(_settings)
                     ?? new AutoUpdateStatus(false, false, null, null, null, false);
        _autoStatus = status;
        _statusAuto.Text = status.ShortText(now);
        _statusAuto.ToolTipText = status.DetailText(now);
        if (_trayStatusItem != null)
        {
            _trayStatusItem.Text = status.ShortText(now);
            _trayStatusItem.ToolTipText = status.DetailText(now);
        }
        if (_trayIcon != null)
        {
            var text = "APK 批量安装器 · " + status.ShortText(now);
            _trayIcon.Text = text.Length > 63 ? text[..63] : text;
        }
    }

    // ---------- 系统托盘 / 开机自启（M4）----------

    /// <summary>设置页保存后即时生效：托盘图标、自启项、底部面板、运行态展示。</summary>
    private void ApplyTraySettings()
    {
        if (_settings.TrayEnabled && _trayIcon == null && IsHandleCreated)
        {
            SetupTray();
        }
        else if (!_settings.TrayEnabled && _trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
            _trayMenu?.Dispose();
            _trayMenu = null;
            _trayStatusItem = null;
            _trayWatchItem = null;
            // 关掉托盘时如果窗口正藏在托盘里，必须恢复，否则用户找不到程序
            if (!Visible) ShowMainWindow();
        }
        try
        {
            StartupManager.SetEnabled(_settings.RunAtStartup, Application.ExecutablePath);
        }
        catch (Exception ex)
        {
            LogLine("开机自启设置失败：" + ex.Message, Color.Red);
        }
        if (IsHandleCreated) ApplyBottomPaneState();
        UpdateAutoRuntimeStatus();
        SyncTrayWatch();
    }

    private void SetupTray()
    {
        if (!_settings.TrayEnabled) return;
        _trayMenu = new ContextMenuStrip();
        _trayStatusItem = new ToolStripMenuItem("自动更新: 未启用") { Enabled = false };
        _trayMenu.Items.Add(_trayStatusItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(new ToolStripMenuItem("显示主界面", null, (_, _) => ShowMainWindow()));
        _trayWatchItem = new ToolStripMenuItem("监听模式（插上设备自动装）") { CheckOnClick = true };
        _trayWatchItem.CheckedChanged += (_, _) =>
        {
            if (_syncingTrayWatch || _trayWatchItem == null) return;
            _chkWatching.Checked = _trayWatchItem.Checked;
        };
        _trayMenu.Items.Add(_trayWatchItem);
        _trayMenu.Items.Add(new ToolStripMenuItem("立即检查更新", null, async (_, _) => await TrayRunNowAsync()));
        _trayMenu.Items.Add(new ToolStripMenuItem("设置...", null, (_, _) => { ShowMainWindow(); OpenSettings(); }));
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => ExitApplication()));

        _trayMenu.Opening += (_, _) => UpdateTrayMenu();
        // 托盘图标与 exe 保持一致：直接取 executable 内嵌图标，单文件发布同样有效；
        // 取不到时回退系统默认图标，不影响托盘功能。
        Icon trayIcon;
        try
        {
            trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        }
        catch { trayIcon = SystemIcons.Application; }
        _trayIcon = new NotifyIcon
        {
            Icon = trayIcon,
            Text = "APK 批量安装器",
            ContextMenuStrip = _trayMenu,
            Visible = true,
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
        UpdateTrayMenu();
    }

    private void UpdateTrayMenu()
    {
        if (_trayStatusItem != null && _autoStatus != null)
            _trayStatusItem.Text = _autoStatus.ShortText(DateTime.Now);
        SyncTrayWatch();
    }

    private void SyncTrayWatch()
    {
        if (_trayWatchItem == null) return;
        _syncingTrayWatch = true;
        try { _trayWatchItem.Checked = _settings.AutoWatchEnabled; }
        finally { _syncingTrayWatch = false; }
    }

    private void ShowBalloon(string title, string text, ToolTipIcon icon)
    {
        if (!_settings.TrayEnabled || !_settings.TrayBalloonEnabled || _trayIcon == null) return;
        try { _trayIcon.ShowBalloonTip(5000, title, text, icon); }
        catch (InvalidOperationException) { /* 托盘尚未就绪 */ }
    }

    private void ShowMainWindow()
    {
        if (IsDisposed) return;
        Show();
        ShowInTaskbar = true;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        BringToFront();
        Activate();
    }

    private void HideToTray(bool showTip)
    {
        if (_trayIcon == null)
        {
            WindowState = FormWindowState.Minimized;
            return;
        }
        ShowInTaskbar = false;
        Hide();
        if (showTip && !_trayHintShown)
        {
            _trayHintShown = true;
            ShowBalloon("已收进系统托盘",
                "后台自动更新继续运行；双击托盘图标恢复窗口，右键菜单可退出。", ToolTipIcon.Info);
        }
    }

    private void ExitApplication()
    {
        if (_manualBusy || _taskBusy.IsBusy)
        {
            var answer = MessageBox.Show(this,
                "安装或自动更新任务正在进行，确定要退出吗？\n退出会中断当前任务。",
                "退出", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }
        _allowClose = true;
        Close();
    }

    private async Task TrayRunNowAsync()
    {
        if (_autoUpdate == null)
        {
            ShowBalloon("自动更新未启用", "请先在设置里开启监听模式或定时窗口。", ToolTipIcon.Warning);
            return;
        }
        if (_manualBusy || _taskBusy.IsBusy)
        {
            ShowBalloon("已有任务在运行", "等当前安装/自动更新结束后再试。", ToolTipIcon.Warning);
            return;
        }
        ShowBalloon("立即检查更新", "正在检查在线设备…", ToolTipIcon.Info);
        var result = await _autoUpdate.RunNowAsync();
        if (result != null)
            ShowBalloon("自动更新完成",
                $"成功 {result.Ok} / 跳过 {result.Skip} / 失败 {result.Fail}" +
                (result.StoppedAtCanary ? "（灰度拦截）" : ""),
                result.Fail > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    // 统一面板骨架：第 0 行标题（固定高），第 1 行内容（Fill），可选第 2 行按钮（固定高）。
    // 用行分隔而非 Padding+Dock，从根本上杜绝标题与内容重叠。
    private static TableLayoutPanel MakePanel(string title, bool withButton = false)
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = withButton ? 3 : 2,
            Margin = new Padding(0),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        if (withButton) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
        var header = new Label
        {
            Text = title,
            Dock = DockStyle.Fill,
            Font = new Font(Control.DefaultFont, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(2, 0, 2, 0),
        };
        grid.Controls.Add(header, 0, 0);
        return grid;
    }

    private TableLayoutPanel BuildDevicePanel()
    {
        var panel = MakePanel("设备（勾选要安装的目标）", withButton: true);
        SetupDeviceList();
        _deviceList.Margin = new Padding(0);
        _deviceEmptyHint.Margin = new Padding(0);
        panel.Controls.Add(_deviceEmptyHint, 0, 1);
        panel.Controls.Add(_deviceList, 0, 1);

        var actionRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
        };
        actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        actionRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _btnRefresh.Text = "刷新设备";
        _btnRefresh.Dock = DockStyle.Fill;
        _btnRefresh.Margin = new Padding(0, 0, 4, 0);
        _btnRefresh.Click += (_, _) => RefreshDevices();
        actionRow.Controls.Add(_btnRefresh, 0, 0);

        _btnNetwork.Text = "网络设备...";
        _btnNetwork.Dock = DockStyle.Fill;
        _btnNetwork.Margin = new Padding(0);
        _btnNetwork.Click += (_, _) => OpenNetworkForm();
        actionRow.Controls.Add(_btnNetwork, 1, 0);

        panel.Controls.Add(actionRow, 0, 2);
        return panel;
    }

    private TableLayoutPanel BuildApkPanel()
    {
        var panel = MakePanel("APK 仓库", withButton: true);
        SetupApkList();
        _apkList.Margin = new Padding(0);
        _apkEmptyHint.Margin = new Padding(0);
        panel.Controls.Add(_apkEmptyHint, 0, 1);
        panel.Controls.Add(_apkList, 0, 1);

        _chkRecursive.Text = "扫描子目录";
        _chkRecursive.AutoSize = true;
        _chkRecursive.Dock = DockStyle.None;
        _chkRecursive.Anchor = AnchorStyles.Left; // 垂直居中、水平靠左，文字不被裁
        _chkRecursive.Margin = new Padding(0, 0, 8, 0);
        // 这一列不能用 AutoSize：Dock=Fill 的 CheckBox 与 AutoSize 列会互相按最小宽度收敛，
        // 高缩放下「扫描子目录」会被裁成「扫描子」。按控件自身完整显示所需宽度固定列宽，
        // 再加 Margin 与几像素余量，余下宽度全给按钮。
        var checkColumnWidth = _chkRecursive.PreferredSize.Width + _chkRecursive.Margin.Horizontal + 4;

        // 按钮行：勾选框 + 扫描按钮，同一行统一高度
        var actionRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
        };
        actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, checkColumnWidth));
        actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        actionRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _chkRecursive.CheckedChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            _settings.ScanSubdirectories = _chkRecursive.Checked;
            SaveSettingsQuietly();
            RestartRepositoryWatcher();
            ScanDirectories();
        };
        actionRow.Controls.Add(_chkRecursive, 0, 0);

        _btnScan.Text = "扫描目录";
        _btnScan.Dock = DockStyle.Fill;
        _btnScan.Margin = new Padding(0);
        _btnScan.Click += (_, _) => ScanDirectories();
        actionRow.Controls.Add(_btnScan, 1, 0);

        panel.Controls.Add(actionRow, 0, 2);
        return panel;
    }

    private TableLayoutPanel BuildTaskPanel()
    {
        var panel = MakePanel("任务控制");
        // 真正的滚动容器：内容用 AutoSize+Dock=Top 的表布局，窄/矮窗口下可滚动而不裁切
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0) };
        SetupTaskPanel(scroll);
        panel.Controls.Add(scroll, 0, 1);
        return panel;
    }

    private void SetupDeviceList()
    {
        _deviceList.Dock = DockStyle.Fill;
        _deviceList.View = View.Details;
        _deviceList.CheckBoxes = true;
        _deviceList.FullRowSelect = true;
        _deviceList.MultiSelect = true;
        _deviceList.ShowItemToolTips = true;
        _deviceList.Columns.Add("序列号", 120);
        _deviceList.Columns.Add("状态", 110);
        _deviceList.Columns.Add("别名 / 型号", 110);
        _deviceList.Columns.Add("分组 · 标签", 110);
        _deviceList.Columns.Add("Android", 55);
        _deviceSizer = new ListViewColumnSizer(_deviceList, new[] { 120, 110, 110, 110, 55 });

        // 右键先选中光标下的行，与 APK 列表行为一致
        _deviceList.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            var hit = _deviceList.GetItemAt(e.X, e.Y);
            if (hit == null)
            {
                _deviceList.SelectedItems.Clear();
                return;
            }
            if (hit.Selected) return;
            _deviceList.SelectedItems.Clear();
            hit.Selected = true;
            hit.Focused = true;
        };

        var menu = new ContextMenuStrip();
        ToolStripMenuItem AddMenuItem(string text, Action onClick, string scope)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => onClick());
            item.Tag = scope;
            return item;
        }
        menu.Items.Add(AddMenuItem("全选（在线设备）", () => SetAllDeviceChecks(true), "check-all"));
        menu.Items.Add(AddMenuItem("全不选", () => SetAllDeviceChecks(false), "check-all"));
        menu.Items.Add(AddMenuItem("反选", InvertDeviceChecks, "check-all"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(AddMenuItem("编辑别名 / 分组 / 标签...", OpenDeviceLabelForm, "always"));
        var groupMenu = new ToolStripMenuItem("按分组勾选") { Tag = "groups" };
        menu.Items.Add(groupMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(AddMenuItem("删除高亮设备（仅隐藏，不卸载）", IgnoreSelectedDevices, "selected"));
        menu.Items.Add(AddMenuItem("删除勾选设备（仅隐藏，不卸载）", IgnoreCheckedDevices, "checked"));
        menu.Items.Add(new ToolStripSeparator());
        var restoreItem = AddMenuItem("恢复已隐藏设备", RestoreHiddenDevices, "restore");
        menu.Items.Add(restoreItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(AddMenuItem("添加/管理网络设备（IP + 端口）...", OpenNetworkForm, "always"));
        menu.Opening += (_, _) =>
        {
            var hasItems = _deviceList.Items.Count > 0;
            var hasChecked = _deviceList.CheckedItems.Count > 0;
            var hasSelected = _deviceList.SelectedItems.Count > 0;
            var hasHidden = _settings.IgnoredDeviceSerials.Count > 0;
            groupMenu.DropDownItems.Clear();
            foreach (var group in _labels.Groups)
            {
                var captured = group;
                groupMenu.DropDownItems.Add(new ToolStripMenuItem(group, null, (_, _) => CheckGroup(captured)));
            }
            foreach (ToolStripItem item in menu.Items)
            {
                if (item is ToolStripSeparator) continue;
                item.Enabled = (item.Tag as string) switch
                {
                    "check-all" => hasItems,
                    "checked" => hasChecked,
                    "selected" => hasSelected,
                    "restore" => hasHidden,
                    "groups" => _labels.Groups.Count > 0,
                    "always" => true,
                    _ => false,
                };
            }
            restoreItem.Text = hasHidden ? $"恢复已隐藏设备（{_settings.IgnoredDeviceSerials.Count}）" : "恢复已隐藏设备";
        };
        _deviceList.ContextMenuStrip = menu;
    }

    /// <summary>打开别名 / 分组 / 标签编辑对话框；任务忙时拒绝，避免编辑期间列表被安装流程刷新。</summary>
    private void OpenDeviceLabelForm()
    {
        if (_taskBusy.IsBusy)
        {
            MessageBox.Show(this, "安装或自动更新任务进行中，请等任务结束后再编辑设备标注。",
                "设备标注", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var devices = _deviceList.Items.Cast<ListViewItem>()
            .Select(i => i.Tag as DeviceInfo)
            .Where(d => d != null)
            .Select(d => d!)
            .ToList();
        var selected = _deviceList.SelectedItems.Cast<ListViewItem>()
            .Select(i => (i.Tag as DeviceInfo)?.Serial)
            .Where(s => s != null)
            .Select(s => s!)
            .ToList();
        using var dlg = new DeviceLabelForm(_labels, devices, selected, ResolveHwSerial);
        dlg.ShowDialog(this);
    }

    /// <summary>只勾选指定分组的在线设备（其余取消勾选），便于按分组批量安装/灰度。</summary>
    private void CheckGroup(string group)
    {
        _deviceList.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _deviceList.Items)
            {
                if (item.Tag is not DeviceInfo d) continue;
                var label = _labels.Resolve(d.Serial, ResolveHwSerial(d.Serial));
                item.Checked = d.IsOnline && label != null &&
                               string.Equals(label.Group, group, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            _deviceList.EndUpdate();
        }
        SetStatus($"已按分组「{group}」勾选 {_deviceList.CheckedItems.Count} 台在线设备");
    }

    /// <summary>全选 / 全不选：仅在线设备可勾选（离线设备勾选也装不了）。</summary>
    private void SetAllDeviceChecks(bool isChecked)
    {
        if (_deviceList.Items.Count == 0) return;
        _deviceList.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _deviceList.Items)
            {
                if (item.Tag is DeviceInfo { IsOnline: true })
                    item.Checked = isChecked;
            }
        }
        finally
        {
            _deviceList.EndUpdate();
        }
        SetStatus(isChecked
            ? $"已全选在线设备（当前勾选 {_deviceList.CheckedItems.Count} 台）"
            : $"已取消全部设备勾选（共 {_deviceList.Items.Count} 台）");
    }

    /// <summary>反选：在线设备逐项取反。</summary>
    private void InvertDeviceChecks()
    {
        if (_deviceList.Items.Count == 0) return;
        _deviceList.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _deviceList.Items)
            {
                if (item.Tag is DeviceInfo { IsOnline: true })
                    item.Checked = !item.Checked;
            }
        }
        finally
        {
            _deviceList.EndUpdate();
        }
        SetStatus($"已反选：当前勾选 {_deviceList.CheckedItems.Count} / {_deviceList.Items.Count} 台设备");
    }

    private void IgnoreSelectedDevices() => IgnoreDevices(DeviceRowInfos(_deviceList.SelectedItems), "高亮");
    private void IgnoreCheckedDevices() => IgnoreDevices(DeviceRowInfos(_deviceList.CheckedItems), "勾选");

    private static List<DeviceInfo> DeviceRowInfos(System.Collections.IEnumerable items) =>
        items.Cast<ListViewItem>()
            .Select(i => i.Tag as DeviceInfo)
            .Where(d => d != null)
            .Select(d => d!)
            .ToList();

    /// <summary>
    /// 删除设备 = 把序列号加入隐藏名单并从列表移除（不影响设备本身，也不卸载 App）；
    /// 刷新设备后仍不显示，可通过右键「恢复已隐藏设备」恢复。
    /// </summary>
    private void IgnoreDevices(List<DeviceInfo> targets, string scope)
    {
        if (targets.Count == 0)
        {
            LogLine($"请先{(scope == "勾选" ? "勾选" : "高亮选中")}要删除的设备", Color.DimGray);
            return;
        }
        var serials = targets.Select(d => d.Serial).Distinct(StringComparer.Ordinal).ToList();
        if (serials.Count > 1)
        {
            var preview = string.Join(Environment.NewLine, serials.Take(10));
            if (serials.Count > 10) preview += $"{Environment.NewLine}... 等共 {serials.Count} 台";
            var confirm = MessageBox.Show(this,
                $"将从设备列表隐藏以下 {serials.Count} 台设备（仅本机不再显示，不影响设备本身，也不会卸载 App）：" +
                $"{Environment.NewLine}{Environment.NewLine}{preview}{Environment.NewLine}{Environment.NewLine}确定继续？",
                "删除设备确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (confirm != DialogResult.Yes) return;
        }

        var added = 0;
        foreach (var serial in serials)
        {
            if (_settings.IgnoredDeviceSerials.Contains(serial, StringComparer.Ordinal)) continue;
            _settings.IgnoredDeviceSerials.Add(serial);
            added++;
            // 隐藏网络设备时同时停用自动重连（否则后台会继续重连并占用 adb）
            if (NetworkAdbTarget.IsNetworkSerial(serial))
                _networkAdb?.SetEnabled(serial, false);
        }
        if (added > 0) SaveSettingsQuietly();

        var set = new HashSet<string>(serials, StringComparer.Ordinal);
        _deviceList.BeginUpdate();
        try
        {
            for (var i = _deviceList.Items.Count - 1; i >= 0; i--)
            {
                if (_deviceList.Items[i].Tag is DeviceInfo d && set.Contains(d.Serial))
                    _deviceList.Items.RemoveAt(i);
            }
        }
        finally
        {
            _deviceList.EndUpdate();
        }
        UpdateEmptyStates();
        SetStatus($"已隐藏 {serials.Count} 台设备（不卸载、不断开；右键可恢复已隐藏设备）");
        LogLine($"已从设备列表删除（隐藏）{serials.Count} 台设备：{string.Join(", ", serials)}", Color.Green);
    }

    private void RestoreHiddenDevices()
    {
        var count = _settings.IgnoredDeviceSerials.Count;
        if (count == 0) return;
        var restoredSerials = _settings.IgnoredDeviceSerials.ToList();
        _settings.IgnoredDeviceSerials.Clear();
        SaveSettingsQuietly();
        // 被隐藏时停用的网络设备在此重新启用自动重连
        _networkAdb?.RestoreHidden(restoredSerials);
        LogLine($"已恢复 {count} 台被隐藏的设备", Color.Green);
        SetStatus($"已恢复 {count} 台已隐藏设备");
        RefreshDevices();
    }

    private void SetupApkList()
    {
        _apkList.Dock = DockStyle.Fill;
        _apkList.View = View.Details;
        _apkList.CheckBoxes = true;
        _apkList.FullRowSelect = true;
        _apkList.Columns.Add("APK 文件", 150);
        _apkList.Columns.Add("包名", 170);
        _apkList.Columns.Add("版本名", 70);
        _apkList.Columns.Add("versionCode", 80);
        _apkList.Columns.Add("大小", 70);
        _apkList.Columns.Add("绝对路径", 260);
        _apkSizer = new ListViewColumnSizer(_apkList, new[] { 130, 150, 60, 70, 65, 260 });

        // 点击列头排序，升序/降序切换，表头显示 ▲/▼
        _apkList.ColumnClick += (_, e) =>
        {
            if (_apkSortColumn == e.Column) _apkSortAscending = !_apkSortAscending;
            else { _apkSortColumn = e.Column; _apkSortAscending = true; }
            for (var i = 0; i < ApkHeaders.Length; i++)
                _apkList.Columns[i].Text = i == _apkSortColumn
                    ? ApkHeaders[i] + (_apkSortAscending ? " ▲" : " ▼")
                    : ApkHeaders[i];
            ApplyApkSort();
        };

        // 支持把资源管理器里的 .apk 直接拖进仓库：只记录路径，不移动文件。
        // 空状态引导 Label 覆盖在列表上时也要能接收拖放，否则首次入库会「拖不进去」。
        void WireDrop(Control c)
        {
            c.AllowDrop = true;
            c.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true
                ? DragDropEffects.Copy : DragDropEffects.None;
            c.DragDrop += (_, e) =>
            {
                if (e.Data?.GetData(DataFormats.FileDrop) is string[] drops) AddDroppedApks(drops);
            };
        }
        WireDrop(_apkList);
        WireDrop(_apkEmptyHint);

        // ListView 右键默认不会选中光标下的条目，这里补上，避免菜单操作到之前的选中项
        _apkList.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            var hit = _apkList.GetItemAt(e.X, e.Y);
            if (hit == null)
            {
                _apkList.SelectedItems.Clear();
                return;
            }
            if (hit.Selected) return;
            _apkList.SelectedItems.Clear();
            hit.Selected = true;
            hit.Focused = true;
        };

        var menu = new ContextMenuStrip();
        ToolStripMenuItem AddMenuItem(string text, Action onClick, string scope)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => onClick());
            item.Tag = scope;
            return item;
        }
        menu.Items.Add(AddMenuItem("全选", () => SetAllApkChecks(true), "check-all"));
        menu.Items.Add(AddMenuItem("全不选", () => SetAllApkChecks(false), "check-all"));
        menu.Items.Add(AddMenuItem("反选", () => InvertApkChecks(), "check-all"));
        menu.Items.Add(new ToolStripSeparator());
        // 高亮（鼠标选中行）与勾选（复选框）分开，避免歧义
        menu.Items.Add(AddMenuItem("删除高亮条目（保留文件）", RemoveSelectedEntries, "selected"));
        menu.Items.Add(AddMenuItem("删除高亮条目并删除文件（永久）", DeleteSelectedApkFiles, "selected"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(AddMenuItem("删除勾选条目（保留文件）", RemoveCheckedEntries, "checked"));
        menu.Items.Add(AddMenuItem("删除勾选条目并删除文件（永久）", DeleteCheckedApkFiles, "checked"));
        menu.Opening += (_, _) =>
        {
            var hasItems = _apkList.Items.Count > 0;
            var hasChecked = _apkList.CheckedItems.Count > 0;
            var hasSelected = _apkList.SelectedItems.Count > 0;
            foreach (ToolStripItem item in menu.Items)
            {
                if (item is ToolStripSeparator) continue;
                item.Enabled = (item.Tag as string) switch
                {
                    "check-all" => hasItems,
                    "checked" => hasChecked,
                    "selected" => hasSelected,
                    _ => false,
                };
            }
        };
        _apkList.ContextMenuStrip = menu;
    }

    /// <summary>全选 / 全不选：批量设置 APK 列表勾选状态。</summary>
    private void SetAllApkChecks(bool isChecked)
    {
        if (_apkList.Items.Count == 0) return;
        _apkList.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _apkList.Items) item.Checked = isChecked;
        }
        finally
        {
            _apkList.EndUpdate();
        }
        SetStatus(isChecked
            ? $"已全选 {_apkList.Items.Count} 个 APK"
            : $"已取消全部勾选（共 {_apkList.Items.Count} 个 APK）");
    }

    /// <summary>反选：勾选状态逐项取反。</summary>
    private void InvertApkChecks()
    {
        if (_apkList.Items.Count == 0) return;
        _apkList.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _apkList.Items) item.Checked = !item.Checked;
        }
        finally
        {
            _apkList.EndUpdate();
        }
        SetStatus($"已反选：当前勾选 {_apkList.CheckedItems.Count} / {_apkList.Items.Count} 个 APK");
    }

    private async void AddDroppedApks(IEnumerable<string> drops)
    {
        if (_repo == null || _repoBusy) return;
        var repo = _repo;
        var recursive = _chkRecursive.Checked;
        var dropsList = drops.ToList();
        SetRepoBusy(true);
        try
        {
            var addedApks = await Task.Run(() =>
            {
                var added = new List<ApkInfo>();
                foreach (var drop in dropsList)
                {
                    IEnumerable<string> files;
                    if (Directory.Exists(drop))
                        files = Directory.EnumerateFiles(drop, "*.apk",
                            recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
                    else if (File.Exists(drop) && drop.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                        files = new[] { drop };
                    else
                        continue;

                    foreach (var file in files)
                    {
                        var full = Path.GetFullPath(file);
                        // 位于已配置 APK 目录内则归目录管理，否则记为手动添加；仓库内一视同仁
                        var source = IsUnderConfiguredDirectory(full)
                            ? ApkSourceKind.Directory
                            : ApkSourceKind.Manual;
                        var entry = repo.TryAdd(full, source, _parser);
                        if (entry != null) added.Add(entry.ToApkInfo());
                    }
                }
                return added;
            }).ConfigureAwait(true);

            if (addedApks.Count == 0)
            {
                LogLine("拖拽：没有新增 APK（不是 .apk 文件，或已在仓库中）", Color.DimGray);
                return;
            }

            SaveRepositoryQuietly();

            // 只插入新增项，不重扫目录
            _apkList.BeginUpdate();
            try
            {
                foreach (var apk in addedApks) _apkList.Items.Add(CreateApkItem(apk));
            }
            finally
            {
                _apkList.EndUpdate();
            }
            _apks = repo.Entries.Select(e => e.ToApkInfo()).ToList();
            _autoApks = ApkSelection.LatestPerPackage(_apks);
            ApplyApkSort();
            SetStatus($"已添加 {addedApks.Count} 个 APK 到仓库（共 {repo.Count} 个）");
            LogLine($"拖拽添加 {addedApks.Count} 个 APK 路径（不移动文件，仓库共 {repo.Count} 个）", Color.Green);
        }
        catch (Exception ex)
        {
            LogLine("拖拽添加 APK 失败: " + ex.Message, Color.Red);
        }
        finally
        {
            SetRepoBusy(false);
        }
    }

    // 高亮（鼠标选中行）与勾选（复选框）分开处理，互不回退，避免误删
    private void RemoveSelectedEntries() => RemoveEntries(SelectedApkInfos(), "高亮");
    private void RemoveCheckedEntries() => RemoveEntries(SelectedApks(), "勾选");

    private void RemoveEntries(List<ApkInfo> selected, string scope)
    {
        if (selected.Count == 0)
        {
            LogLine($"请先{(scope == "勾选" ? "勾选" : "高亮选中")}要删除的 APK 条目", Color.DimGray);
            return;
        }
        if (selected.Count > 1)
        {
            var preview = string.Join(Environment.NewLine, selected.Take(8).Select(a => a.Path));
            if (selected.Count > 8) preview += $"{Environment.NewLine}... 等共 {selected.Count} 个条目";
            var confirm = MessageBox.Show(this,
                $"将从仓库移除以下 {selected.Count} 个{scope}条目（APK 文件保留在磁盘上）：{Environment.NewLine}{Environment.NewLine}" +
                $"{preview}{Environment.NewLine}{Environment.NewLine}确定继续？",
                "删除条目确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (confirm != DialogResult.Yes) return;
        }
        var paths = selected.Select(a => a.Path).ToList();
        var removed = _repo.Remove(paths);
        if (removed == 0) return;
        SaveRepositoryQuietly();
        RemoveApkRows(paths);
        SetStatus($"已从仓库移除 {removed} 个{scope}条目（文件保留，仓库剩 {_repo.Count} 个）");
        LogLine($"已移除 {removed} 个 APK{scope}条目（仅移除仓库记录，文件保留；目录内文件下次扫描目录会重新加入）", Color.Green);
    }

    private void DeleteSelectedApkFiles() => DeleteApkFiles(SelectedApkInfos(), "高亮");
    private void DeleteCheckedApkFiles() => DeleteApkFiles(SelectedApks(), "勾选");

    private void DeleteApkFiles(List<ApkInfo> selected, string scope)
    {
        if (selected.Count == 0)
        {
            LogLine($"请先{(scope == "勾选" ? "勾选" : "高亮选中")}要删除的 APK 条目", Color.DimGray);
            return;
        }

        var preview = string.Join(Environment.NewLine, selected.Take(8).Select(a => a.Path));
        if (selected.Count > 8) preview += $"{Environment.NewLine}... 等共 {selected.Count} 个文件";
        var confirm = MessageBox.Show(this,
            $"⚠️ 此操作非常危险，可能导致不可逆的数据丢失！{Environment.NewLine}{Environment.NewLine}" +
            $"将永久删除磁盘上的以下 {selected.Count} 个{scope} APK 文件（不进入回收站），并从仓库移除：{Environment.NewLine}" +
            $"{preview}{Environment.NewLine}{Environment.NewLine}确定继续？",
            "删除 APK 文件确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes) return;

        var removedPaths = new List<string>();
        var failures = new List<string>();
        foreach (var apk in selected)
        {
            try
            {
                if (File.Exists(apk.Path)) File.Delete(apk.Path);
                removedPaths.Add(apk.Path);
            }
            catch (Exception ex)
            {
                failures.Add($"{apk.Name}: {ex.Message}");
                LogLine($"删除文件失败 {apk.Path}: {ex.Message}", Color.Red);
            }
        }

        if (removedPaths.Count > 0)
        {
            _repo.Remove(removedPaths);
            SaveRepositoryQuietly();
            RemoveApkRows(removedPaths);
        }

        if (failures.Count > 0)
        {
            MessageBox.Show(this,
                "以下文件删除失败（对应条目已保留）：" + Environment.NewLine + string.Join(Environment.NewLine, failures),
                "删除失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        if (removedPaths.Count > 0)
        {
            SetStatus($"已删除 {removedPaths.Count} 个{scope} APK 文件（仓库剩 {_repo.Count} 个）");
            LogLine($"已删除 {removedPaths.Count} 个 APK{scope}文件及其仓库条目", Color.Green);
        }
    }

    private void SetupTaskPanel(Panel parent)
    {
        // 全部用表布局行：绝对 Left/Top/Width 在窄窗口或高缩放下会把「回滚」按钮与说明文字裁掉。
        // AutoSize + Dock=Top 让内容高度随行撑开，超出时由外层 Panel 的 AutoScroll 接管。
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 10,
            Padding = new Padding(12),
            Margin = new Padding(0),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (var i = 0; i < grid.RowCount; i++)
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, i is 7 ? 40F : i is 8 or 9 ? 40F : i is 6 ? 34F : i is 0 ? 28F : 26F));

        void AddAt(Control c, int row) => grid.Controls.Add(c, 0, row);
        Label MakeNote(string text, Color color) => new()
        {
            Text = text, Dock = DockStyle.Fill, AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft, ForeColor = color,
        };
        void StyleCheck(CheckBox chk, string text)
        {
            chk.Text = text;
            chk.AutoSize = true;
            chk.Dock = DockStyle.None;
            chk.Anchor = AnchorStyles.Left;
            chk.Margin = new Padding(12, 0, 0, 0);
        }

        AddAt(new Label
        {
            Text = "选项", Dock = DockStyle.Fill, AutoSize = false,
            Font = new Font(Control.DefaultFont, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft,
        }, 0);

        StyleCheck(_chkForce, "强制重装（同版本也装）");
        AddAt(_chkForce, 1);
        StyleCheck(_chkNoVer, "跳过版本检测（全部重装）");
        AddAt(_chkNoVer, 2);
        StyleCheck(_chkDry, "干跑（只预览，不真装）");
        AddAt(_chkDry, 3);
        StyleCheck(_chkLaunch, "装完自动启动 App");
        AddAt(_chkLaunch, 4);
        StyleCheck(_chkWatching, "监听模式（插上设备自动装）");
        _chkWatching.CheckedChanged += (_, _) =>
        {
            if (_loadingSettings) return;
            if (_settings.AutoWatchEnabled == _chkWatching.Checked) return;
            _settings.AutoWatchEnabled = _chkWatching.Checked;
            SaveSettingsQuietly();
            RestartAutoUpdate();
            SyncTrayWatch();
            if (!_chkWatching.Checked)
                LogLine("自动更新：监听模式已关闭", Color.DimGray);
        };
        AddAt(_chkWatching, 5);

        var jobsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0),
        };
        jobsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80F));
        jobsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        jobsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        jobsRow.Controls.Add(new Label
        {
            Text = "并发数:", Dock = DockStyle.Fill, AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0),
        }, 0, 0);
        _jobs.Minimum = 1; _jobs.Maximum = 16; _jobs.Width = 80;
        _jobs.Value = Math.Max(1, _settings.Jobs);
        _jobs.Anchor = AnchorStyles.Left;
        _jobs.Margin = new Padding(0);
        jobsRow.Controls.Add(_jobs, 1, 0);
        AddAt(jobsRow, 6);

        // 三个按钮等分整行，宽度随面板伸缩；不再靠 x=20/150/240 的固定坐标
        var buttonRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0),
        };
        // 「回滚（先卸载）」文字最长，给足份额，最小窗口(980)下也不会被裁
        buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
        buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        buttonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48F));
        buttonRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _btnStart.Text = "开始安装";
        _btnStart.Dock = DockStyle.Fill;
        _btnStart.Margin = new Padding(0, 0, 4, 0);
        _btnStart.BackColor = Color.FromArgb(0, 120, 215);
        _btnStart.ForeColor = Color.White;
        _btnStart.FlatStyle = FlatStyle.Flat;
        _btnStart.Click += async (_, _) => await StartInstallAsync();
        buttonRow.Controls.Add(_btnStart, 0, 0);

        _btnCancel.Text = "取消";
        _btnCancel.Dock = DockStyle.Fill;
        _btnCancel.Margin = new Padding(0, 0, 4, 0);
        _btnCancel.Enabled = false;
        _btnCancel.Click += (_, _) =>
        {
            if (_cts == null || _cancelling) return;
            _cancelling = true;
            _btnCancel.Enabled = false;
            SetStatus("正在取消…（等待当前设备上的 adb 命令结束）");
            _cts.Cancel();
        };
        buttonRow.Controls.Add(_btnCancel, 1, 0);

        _btnRollback.Text = "回滚（先卸载）";
        _btnRollback.Dock = DockStyle.Fill;
        _btnRollback.Margin = new Padding(0);
        _btnRollback.Click += async (_, _) => await RollbackAsync();
        buttonRow.Controls.Add(_btnRollback, 2, 0);
        AddAt(buttonRow, 7);

        // AutoSize=false 的说明文字会自动换行，长句不再被固定宽度裁掉
        AddAt(MakeNote("回滚说明：回滚会把目标包先卸载再装旧版，应用数据会丢失。", Color.DarkRed), 8);
        AddAt(MakeNote("签名一致：覆盖安装要求新旧包签名相同，否则会失败。", Color.DimGray), 9);

        parent.Controls.Add(grid);
    }

    private void SetupLogTab()
    {
        _log.Dock = DockStyle.Fill;
        _log.ReadOnly = true;
        _log.BackColor = Color.White;
        // 字体族保持等宽（日志对齐），字号跟随系统默认，避免高缩放下偏小
        _log.Font = new Font("Consolas", Control.DefaultFont.SizeInPoints);
        var page = new TabPage("日志") { Controls = { _log } };
        _tabs.TabPages.Add(page);
    }

    private void SetupStatsTab()
    {
        _statsGrid.Dock = DockStyle.Fill;
        _statsGrid.ReadOnly = true;
        _statsGrid.AllowUserToAddRows = false;
        _statsGrid.RowHeadersVisible = false;
        _statsGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _statsGrid.ShowCellToolTips = true;
        // 失败明细的「原因 + 建议」往往是长文本：允许换行 + 行高自适应，鼠标悬停看全文
        _statsGrid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _statsGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells;
        var page = new TabPage("统计") { Controls = { _statsGrid } };
        _tabs.TabPages.Add(page);
    }

    private void SetupHistoryTab()
    {
        _historyGrid.Dock = DockStyle.Fill;
        _historyGrid.ReadOnly = true;
        _historyGrid.AllowUserToAddRows = false;
        _historyGrid.RowHeadersVisible = false;
        _historyGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _historyGrid.ShowCellToolTips = true;

        // 顶部过滤条：最近 2000 条里按设备/包名/结果/详情关键字定位（P2）
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(6, 4, 6, 4),
            Margin = new Padding(0),
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bar.Controls.Add(new Label
        {
            Text = "过滤:", AutoSize = true, Anchor = AnchorStyles.Left,
            TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 4, 6, 0),
        }, 0, 0);
        _historyFilter.Dock = DockStyle.Fill;
        _historyFilter.Margin = new Padding(0, 0, 6, 0);
        _historyFilter.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            ApplyHistoryFilter();
        };
        bar.Controls.Add(_historyFilter, 1, 0);
        var btnFilter = new Button { Text = "筛选", AutoSize = true, MinimumSize = new Size(64, 26), Margin = new Padding(0, 0, 6, 0) };
        btnFilter.Click += (_, _) => ApplyHistoryFilter();
        bar.Controls.Add(btnFilter, 2, 0);
        var btnClear = new Button { Text = "清除", AutoSize = true, MinimumSize = new Size(64, 26), Margin = new Padding(0) };
        btnClear.Click += (_, _) => { _historyFilter.Text = ""; ApplyHistoryFilter(); };
        bar.Controls.Add(btnClear, 3, 0);

        _historyPage = new TabPage("历史");
        _historyPage.Controls.Add(_historyGrid);
        _historyPage.Controls.Add(bar);
        _tabs.TabPages.Add(_historyPage);
    }

    /// <summary>「添加目录...」选择文件夹后追加一行，不覆盖已有目录。</summary>
    private void AddDirectoryFromDialog()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "添加 APK 目录",
            SelectedPath = _apkDirs.FirstOrDefault(Directory.Exists) ?? "",
        };
        if (dlg.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath)) return;
        var selected = Path.GetFullPath(dlg.SelectedPath);
        if (_apkDirs.Any(p => string.Equals(p, selected, StringComparison.OrdinalIgnoreCase)))
        {
            LogLine("该目录已在列表中: " + selected, Color.DimGray);
            return;
        }
        var lines = _apkDirs.ToList();
        lines.Add(selected);
        _dirBox.Text = string.Join(Environment.NewLine, lines);
        ApplyDirectoriesFromBox();
    }

    /// <summary>解析多行目录输入：一行一个，去空行、去重，相对路径按 exe 目录解析。</summary>
    private List<string> ParseDirectoryLines(string text)
    {
        var result = new List<string>();
        foreach (var raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;
            var resolved = _settings.ResolvePath(trimmed);
            if (!result.Contains(resolved, StringComparer.OrdinalIgnoreCase)) result.Add(resolved);
        }
        return result;
    }

    /// <summary>把输入框里手填/切换的 APK 目录列表写回配置，并按全部目录同步仓库。</summary>
    private void ApplyDirectoriesFromBox()
    {
        var parsed = ParseDirectoryLines(_dirBox.Text);
        // 清空或只剩空行：还原已保存目录，避免误操作把目录全部清掉
        if (parsed.Count == 0)
        {
            _dirBox.Text = string.Join(Environment.NewLine, _apkDirs);
            return;
        }
        if (parsed.SequenceEqual(_apkDirs, StringComparer.OrdinalIgnoreCase))
        {
            _dirBox.Text = string.Join(Environment.NewLine, _apkDirs);
            return;
        }
        var missing = parsed.Where(p => !Directory.Exists(p)).ToList();
        if (missing.Count > 0)
        {
            LogLine("APK 目录不存在: " + string.Join("；", missing), Color.Red);
            SetStatus("APK 目录不存在");
            _dirBox.Text = string.Join(Environment.NewLine, _apkDirs);
            return;
        }
        _apkDirs = parsed;
        _dirBox.Text = string.Join(Environment.NewLine, _apkDirs);
        _settings.ApkDirectories = _apkDirs.ToList();
        SaveSettingsQuietly();
        // 目录框失去焦点时是「静默应用」，这里补一条可见反馈，避免用户不知道改动已生效
        SetStatus($"APK 目录已应用（{_apkDirs.Count} 个），正在扫描…");
        LogLine($"APK 目录已更新为 {_apkDirs.Count} 个：{string.Join("；", _apkDirs)}", Color.DodgerBlue);
        RestartRepositoryWatcher();
        ScanDirectories();
    }

    // ---------- APK 目录变动自动刷新仓库 ----------

    /// <summary>按当前 APK 目录/递归设置重建目录监听；设置在设置页切换后也会经 ApplySettings 走到这里。</summary>
    private void RestartRepositoryWatcher()
    {
        _repoWatcher?.Dispose();
        _repoWatcher = null;
        if (!_settings.AutoRefreshRepository) return;
        var dirs = _apkDirs.Where(Directory.Exists).ToList();
        if (dirs.Count == 0) return;
        _repoWatcher = new RepositoryWatcher(dirs, _settings.ScanSubdirectories);
        _repoWatcher.Changed += OnRepositoryDirectoryChanged;
        if (_repoWatcher.WatchedCount > 0)
            LogLine($"仓库自动刷新：已监听 {_repoWatcher.WatchedCount} 个 APK 目录，拷入/替换/删除 APK 后自动同步", Color.DimGray);
    }

    /// <summary>目录监听回调（线程池线程）→ 切回 UI 线程做仓库同步；安装进行中则延后到安装结束。</summary>
    private void OnRepositoryDirectoryChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(OnRepositoryDirectoryChanged)); }
            catch (InvalidOperationException) { /* 含 ObjectDisposedException（窗体已释放） */ }
            return;
        }
        if (_taskBusy.IsBusy || _repoBusy)
        {
            _repoRescanPending = true;
            return;
        }
        SyncRepositoryFromWatcher();
    }

    /// <summary>目录变动后按当前目录做一次增量同步（新增/更新/移除），有变化才刷新界面并记录日志。</summary>
    private async void SyncRepositoryFromWatcher()
    {
        if (_repo == null) return;
        if (_repoBusy) { _repoRescanPending = true; return; }
        var repo = _repo;
        var dirs = _apkDirs.Where(Directory.Exists).ToList();
        if (dirs.Count == 0) return;
        var recursive = _settings.ScanSubdirectories;
        SetRepoBusy(true);
        try
        {
            // aapt 解析放到线程池，避免一次拷入多个 APK 时窗口无响应
            var r = await Task.Run(() => repo.SyncDirectories(dirs, recursive, _parser)).ConfigureAwait(true);
            if (r.Added == 0 && r.Updated == 0 && r.Removed == 0) return;
            SaveRepositoryQuietly();
            RefreshApkView();
            SetStatus($"APK 目录有变动，已自动刷新仓库：新增 {r.Added} / 更新 {r.Updated} / 移除 {r.Removed}（共 {repo.Count} 个 APK）");
            LogLine($"自动刷新仓库（目录文件变动）：新增 {r.Added}、更新 {r.Updated}、移除 {r.Removed}，仓库共 {repo.Count} 个 APK", Color.DodgerBlue);
        }
        catch (Exception ex)
        {
            LogLine("自动刷新仓库失败: " + ex.Message, Color.Red);
        }
        finally
        {
            SetRepoBusy(false);
        }
    }

    private void SaveSettingsQuietly()
    {
        try { _settings.Save(); }
        catch (Exception ex) { LogLine("保存设置失败: " + ex.Message, Color.Red); }
    }

    /// <summary>
    /// 全量刷新设备列表。adb devices 与硬件序列号探测全部 await（不再 GetAwaiter().GetResult()），
    /// 几十台设备或某台超时时界面也不会冻结；同一时刻只允许一次刷新。
    /// </summary>
    private async void RefreshDevices()
    {
        if (_refreshingDevices || IsDisposed) return;
        _refreshingDevices = true;
        UpdateBusyControls();
        try
        {
            var devices = await _adb.ListDevicesAsync().ConfigureAwait(true);
            if (IsDisposed) return;
            FillNetworkProps(devices);
            devices = await DeduplicateTransportsAsync(devices).ConfigureAwait(true);
            if (IsDisposed) return;
            // 已删除（隐藏）的设备刷新后仍不显示，可在右键菜单恢复
            var ignored = new HashSet<string>(_settings.IgnoredDeviceSerials, StringComparer.Ordinal);
            var visible = devices.Where(d => !ignored.Contains(d.Serial)).ToList();
            var hiddenCount = devices.Count - visible.Count;
            // 刷新前记住用户已勾选的设备：清空重建时按 serial 还原，
            // 避免手动取消勾选的设备一刷新就被重新全勾上（新插入设备仍由监听逻辑自动勾）。
            var hadItems = _deviceList.Items.Count > 0;
            var checkedSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ListViewItem item in _deviceList.CheckedItems)
                if (item.Tag is DeviceInfo cd) checkedSerials.Add(cd.Serial);
            var keepChecked = DeviceSelection.RetainChecked(visible, checkedSerials, hadItems);
            _deviceList.BeginUpdate();
            try
            {
                _deviceList.Items.Clear();
                foreach (var d in visible)
                    _deviceList.Items.Add(CreateDeviceItem(d, autoCheck: keepChecked.Contains(d.Serial)));
            }
            finally
            {
                _deviceList.EndUpdate();
            }
            UpdateEmptyStates();
            ReportUnauthorized(visible);
            var unauthorized = visible.Count(d => d.State == "unauthorized");
            SetStatus($"设备刷新完成：{visible.Count(d => d.IsOnline)} 台在线 / {visible.Count} 台已连接" +
                      (unauthorized > 0 ? $"，{unauthorized} 台未授权（请在手机/平板屏幕上点「允许 USB 调试」）" : "") +
                      (hiddenCount > 0 ? $"（已隐藏 {hiddenCount} 台）" : ""));
            UpdateAutoStatus();
            // 型号/Android 版本走后台 adb getprop 补读，读完增量刷新行，不阻塞界面
            EnrichDevicePropsAsync(visible);
        }
        catch (Exception ex)
        {
            LogLine("设备刷新失败: " + ex.Message, Color.Red);
            SetStatus("设备刷新失败");
        }
        finally
        {
            _refreshingDevices = false;
            if (!IsDisposed) UpdateBusyControls();
        }
    }

    /// <summary>
    /// 加载仓库文件（不再每次启动全量扫描目录；首次无仓库文件时从 APK 目录导入一次）。
    /// aapt 解析在线程池执行，界面只在结果回来后刷新，首次导入大量 APK 也不会卡窗口。
    /// </summary>
    private async void LoadRepository()
    {
        if (_repoBusy) return;
        SetRepoBusy(true);
        try
        {
            var repoPath = _settings.ResolvedRepositoryFile;
            var repoExisted = File.Exists(repoPath);
            _repo = new ApkRepository(repoPath);

            var pruned = 0;
            var refreshed = 0;
            var changed = false;
            try
            {
                var repo = _repo;
                var result = await Task.Run(() => repo.Load(_parser)).ConfigureAwait(true);
                pruned = result.Pruned;
                refreshed = result.Refreshed;
                changed = result.Changed;
                if (repo.LoadWarning != null)
                    LogLine(repo.LoadWarning + "（原文件已备份为 .corrupt）", Color.Orange);
            }
            catch (Exception ex)
            {
                LogLine("读取 APK 仓库文件失败，已按空仓库启动: " + ex.Message, Color.Red);
                _repo = new ApkRepository(repoPath);
            }

            // 兼容旧版：把 appsettings.json 里的 ExtraApkPaths 迁移进仓库文件
            if (_settings.ExtraApkPaths.Count > 0)
            {
                var extra = _settings.ExtraApkPaths.ToList();
                var repo = _repo;
                var legacy = await Task.Run(() => repo.ImportManual(extra, _parser)).ConfigureAwait(true);
                if (legacy > 0)
                {
                    changed = true;
                    LogLine($"已将 {legacy} 个旧版额外 APK 路径迁移到仓库文件", Color.Green);
                }
                _settings.ExtraApkPaths.Clear();
                SaveSettingsQuietly();
            }

            // 首次使用（还没有仓库文件）：从当前 APK 目录列表导入一次，之后完全以仓库文件为准
            if (!repoExisted)
            {
                var dirs = _apkDirs.ToList();
                var recursive = _chkRecursive.Checked;
                var repo = _repo;
                var first = await Task.Run(() => repo.SyncDirectories(dirs, recursive, _parser)).ConfigureAwait(true);
                if (first.Changed)
                {
                    changed = true;
                    LogLine($"首次使用：已从 {dirs.Count} 个 APK 目录导入 {first.Added} 个 APK", Color.DodgerBlue);
                }
            }

            if (changed) SaveRepositoryQuietly();
            RefreshApkView();
            LoadHistory();
            var msg = $"仓库已加载 {_repo.Count} 个 APK";
            if (pruned > 0) msg += $"，清理失效 {pruned} 个";
            if (refreshed > 0) msg += $"，更新 {refreshed} 个";
            SetStatus(msg);
            if (pruned > 0) LogLine($"仓库清理了 {pruned} 个文件已不存在的条目", Color.DimGray);
        }
        catch (Exception ex)
        {
            LogLine("加载仓库失败: " + ex.Message, Color.Red);
        }
        finally
        {
            SetRepoBusy(false);
        }
    }

    /// <summary>「扫描目录」：按当前配置的全部目录同步目录来源条目，手动添加的条目不受影响。</summary>
    private async void ScanDirectories()
    {
        if (_repo == null || _repoBusy) return;
        if (_apkDirs.Count == 0)
        {
            LogLine("尚未配置 APK 目录", Color.Red);
            SetStatus("尚未配置 APK 目录");
            return;
        }
        var existing = _apkDirs.Where(Directory.Exists).ToList();
        if (existing.Count == 0)
        {
            LogLine("APK 目录不存在: " + string.Join("；", _apkDirs), Color.Red);
            SetStatus("APK 目录不存在");
            return;
        }
        var repo = _repo;
        var recursive = _chkRecursive.Checked;
        SetRepoBusy(true);
        try
        {
            var r = await Task.Run(() => repo.SyncDirectories(existing, recursive, _parser)).ConfigureAwait(true);
            if (r.Changed) SaveRepositoryQuietly();
            RefreshApkView();
            SetStatus($"扫描目录完成：{existing.Count} 个目录，仓库共 {repo.Count} 个 APK（新增 {r.Added} / 更新 {r.Updated} / 移除 {r.Removed}）");
            LogLine($"扫描目录（{string.Join("；", existing)}）：新增 {r.Added}、更新 {r.Updated}、移除 {r.Removed}，仓库共 {repo.Count} 个 APK", Color.DodgerBlue);
        }
        catch (Exception ex)
        {
            LogLine("扫描 APK 目录失败: " + ex.Message, Color.Red);
            SetStatus("扫描目录失败");
        }
        finally
        {
            SetRepoBusy(false);
        }
    }

    /// <summary>「刷新仓库」：校验所有条目文件是否存在、重解析变化过的文件；不重新枚举目录、不恢复已移除的条目。</summary>
    private async void RefreshRepository()
    {
        if (_repo == null || _repoBusy) return;
        var repo = _repo;
        SetRepoBusy(true);
        try
        {
            var r = await Task.Run(() => repo.Refresh(_parser)).ConfigureAwait(true);
            if (r.Changed) SaveRepositoryQuietly();
            RefreshApkView();
            SetStatus($"仓库已刷新：共 {repo.Count} 个 APK（更新 {r.Updated} / 移除失效 {r.Removed}）");
            LogLine($"刷新仓库：更新 {r.Updated}、移除失效 {r.Removed}，当前 {repo.Count} 个 APK", Color.DodgerBlue);
        }
        catch (Exception ex)
        {
            LogLine("刷新仓库失败: " + ex.Message, Color.Red);
        }
        finally
        {
            SetRepoBusy(false);
        }
    }

    private void RefreshApkView()
    {
        var hadItems = _apkList.Items.Count > 0;
        var checkedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (hadItems)
        {
            foreach (ListViewItem item in _apkList.CheckedItems)
                if (item.Tag is ApkInfo a) checkedPaths.Add(a.Path);
        }

        _apks = _repo.Entries.Select(e => e.ToApkInfo()).ToList();
        _autoApks = ApkSelection.LatestPerPackage(_apks);
        _apkList.BeginUpdate();
        try
        {
            _apkList.Items.Clear();
            foreach (var apk in _apks)
            {
                var item = CreateApkItem(apk);
                if (hadItems)
                    item.Checked = checkedPaths.Contains(apk.Path);
                _apkList.Items.Add(item);
            }
        }
        finally
        {
            _apkList.EndUpdate();
        }
        ApplyApkSort();
        UpdateEmptyStates();
    }

    private static ListViewItem CreateApkItem(ApkInfo apk)
    {
        var item = new ListViewItem(apk.Name) { Tag = apk, Checked = true };
        item.SubItems.Add(apk.PackageName ?? "(解析失败)");
        item.SubItems.Add(apk.VersionName ?? "");
        item.SubItems.Add(apk.VersionCode?.ToString() ?? "");
        item.SubItems.Add(apk.SizeText);
        item.SubItems.Add(apk.Path);
        return item;
    }

    private void ApplyApkSort()
    {
        if (_apkSortColumn < 0) return;
        _apkList.ListViewItemSorter = new ApkListSorter(_apkSortColumn, _apkSortAscending);
        _apkList.Sort();
    }

    private void RemoveApkRows(IEnumerable<string> paths)
    {
        var set = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        _apkList.BeginUpdate();
        try
        {
            for (var i = _apkList.Items.Count - 1; i >= 0; i--)
            {
                if (_apkList.Items[i].Tag is ApkInfo a && set.Contains(a.Path))
                    _apkList.Items.RemoveAt(i);
            }
        }
        finally
        {
            _apkList.EndUpdate();
        }
        _apks = _repo.Entries.Select(e => e.ToApkInfo()).ToList();
        UpdateEmptyStates();
    }

    private void SaveRepositoryQuietly()
    {
        try { _repo.Save(); }
        catch (Exception ex) { LogLine("保存 APK 仓库失败: " + ex.Message, Color.Red); }
    }

    private bool IsUnderConfiguredDirectory(string fullPath)
    {
        foreach (var dir in _apkDirs)
        {
            var prefix = GetDirectoryPrefix(dir);
            if (prefix != null && fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string? GetDirectoryPrefix(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return null;
        try
        {
            return Path.GetFullPath(directory)
                       .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        }
        catch
        {
            return null;
        }
    }

    private List<ApkInfo> SelectedApkInfos() =>
        _apkList.SelectedItems.Cast<ListViewItem>()
            .Select(i => i.Tag as ApkInfo)
            .Where(a => a != null)
            .Select(a => a!)
            .ToList();

    private List<DeviceInfo> SelectedDevices() =>
        _deviceList.CheckedItems.Cast<ListViewItem>()
            .Select(i => i.Tag as DeviceInfo)
            .Where(d => d is { IsOnline: true })
            .Select(d => d!)
            .ToList();

    private List<ApkInfo> SelectedApks() =>
        _apkList.CheckedItems.Cast<ListViewItem>()
            .Select(i => i.Tag as ApkInfo)
            .Where(a => a != null)
            .Select(a => a!)
            .ToList();

    private async Task StartInstallAsync() => await RunAsync(false);

    private async Task RollbackAsync()
    {
        var apks = SelectedApks();
        if (apks.Count == 0) { MessageBox.Show("请先勾选要装的 APK（旧版本包）", "回滚", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        var pkg = apks[0].PackageName;
        if (string.IsNullOrEmpty(pkg)) { MessageBox.Show("该 APK 无法解析包名，不能回滚", "回滚", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

        var result = MessageBox.Show(
            $"回滚将先卸载设备上的 {pkg}（应用数据会丢失），再安装选中的 APK。\n\n确定继续？",
            "回滚确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (result != DialogResult.Yes) return;

        await RunAsync(true, pkg);
    }

    private async Task RunAsync(
        bool downgrade,
        string? pkg = null,
        IReadOnlyList<DeviceInfo>? deviceOverride = null,
        IReadOnlyList<ApkInfo>? apkOverride = null)
    {
        var devices = deviceOverride?.Where(d => d.IsOnline).ToList() ?? SelectedDevices();
        var apks = apkOverride?.ToList() ?? SelectedApks();
        if (devices.Count == 0) { MessageBox.Show("请先勾选至少一台在线设备", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (apks.Count == 0) { MessageBox.Show("请先勾选至少一个 APK", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        // 登记统一忙信号：网络设备后台重连与管理对话框据此让路
        using var busyScope = _taskBusy.Enter();

        // 只安装选中的 APK（勾选项或版本看板指定的落后项），其余安装逻辑保持一致
        var selectedSource = new ListApkSource(apks.Select(a => a.Path).ToList());
        var installer = new InstallService(_adb, _parser, selectedSource, _history);
        installer.ApksPrepared += (_, prepared) => _apks = prepared;

        var options = new InstallOptions
        {
            Force = _chkForce.Checked,
            NoVersionCheck = _chkNoVer.Checked,
            DryRun = _chkDry.Checked,
            LaunchAfterInstall = _chkLaunch.Checked,
            Jobs = (int)_jobs.Value,
            Downgrade = downgrade,
            DowngradePackage = pkg,
        };

        _cts = new CancellationTokenSource();
        var total = devices.Count * apks.Count;
        var done = 0;
        _cancelling = false;
        SetBusy(true);
        SetStatus($"正在安装：{devices.Count} 台设备 × {apks.Count} 个 APK");
        ShowInstallProgress(0, total);
        _tabs.SelectedIndex = 0;
        if (options.DryRun) LogLine("=== 干跑模式：只预览，不真正安装 ===", Color.Cyan);
        if (downgrade) LogLine($"=== 回滚模式：先卸载 {pkg}（数据丢失） ===", Color.OrangeRed);
        LogLine($"开始：{devices.Count} 台设备 × {apks.Count} 个 APK，并发 {options.Jobs}", Color.DodgerBlue);

        var progress = new Progress<InstallResult>(r =>
        {
            var color = r.Status switch
            {
                InstallStatus.Ok => Color.Green,
                InstallStatus.Skip => Color.Gray,
                InstallStatus.Fail => Color.Red,
                InstallStatus.Will => Color.DodgerBlue,
                _ => Color.Black,
            };
            LogLine($"{r.Serial}  {r.ApkName}  {r.Message}", color);
            done++;
            ShowInstallProgress(done, total);
        });

        try
        {
            var summary = await installer.RunAsync(devices, options, progress, _cts.Token);
            ShowSummary(summary);
            LoadHistory();
            SetStatus($"完成：成功 {summary.Ok} / 跳过 {summary.Skip} / 失败 {summary.Fail} / 将装 {summary.Will}");
            LogLine($"完成：总计 {summary.Total}  成功 {summary.Ok}  跳过 {summary.Skip}  失败 {summary.Fail}  将装 {summary.Will}",
                summary.Fail > 0 ? Color.Red : Color.Green);
        }
        catch (OperationCanceledException)
        {
            LogLine("已取消", Color.OrangeRed);
            SetStatus($"已取消（完成 {done}/{total}）");
        }
        catch (Exception ex)
        {
            LogLine("执行出错: " + ex.Message, Color.Red);
            SetStatus("执行出错");
        }
        finally
        {
            var cts = _cts;
            _cts = null;
            cts?.Dispose();
            _cancelling = false;
            SetBusy(false);
            HideInstallProgress();
            if (_repoRescanPending && !IsDisposed)
            {
                _repoRescanPending = false;
                SyncRepositoryFromWatcher();
            }
        }
    }

    private void ShowSummary(InstallSummary s)
    {
        _statsGrid.DataSource = null;
        _statsGrid.Columns.Clear();
        _statsGrid.Rows.Clear();

        _statsGrid.Columns.Add("维度", "维度");
        _statsGrid.Columns.Add("名称", "名称");
        _statsGrid.Columns.Add("成功", "成功");
        _statsGrid.Columns.Add("跳过", "跳过");
        _statsGrid.Columns.Add("失败", "失败");
        _statsGrid.Columns.Add("将装", "将装");
        _statsGrid.Columns.Add("详情（失败原因 + 建议）", "详情（失败原因 + 建议）");
        // 失败明细独立成「详情」列并给足宽度，不再把整串塞进均分的「名称」列
        _statsGrid.Columns[0].FillWeight = 35F;
        _statsGrid.Columns[1].FillWeight = 90F;
        for (var i = 2; i <= 5; i++) _statsGrid.Columns[i].FillWeight = 25F;
        _statsGrid.Columns[6].FillWeight = 180F;

        AddStatRow("总计", "-", s.Ok, s.Skip, s.Fail, s.Will);
        foreach (var (name, c) in s.ByDevice) AddStatRow("按设备", name, c.Ok, c.Skip, c.Fail, c.Will);
        foreach (var (name, c) in s.ByApk) AddStatRow("按 APK", name, c.Ok, c.Skip, c.Fail, c.Will);
        foreach (var f in s.Failures)
        {
            var name = $"{f.Serial} | {f.ApkName}";
            var index = _statsGrid.Rows.Add("失败明细", name, "", "", "", "", f.Message);
            var row = _statsGrid.Rows[index];
            row.Cells[1].ToolTipText = name;
            row.Cells[6].ToolTipText = f.Message;
        }
    }

    private void AddStatRow(string dim, string name, int ok, int skip, int fail, int will) =>
        _statsGrid.Rows.Add(dim, name, ok, skip, fail, will, "");

    private void LoadHistory()
    {
        // 只从 CSV 尾部读最近若干条：定时窗口长期运行后文件可能有几十万行，
        // 全量 ReadAll 会把 UI 线程卡死；更早的记录仍完整保留在文件里。
        var page = _history.ReadRecent();
        _historyTruncated = page.Truncated;
        var rows = page.Rows;
        _historyHeader = rows.Count > 0 ? rows[0] : null;
        _historyRows = rows.Count > 0 ? rows.Skip(1).ToList() : Array.Empty<string[]>();
        ApplyHistoryFilter();
    }

    /// <summary>按关键字重建历史表格；表头与截断提示保留，长单元格用 ToolTip 看全文。</summary>
    private void ApplyHistoryFilter()
    {
        if (_historyPage == null) return;
        var keyword = _historyFilter.Text.Trim();
        var filtered = HistoryRowFilter.Filter(_historyRows, keyword);
        _historyPage.Text = (_historyTruncated ? $"历史（最近 {HistoryService.DefaultMaxRecords} 条）" : "历史")
                           + (keyword.Length > 0 ? $" · 命中 {filtered.Count}" : "");

        _historyGrid.DataSource = null;
        _historyGrid.Columns.Clear();
        _historyGrid.Rows.Clear();
        if (_historyHeader == null) return;
        foreach (var name in _historyHeader) _historyGrid.Columns.Add($"c{_historyGrid.Columns.Count}", name);
        foreach (var row in filtered)
        {
            var index = _historyGrid.Rows.Add(row);
            var cells = _historyGrid.Rows[index].Cells;
            for (var c = 0; c < row.Length && c < cells.Count; c++)
                cells[c].ToolTipText = row[c];
        }
    }

    /// <summary>全局异常兜底在界面留痕：只给一句摘要，完整堆栈在 exe 同目录 error.log。</summary>
    public void ReportInternalError(Exception ex) =>
        LogLine($"内部异常已写入 error.log：{ex.GetType().Name}: {ex.Message}", Color.Red);

    private void LogLine(string text, Color color)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => LogLine(text, color))); return; }
        _log.SelectionStart = _log.TextLength;
        _log.SelectionColor = color;
        _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\n");
        _log.ScrollToCaret();
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => SetStatus(text))); return; }
        _statusLabel.Text = text;
    }

    /// <summary>状态栏显示「已完成 N / 共 M」与连续进度条，任务结束时复位。</summary>
    private void ShowInstallProgress(int done, int total)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => ShowInstallProgress(done, total))); return; }
        _progressLabel.Visible = true;
        _statusProgress.Visible = true;
        _statusProgress.Maximum = Math.Max(1, total);
        _statusProgress.Value = Math.Min(Math.Max(0, done), _statusProgress.Maximum);
        _progressLabel.Text = $"进度 {done}/{total}";
    }

    private void HideInstallProgress()
    {
        if (InvokeRequired) { BeginInvoke(new Action(HideInstallProgress)); return; }
        _progressLabel.Visible = false;
        _progressLabel.Text = "";
        _statusProgress.Visible = false;
        _statusProgress.Value = 0;
    }

    /// <summary>手动安装任务的忙状态；与仓库后台解析忙状态一起决定控件可用性。</summary>
    private void SetBusy(bool busy)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => SetBusy(busy))); return; }
        _manualBusy = busy;
        UpdateBusyControls();
    }

    /// <summary>仓库在后台解析 aapt / 同步文件期间，禁用会改动仓库或启动任务的操作。</summary>
    private void SetRepoBusy(bool busy)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => SetRepoBusy(busy))); return; }
        _repoBusy = busy;
        UpdateBusyControls();
        if (busy)
        {
            SetStatus("正在解析 APK 元数据（不阻塞界面）…");
        }
        else if (_repoRescanPending && !IsDisposed)
        {
            _repoRescanPending = false;
            SyncRepositoryFromWatcher();
        }
    }

    private void UpdateBusyControls()
    {
        var busy = _manualBusy || _repoBusy || _taskBusy.IsBusy;
        _btnStart.Enabled = !busy;
        _btnCancel.Enabled = _manualBusy && !_cancelling;
        _btnRollback.Enabled = !busy;
        _btnRefresh.Enabled = !busy && !_refreshingDevices;
        _btnNetwork.Enabled = !busy;
        _btnScan.Enabled = !busy;
        _btnRescan.Enabled = !busy;
        _apkList.AllowDrop = !busy;
        _apkEmptyHint.AllowDrop = !busy;
        _apkList.Enabled = !_repoBusy;
        UpdateVersionButtons();
        UseWaitCursor = busy;
    }

}
