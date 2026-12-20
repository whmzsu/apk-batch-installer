using ApkInstaller.Services;
using System.Diagnostics;

namespace ApkInstaller.Views;

/// <summary>
/// 轻量设置对话框：集中管理外部依赖路径与默认选项。
/// 编辑的是配置副本，取消不影响主界面；确认后写回 exe 同目录 appsettings.json。
/// </summary>
public sealed class SettingsForm : Form
{
    public AppSettings Settings { get; }

    private readonly TextBox _adbPath = new();
    private readonly TextBox _aaptPath = new();
    private readonly TextBox _historyPath = new();
    private readonly NumericUpDown _jobs = new();
    private readonly CheckBox _chkRecursive = new();
    private readonly CheckBox _chkForce = new();
    private readonly CheckBox _chkNoVer = new();
    private readonly CheckBox _chkDry = new();
    private readonly CheckBox _chkLaunch = new();
    private readonly CheckBox _chkAutoRefresh = new();
    private readonly CheckBox _chkWatch = new();
    private readonly CheckBox _chkSchedule = new();
    private readonly CheckBox _chkAutoLaunch = new();
    private readonly CheckBox _chkAutoDry = new();
    private readonly NumericUpDown _pollSeconds = new();
    private readonly NumericUpDown _debounceSeconds = new();
    private readonly NumericUpDown _scheduleMinutes = new();
    private readonly NumericUpDown _canaryCount = new();
    private readonly NumericUpDown _netReconnectSeconds = new();
    private readonly NumericUpDown _netTcpipPort = new();
    private readonly NumericUpDown _netInstallTimeout = new();
    private readonly CheckBox _chkMdnsAuto = new();
    private readonly NumericUpDown _netMdnsPoll = new();
    private readonly CheckBox _chkScanEnabled = new();
    private readonly NumericUpDown _netScanTimeout = new();
    private readonly NumericUpDown _netScanConcurrency = new();
    private readonly CheckBox _chkTrayEnabled = new();
    private readonly CheckBox _chkMinimizeToTray = new();
    private readonly CheckBox _chkCloseToTray = new();
    private readonly CheckBox _chkTrayBalloon = new();
    private readonly CheckBox _chkRunAtStartup = new();
    private readonly TextBox _resolved = new();
    private readonly Button _btnOk = new();
    private readonly Button _btnCancel = new();

    public SettingsForm(AppSettings source)
    {
        Settings = source.Clone();

        Text = "设置";
        Width = 700;
        Height = 920;
        MinimumSize = new Size(620, 560);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        // 32 行配置在 100% 缩放下也超过 920 的内容高度，允许最大化能一次看到更多行
        MaximizeBox = true;

        BuildUi();
        LoadValues();
    }

    /// <summary>
    /// AutoScaleMode.Dpi 会把窗体按缩放比例放大，高缩放 + 小屏幕时底部会超出屏幕。
    /// 此时按实际工作区再钳一次高度（按钮条已固定在窗体底部，缩小后仍可点）。
    /// </summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromHandle(Handle).WorkingArea;
        var maxHeight = area.Height - 40;
        if (Height > maxHeight) Height = Math.Max(MinimumSize.Height, maxHeight);
        var maxWidth = area.Width - 40;
        if (Width > maxWidth) Width = Math.Max(MinimumSize.Width, maxWidth);
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 36,
            Padding = new Padding(12),
            AutoScroll = true,
        };
        // 2 列布局：固定标签列 + 占满剩余的内容列。
        // 以前是 3 列（标签/输入/按钮·说明），第 3 列的 AutoSize 说明标签会把列撑到 354px，
        // 把输入列挤成 144px，导致复选框文字全部被裁；现在按钮与输入放同一嵌套行，
        // 复选框跨两列，用满面板宽度。
        // 标签列按最长标签（「mDNS 轮询(秒):」需 141px + 右边距）留 160px，
        // 避免 "aapt.exe 路径:" / "插入后等待(秒):" 被裁掉半个字。
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160F));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (var i = 0; i < root.RowCount; i++)
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
        root.RowStyles[35].Height = 110F; // 当前解析可能包含长路径，需要足够高度 + 自动换行

        AddRow(root, 0, "adb.exe 路径:", _adbPath,
            MakeButton("浏览...", (_, _) => BrowseFile(_adbPath, "adb.exe|adb.exe|可执行文件 (*.exe)|*.exe|所有文件|*.*")));
        AddRow(root, 1, "", MakeFlow(
            MakeButton("恢复自动探测", (_, _) => ResetTool("adb")),
            MakeButton("检测", (_, _) => CheckTool("adb"))), null);

        AddRow(root, 2, "aapt.exe 路径:", _aaptPath,
            MakeButton("浏览...", (_, _) => BrowseFile(_aaptPath, "aapt.exe|aapt.exe|可执行文件 (*.exe)|*.exe|所有文件|*.*")));
        AddRow(root, 3, "", MakeFlow(
            MakeButton("恢复自动探测", (_, _) => ResetTool("aapt")),
            MakeButton("检测", (_, _) => CheckTool("aapt"))), null);

        AddRow(root, 4, "历史文件:", _historyPath,
            MakeButton("浏览...", (_, _) => BrowseFile(_historyPath, "CSV 文件|*.csv|所有文件|*.*")));

        _jobs.Minimum = 1;
        _jobs.Maximum = 16;
        AddRow(root, 5, "默认并发数:", _jobs, null);

        AddRow(root, 6, "默认选项", new Panel(), null);
        _chkRecursive.Text = "扫描 APK 目录的子目录";
        _chkForce.Text = "强制重装（同版本也装）";
        _chkNoVer.Text = "跳过版本检测（全部重装）";
        _chkDry.Text = "干跑（只预览，不真装）";
        _chkLaunch.Text = "装完自动启动 App";
        AddRow(root, 7, "", _chkRecursive, null);
        AddRow(root, 8, "", _chkForce, null);
        AddRow(root, 9, "", _chkNoVer, null);
        AddRow(root, 10, "", _chkDry, null);
        AddRow(root, 11, "", _chkLaunch, null);
        _chkAutoRefresh.Text = "APK 目录有变化时自动刷新仓库（拷入/替换/删除 APK 立即同步）";
        AddRow(root, 12, "", _chkAutoRefresh, null);

        // ---- 自动更新（M1.1）----
        var autoHeader = new Label
        {
            Text = "自动更新",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Control.DefaultFont, FontStyle.Bold),
            AutoSize = false,
        };
        AddRow(root, 13, "", autoHeader, null);

        _chkWatch.Text = "监听模式：插入设备后自动检查并更新（同版本跳过）";
        _chkWatch.Dock = DockStyle.Fill;
        AddRow(root, 14, "", _chkWatch, null);

        _pollSeconds.Minimum = 1;
        _pollSeconds.Maximum = 3600;
        AddRow(root, 15, "监听轮询(秒):", _pollSeconds, null);

        _debounceSeconds.Minimum = 0;
        _debounceSeconds.Maximum = 600;
        AddRow(root, 16, "插入后等待(秒):", _debounceSeconds,
            new Label { Text = "等设备授权/就绪", AutoSize = true, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft });

        _chkSchedule.Text = "启用定时检查：每";
        _chkSchedule.AutoSize = true;
        _scheduleMinutes.Minimum = 1;
        _scheduleMinutes.Maximum = 1440;
        _scheduleMinutes.Width = 70;
        var scheduleFlow = MakeFlow(_chkSchedule, _scheduleMinutes, new Label { Text = "分钟（检查全部在线设备）", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
        AddRow(root, 17, "定时窗口:", scheduleFlow, null);

        _canaryCount.Minimum = 0;
        _canaryCount.Maximum = 1000;
        AddRow(root, 18, "灰度每批(台):", _canaryCount,
            new Label { Text = "0=不启用；先推 N 台，全成再推剩余", AutoSize = true, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft });

        _chkAutoLaunch.Text = "自动更新装完启动 App";
        AddRow(root, 19, "", _chkAutoLaunch, null);
        _chkAutoDry.Text = "自动更新干跑（只记录，不真正安装）";
        AddRow(root, 20, "", _chkAutoDry, null);

        // ---- 网络 ADB（N1）----
        var netHeader = new Label
        {
            Text = "网络 ADB",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Control.DefaultFont, FontStyle.Bold),
            AutoSize = false,
        };
        AddRow(root, 21, "", netHeader, null);

        _netReconnectSeconds.Minimum = 3;
        _netReconnectSeconds.Maximum = 3600;
        AddRow(root, 22, "重连间隔(秒):", _netReconnectSeconds,
            new Label { Text = "后台检查并重连已保存无线设备的周期", AutoSize = true, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft });

        _netTcpipPort.Minimum = 1;
        _netTcpipPort.Maximum = 65535;
        AddRow(root, 23, "转无线端口:", _netTcpipPort,
            new Label { Text = "USB 一键转无线默认端口（通常 5555）", AutoSize = true, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft });

        _netInstallTimeout.Minimum = 10;
        _netInstallTimeout.Maximum = 3600;
        AddRow(root, 24, "安装超时(秒):", _netInstallTimeout,
            new Label { Text = "无线设备安装超时（链路比 USB 慢）", AutoSize = true, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft });

        // ---- 网络 ADB（N2 / N3）----
        _chkMdnsAuto.Text = "自动发现 mDNS 无线调试服务，并跟随 Android 11+ 随机端口变化";
        AddRow(root, 25, "", _chkMdnsAuto, null);

        _netMdnsPoll.Minimum = 5;
        _netMdnsPoll.Maximum = 3600;
        AddRow(root, 26, "mDNS 轮询(秒):", _netMdnsPoll,
            new Label { Text = "独立于重连周期，避免频繁调用 adb mdns", AutoSize = true, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft });

        _chkScanEnabled.Text = "允许局域网扫描（N3）：只扫本机活动网卡所在 /24 的指定端口";
        AddRow(root, 27, "", _chkScanEnabled, null);

        _netScanTimeout.Minimum = 50;
        _netScanTimeout.Maximum = 5000;
        _netScanTimeout.Width = 90;
        _netScanConcurrency.Minimum = 1;
        _netScanConcurrency.Maximum = 256;
        _netScanConcurrency.Width = 70;
        var scanFlow = MakeFlow(
            new Label { Text = "探测超时:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) },
            _netScanTimeout,
            new Label { Text = "ms", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(4, 6, 12, 0) },
            new Label { Text = "并发:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) },
            _netScanConcurrency);
        AddRow(root, 28, "扫描参数:", scanFlow, null);

        AddRow(root, 29, "", new Label
        {
            Text = "扫描需显式点「开始扫描」才执行；仅建议在可信局域网使用。",
            AutoSize = false,
            Dock = DockStyle.Fill,
            ForeColor = Color.DimGray,
            TextAlign = ContentAlignment.MiddleLeft,
        }, null);

        // ---- 系统托盘 / 开机自启（M4）----
        var trayHeader = new Label
        {
            Text = "系统托盘 / 开机自启",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Control.DefaultFont, FontStyle.Bold),
            AutoSize = false,
        };
        AddRow(root, 30, "", trayHeader, null);

        _chkTrayEnabled.Text = "启用托盘常驻（后台自动更新不因关窗中断）";
        AddRow(root, 31, "", _chkTrayEnabled, null);

        _chkMinimizeToTray.Text = "最小化到托盘";
        _chkMinimizeToTray.AutoSize = true;
        _chkCloseToTray.Text = "关闭按钮收进托盘";
        _chkCloseToTray.AutoSize = true;
        AddRow(root, 32, "", MakeFlow(_chkMinimizeToTray, _chkCloseToTray), null);

        _chkTrayBalloon.Text = "托盘气泡通知（自动更新失败 / 灰度拦截时提示）";
        AddRow(root, 33, "", _chkTrayBalloon, null);

        _chkRunAtStartup.Text = "开机自启（登录时静默启动到托盘，写 HKCU Run，无需管理员）";
        AddRow(root, 34, "", _chkRunAtStartup, null);

        // 用只读多行 TextBox 而非 Label：Label 在 AutoSize=false 时超长文本会被裁掉，
        // TextBox 支持自动换行，长路径能完整显示。
        _resolved.ReadOnly = true;
        _resolved.Multiline = true;
        _resolved.WordWrap = true;
        _resolved.BorderStyle = BorderStyle.Fixed3D;
        _resolved.BackColor = SystemColors.Control;
        _resolved.ForeColor = Color.DimGray;
        _resolved.ScrollBars = ScrollBars.Vertical;
        AddRow(root, 35, "当前解析:", _resolved, null);

        _btnOk.Text = "确定";
        _btnOk.Width = 88;
        _btnOk.Click += Ok_Click;
        _btnCancel.Text = "取消";
        _btnCancel.Width = 88;
        _btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        // 按钮条固定在窗体底部，不放进 AutoScroll 的 TableLayoutPanel：
        // 否则必须滚到最后一行才能点到「确定 / 取消」。
        var buttonHost = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 44,
            Padding = new Padding(12, 6, 12, 6),
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
        };
        buttons.Controls.Add(_btnOk);
        buttons.Controls.Add(_btnCancel);
        buttonHost.Controls.Add(buttons);

        AcceptButton = _btnOk;
        CancelButton = _btnCancel;
        Controls.Add(root);
        Controls.Add(buttonHost);

        _adbPath.TextChanged += (_, _) => UpdateResolved();
        _aaptPath.TextChanged += (_, _) => UpdateResolved();
        _historyPath.TextChanged += (_, _) => UpdateResolved();
    }

    private void LoadValues()
    {
        _adbPath.Text = Settings.AdbPath;
        _aaptPath.Text = Settings.AaptPath;
        _historyPath.Text = Settings.HistoryFile;
        _jobs.Value = Math.Max(_jobs.Minimum, Math.Min(_jobs.Maximum, Settings.Jobs));
        _chkRecursive.Checked = Settings.ScanSubdirectories;
        _chkForce.Checked = Settings.ForceReinstall;
        _chkNoVer.Checked = Settings.SkipVersionCheck;
        _chkDry.Checked = Settings.DryRun;
        _chkLaunch.Checked = Settings.LaunchAfterInstall;
        _chkAutoRefresh.Checked = Settings.AutoRefreshRepository;
        _chkWatch.Checked = Settings.AutoWatchEnabled;
        _pollSeconds.Value = Math.Max(_pollSeconds.Minimum, Math.Min(_pollSeconds.Maximum, Settings.WatchIntervalSeconds));
        _debounceSeconds.Value = Math.Max(_debounceSeconds.Minimum, Math.Min(_debounceSeconds.Maximum, Settings.AutoWatchDebounceSeconds));
        _chkSchedule.Checked = Settings.AutoScheduleEnabled;
        _scheduleMinutes.Value = Math.Max(_scheduleMinutes.Minimum, Math.Min(_scheduleMinutes.Maximum, Settings.AutoScheduleMinutes));
        _canaryCount.Value = Math.Max(_canaryCount.Minimum, Math.Min(_canaryCount.Maximum, Settings.AutoCanaryCount));
        _chkAutoLaunch.Checked = Settings.AutoUpdateLaunch;
        _chkAutoDry.Checked = Settings.AutoUpdateDryRun;
        _netReconnectSeconds.Value = Math.Max(_netReconnectSeconds.Minimum, Math.Min(_netReconnectSeconds.Maximum, Settings.NetworkReconnectIntervalSeconds));
        _netTcpipPort.Value = Math.Max(_netTcpipPort.Minimum, Math.Min(_netTcpipPort.Maximum, Settings.NetworkTcpipPort));
        _netInstallTimeout.Value = Math.Max(_netInstallTimeout.Minimum, Math.Min(_netInstallTimeout.Maximum, Settings.NetworkInstallTimeoutSeconds));
        _chkMdnsAuto.Checked = Settings.NetworkMdnsAutoConnect;
        _netMdnsPoll.Value = Math.Max(_netMdnsPoll.Minimum, Math.Min(_netMdnsPoll.Maximum, Settings.NetworkMdnsPollSeconds));
        _chkScanEnabled.Checked = Settings.NetworkScanEnabled;
        _netScanTimeout.Value = Math.Max(_netScanTimeout.Minimum, Math.Min(_netScanTimeout.Maximum, Settings.NetworkScanTimeoutMs));
        _netScanConcurrency.Value = Math.Max(_netScanConcurrency.Minimum, Math.Min(_netScanConcurrency.Maximum, Settings.NetworkScanConcurrency));
        _chkTrayEnabled.Checked = Settings.TrayEnabled;
        _chkMinimizeToTray.Checked = Settings.MinimizeToTray;
        _chkCloseToTray.Checked = Settings.CloseToTray;
        _chkTrayBalloon.Checked = Settings.TrayBalloonEnabled;
        _chkRunAtStartup.Checked = Settings.RunAtStartup;
        UpdateResolved();
    }

    private AppSettings Probe() => new()
    {
        AdbPath = _adbPath.Text.Trim(),
        AaptPath = _aaptPath.Text.Trim(),
        ApkDirectories = Settings.ApkDirectories,
        RepositoryFile = Settings.RepositoryFile,
        HistoryFile = _historyPath.Text.Trim(),
        Jobs = (int)_jobs.Value,
    };

    private void UpdateResolved()
    {
        var p = Probe();
        var nl = Environment.NewLine;
        _resolved.Text = $"adb: {p.ResolvedAdbPath}{nl}" +
                         $"aapt: {p.ResolvedAaptPath}{nl}" +
                         $"历史: {p.ResolvedHistoryFile}{nl}" +
                         $"仓库: {p.ResolvedRepositoryFile}";
    }

    private void BrowseFile(TextBox box, string filter)
    {
        using var dlg = new OpenFileDialog { Filter = filter, Title = "选择文件" };
        var current = FullPath(box.Text);
        if (!string.IsNullOrEmpty(current) && File.Exists(current))
            dlg.InitialDirectory = Path.GetDirectoryName(current);
        if (dlg.ShowDialog(this) == DialogResult.OK)
            box.Text = dlg.FileName;
    }

    /// <summary>走自动探测逻辑（忽略输入框当前值）拿到实际路径。</summary>
    private static string DetectTool(string kind)
    {
        var probe = new AppSettings();
        return kind == "adb" ? probe.ResolvedAdbPath : probe.ResolvedAaptPath;
    }

    /// <summary>恢复自动探测：把探测到的路径直接填进输入框，用户可见可改。</summary>
    private void ResetTool(string kind)
    {
        var box = kind == "adb" ? _adbPath : _aaptPath;
        box.Text = DetectTool(kind);
    }

    /// <summary>检测：先把当前解析出的路径回填到输入框，再验证可执行文件。</summary>
    private void CheckTool(string kind)
    {
        var p = Probe();
        var path = kind == "adb" ? p.ResolvedAdbPath : p.ResolvedAaptPath;
        var box = kind == "adb" ? _adbPath : _aaptPath;
        if (!string.IsNullOrWhiteSpace(path)) box.Text = path;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            MessageBox.Show(this, $"找不到 {kind} 可执行文件，请检查路径。", "检测", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            var output = RunCapture(path, kind == "adb" ? "version" : "v");
            MessageBox.Show(this, output, $"{kind} 检测结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "检测失败: " + ex.Message, "检测", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string RunCapture(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动进程");
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        if (!proc.WaitForExit(3000))
        {
            proc.Kill();
            throw new TimeoutException("检测超时（3 秒）");
        }
        var text = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
        return string.IsNullOrWhiteSpace(text) ? "(无输出，但进程正常退出)" : text.Trim();
    }

    private static string FullPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        return Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
    }

    private void Ok_Click(object? sender, EventArgs e)
    {
        var adb = _adbPath.Text.Trim();
        var aapt = _aaptPath.Text.Trim();
        var history = _historyPath.Text.Trim();

        if (!string.IsNullOrEmpty(adb) && !File.Exists(FullPath(adb)))
        {
            MessageBox.Show(this, "adb.exe 路径不存在，请检查。", "设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!string.IsNullOrEmpty(aapt) && !File.Exists(FullPath(aapt)))
        {
            MessageBox.Show(this, "aapt.exe 路径不存在，请检查。", "设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.IsNullOrEmpty(history))
        {
            MessageBox.Show(this, "历史文件路径不能为空。", "设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Settings.AdbPath = adb;
        Settings.AaptPath = aapt;
        Settings.HistoryFile = history;
        Settings.Jobs = (int)_jobs.Value;
        Settings.ScanSubdirectories = _chkRecursive.Checked;
        Settings.ForceReinstall = _chkForce.Checked;
        Settings.SkipVersionCheck = _chkNoVer.Checked;
        Settings.DryRun = _chkDry.Checked;
        Settings.LaunchAfterInstall = _chkLaunch.Checked;
        Settings.AutoRefreshRepository = _chkAutoRefresh.Checked;
        Settings.AutoWatchEnabled = _chkWatch.Checked;
        Settings.WatchIntervalSeconds = (int)_pollSeconds.Value;
        Settings.AutoWatchDebounceSeconds = (int)_debounceSeconds.Value;
        Settings.AutoScheduleEnabled = _chkSchedule.Checked;
        Settings.AutoScheduleMinutes = (int)_scheduleMinutes.Value;
        Settings.AutoCanaryCount = (int)_canaryCount.Value;
        Settings.AutoUpdateLaunch = _chkAutoLaunch.Checked;
        Settings.AutoUpdateDryRun = _chkAutoDry.Checked;
        Settings.NetworkReconnectIntervalSeconds = (int)_netReconnectSeconds.Value;
        Settings.NetworkTcpipPort = (int)_netTcpipPort.Value;
        Settings.NetworkInstallTimeoutSeconds = (int)_netInstallTimeout.Value;
        Settings.NetworkMdnsAutoConnect = _chkMdnsAuto.Checked;
        Settings.NetworkMdnsPollSeconds = (int)_netMdnsPoll.Value;
        Settings.NetworkScanEnabled = _chkScanEnabled.Checked;
        Settings.NetworkScanTimeoutMs = (int)_netScanTimeout.Value;
        Settings.NetworkScanConcurrency = (int)_netScanConcurrency.Value;
        Settings.TrayEnabled = _chkTrayEnabled.Checked;
        Settings.MinimizeToTray = _chkMinimizeToTray.Checked;
        Settings.CloseToTray = _chkCloseToTray.Checked;
        Settings.TrayBalloonEnabled = _chkTrayBalloon.Checked;
        Settings.RunAtStartup = _chkRunAtStartup.Checked;

        DialogResult = DialogResult.OK;
        Close();
    }

    private static void AddRow(TableLayoutPanel root, int row, string label, Control input, Control? action)
    {
        var hasLabel = !string.IsNullOrEmpty(label);
        if (hasLabel)
        {
            root.Controls.Add(new Label
            {
                Text = label,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Margin = new Padding(0, 0, 8, 0),
            }, 0, row);
        }

        // 无标签的「最小化到托盘 / 关闭收进托盘」同属勾选项：与其它复选框左对齐跨两列
        if (!hasLabel && action == null && input is FlowLayoutPanel inlineChecks &&
            inlineChecks.Controls.Count > 0 && inlineChecks.Controls[0] is CheckBox)
        {
            inlineChecks.AutoSize = true;
            inlineChecks.Dock = DockStyle.None;
            inlineChecks.Anchor = AnchorStyles.Left;
            inlineChecks.Margin = new Padding(0);
            root.Controls.Add(inlineChecks, 0, row);
            root.SetColumnSpan(inlineChecks, 2);
            return;
        }

        // 无标签的按钮组（如 adb 的「恢复自动探测 / 检测」）对齐输入列
        if (!hasLabel && action == null && input is FlowLayoutPanel)
        {
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 0, 8, 0);
            root.Controls.Add(input, 1, row);
            return;
        }

        // 复选框/分组标题/整行说明：不拉伸，按文字实际宽度显示并横向铺满（无标签时跨两列）
        if (input is CheckBox || (!hasLabel && action == null))
        {
            if (input is CheckBox cb)
            {
                cb.AutoSize = true;
                cb.Dock = DockStyle.None;
                cb.Anchor = AnchorStyles.Left;
                cb.Margin = new Padding(0);
            }
            else
            {
                input.Dock = DockStyle.Fill;
                input.Margin = new Padding(0, 0, 8, 0);
            }
            root.Controls.Add(input, hasLabel ? 1 : 0, row);
            if (!hasLabel) root.SetColumnSpan(input, 2);
            return;
        }

        if (action == null)
        {
            input.Dock = DockStyle.Fill;
            input.Margin = new Padding(0, 0, 8, 0);
            root.Controls.Add(input, 1, row);
            return;
        }

        // 输入 + 按钮 / 说明同行：嵌套 2 列，输入占满剩余宽度，动作列按内容自适应
        var line = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
        };
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        line.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        input.Dock = DockStyle.Fill;
        input.Margin = input is TextBox or NumericUpDown
            ? new Padding(0, 3, 8, 3)
            : new Padding(0, 0, 8, 0);
        line.Controls.Add(input, 0, 0);

        action.Dock = DockStyle.Fill;
        action.Margin = new Padding(0);
        if (action is FlowLayoutPanel)
        {
            // 让嵌套的 AutoSize 列按按钮实际总宽测量，避免被默认宽度裁掉
            action.AutoSize = true;
        }
        line.Controls.Add(action, 1, 0);

        root.Controls.Add(line, 1, row);
    }

    private static Button MakeButton(string text, EventHandler handler)
    {
        var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(72, 26) };
        button.Click += handler;
        return button;
    }

    private static FlowLayoutPanel MakeFlow(params Control[] controls)
    {
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = false,
            Margin = new Padding(0),
        };
        foreach (var control in controls) flow.Controls.Add(control);
        return flow;
    }
}
