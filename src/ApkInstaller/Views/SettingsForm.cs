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
    private readonly CheckBox _chkForce = new();
    private readonly CheckBox _chkNoVer = new();
    private readonly CheckBox _chkDry = new();
    private readonly CheckBox _chkLaunch = new();
    private readonly TextBox _resolved = new();
    private readonly Button _btnOk = new();
    private readonly Button _btnCancel = new();

    public SettingsForm(AppSettings source)
    {
        Settings = source.Clone();

        Text = "设置";
        Width = 680;
        Height = 620;
        MinimumSize = new Size(600, 520);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildUi();
        LoadValues();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 13,
            Padding = new Padding(12),
            AutoScroll = true,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var i = 0; i < root.RowCount; i++)
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
        root.RowStyles[11].Height = 110F; // 当前解析可能包含长路径，需要足够高度 + 自动换行
        root.RowStyles[12].Height = 44F;

        AddRow(root, 0, "adb.exe 路径:", _adbPath,
            MakeButton("浏览...", (_, _) => BrowseFile(_adbPath, "adb.exe|adb.exe|可执行文件 (*.exe)|*.exe|所有文件|*.*")));
        AddRow(root, 1, "", MakeFlow(
            MakeButton("恢复自动探测", (_, _) => ResetTool(_adbPath)),
            MakeButton("检测", (_, _) => CheckTool("adb"))), null);

        AddRow(root, 2, "aapt.exe 路径:", _aaptPath,
            MakeButton("浏览...", (_, _) => BrowseFile(_aaptPath, "aapt.exe|aapt.exe|可执行文件 (*.exe)|*.exe|所有文件|*.*")));
        AddRow(root, 3, "", MakeFlow(
            MakeButton("恢复自动探测", (_, _) => ResetTool(_aaptPath)),
            MakeButton("检测", (_, _) => CheckTool("aapt"))), null);

        AddRow(root, 4, "历史文件:", _historyPath,
            MakeButton("浏览...", (_, _) => BrowseFile(_historyPath, "CSV 文件|*.csv|所有文件|*.*")));

        _jobs.Minimum = 1;
        _jobs.Maximum = 16;
        AddRow(root, 5, "默认并发数:", _jobs, null);

        AddRow(root, 6, "默认选项", new Panel(), null);
        _chkForce.Text = "强制重装（同版本也装）";
        _chkNoVer.Text = "跳过版本检测（全部重装）";
        _chkDry.Text = "干跑（只预览，不真装）";
        _chkLaunch.Text = "装完自动启动 App";
        AddRow(root, 7, "", _chkForce, null);
        AddRow(root, 8, "", _chkNoVer, null);
        AddRow(root, 9, "", _chkDry, null);
        AddRow(root, 10, "", _chkLaunch, null);

        // 用只读多行 TextBox 而非 Label：Label 在 AutoSize=false 时超长文本会被裁掉，
        // TextBox 支持自动换行，长路径能完整显示。
        _resolved.ReadOnly = true;
        _resolved.Multiline = true;
        _resolved.WordWrap = true;
        _resolved.BorderStyle = BorderStyle.Fixed3D;
        _resolved.BackColor = SystemColors.Control;
        _resolved.ForeColor = Color.DimGray;
        _resolved.ScrollBars = ScrollBars.Vertical;
        AddRow(root, 11, "当前解析:", _resolved, null);

        _btnOk.Text = "确定";
        _btnOk.Width = 88;
        _btnOk.Click += Ok_Click;
        _btnCancel.Text = "取消";
        _btnCancel.Width = 88;
        _btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        var buttonHost = new Panel();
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
        AddRow(root, 12, "", buttonHost, null);

        AcceptButton = _btnOk;
        CancelButton = _btnCancel;
        Controls.Add(root);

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
        _chkForce.Checked = Settings.ForceReinstall;
        _chkNoVer.Checked = Settings.SkipVersionCheck;
        _chkDry.Checked = Settings.DryRun;
        _chkLaunch.Checked = Settings.LaunchAfterInstall;
        UpdateResolved();
    }

    private AppSettings Probe() => new()
    {
        AdbPath = _adbPath.Text.Trim(),
        AaptPath = _aaptPath.Text.Trim(),
        ApkDirectory = Settings.ApkDirectory,
        HistoryFile = _historyPath.Text.Trim(),
        Jobs = (int)_jobs.Value,
    };

    private void UpdateResolved()
    {
        var p = Probe();
        _resolved.Text = $"adb: {p.ResolvedAdbPath}\n" +
                         $"aapt: {p.ResolvedAaptPath}\n" +
                         $"历史: {p.ResolvedHistoryFile}";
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

    private static void ResetTool(TextBox box) => box.Text = "";

    private void CheckTool(string kind)
    {
        var p = Probe();
        var path = kind == "adb" ? p.ResolvedAdbPath : p.ResolvedAaptPath;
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
        Settings.ForceReinstall = _chkForce.Checked;
        Settings.SkipVersionCheck = _chkNoVer.Checked;
        Settings.DryRun = _chkDry.Checked;
        Settings.LaunchAfterInstall = _chkLaunch.Checked;

        DialogResult = DialogResult.OK;
        Close();
    }

    private static void AddRow(TableLayoutPanel root, int row, string label, Control input, Control? action)
    {
        if (!string.IsNullOrEmpty(label))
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

        input.Dock = DockStyle.Fill;
        input.Margin = new Padding(0, 0, 8, 0);
        root.Controls.Add(input, 1, row);

        if (action != null)
        {
            action.Dock = DockStyle.Fill;
            action.Margin = new Padding(0);
            root.Controls.Add(action, 2, row);
        }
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
