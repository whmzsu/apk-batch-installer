using ApkInstaller.Models;
using ApkInstaller.Services;

namespace ApkInstaller.Views;

/// <summary>
/// 网络设备管理对话框：手动添加（IP + 端口，支持批量粘贴）、USB 一键转无线、
/// 已保存网络设备的状态/重连/断开/切回 USB/移除。
/// </summary>
public sealed class NetworkAdbForm : Form
{
    private sealed record UsbItem(string Serial)
    {
        public override string ToString() => Serial;
    }

    private readonly NetworkAdbService _service;
    private readonly IAdbClient _adb;
    private readonly Func<bool>? _isBusy;

    private readonly ListView _list = new();
    private readonly TextBox _hostBox = new();
    private readonly NumericUpDown _portBox = new();
    private readonly Button _btnAdd = new();
    private readonly TextBox _batchBox = new();
    private readonly Button _btnBatchAdd = new();
    private readonly ComboBox _usbCombo = new();
    private readonly Button _btnRefreshUsb = new();
    private readonly NumericUpDown _tcpipPort = new();
    private readonly Button _btnBootstrap = new();
    private Button _btnReconnect = new();
    private Button _btnDisconnect = new();
    private Button _btnSwitchUsb = new();
    private Button _btnRemove = new();
    private readonly Label _status = new();
    private readonly Button _btnClose = new();
    private bool _filling;

    /// <param name="isBusy">宿主提供的统一任务忙信号；忙时拒绝会断开/切换设备的操作。</param>
    public NetworkAdbForm(NetworkAdbService service, IAdbClient adb, int defaultTcpipPort, Func<bool>? isBusy = null)
    {
        _service = service;
        _adb = adb;
        _isBusy = isBusy;

        Text = "网络设备（网络 ADB）";
        Width = 820;
        Height = 680;
        MinimumSize = new Size(720, 560);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildUi(defaultTcpipPort);
        _service.Changed += OnServiceChanged;
        Shown += async (_, _) =>
        {
            RefreshTargets();
            await RefreshUsbDevicesAsync();
        };
        FormClosed += (_, _) => _service.Changed -= OnServiceChanged;
    }

    private void BuildUi(int defaultTcpipPort)
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12, 10, 12, 10),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 118F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 98F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));

        root.Controls.Add(BuildManualGroup(defaultTcpipPort), 0, 0);
        root.Controls.Add(BuildUsbGroup(defaultTcpipPort), 0, 1);
        root.Controls.Add(BuildSavedGroup(), 0, 2);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 4, 0, 0),
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _status.Text = "就绪";
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.ForeColor = Color.DimGray;
        _status.AutoEllipsis = true;
        _status.Margin = new Padding(0, 0, 8, 0);
        bottom.Controls.Add(_status, 0, 0);

        _btnClose.Text = "关闭";
        _btnClose.AutoSize = true;
        _btnClose.MinimumSize = new Size(84, 28);
        _btnClose.Margin = new Padding(0);
        _btnClose.Click += (_, _) => Close();
        bottom.Controls.Add(_btnClose, 1, 0);
        CancelButton = _btnClose;

        root.Controls.Add(bottom, 0, 3);
        Controls.Add(root);
    }

    private GroupBox BuildManualGroup(int defaultTcpipPort)
    {
        var group = new GroupBox
        {
            Text = "手动添加设备（IP + 端口）",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 6),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 2,
            Padding = new Padding(8, 4, 8, 6),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116F));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var lblHost = new Label
        {
            Text = "IP 地址:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0),
        };
        grid.Controls.Add(lblHost, 0, 0);

        _hostBox.Dock = DockStyle.Fill;
        _hostBox.Margin = new Padding(0, 4, 10, 4);
        _hostBox.PlaceholderText = "例如 192.168.1.100";
        grid.Controls.Add(_hostBox, 1, 0);

        var lblPort = new Label
        {
            Text = "端口:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0),
        };
        grid.Controls.Add(lblPort, 2, 0);

        _portBox.Minimum = 1;
        _portBox.Maximum = 65535;
        _portBox.Value = Math.Clamp(defaultTcpipPort, 1, 65535);
        _portBox.Dock = DockStyle.Fill;
        _portBox.Margin = new Padding(0, 4, 10, 4);
        grid.Controls.Add(_portBox, 3, 0);

        _btnAdd.Text = "添加设备";
        _btnAdd.Dock = DockStyle.Fill;
        _btnAdd.MinimumSize = new Size(104, 28);
        _btnAdd.Margin = new Padding(0, 2, 0, 2);
        _btnAdd.Click += async (_, _) => await AddSingleAsync();
        grid.Controls.Add(_btnAdd, 4, 0);

        _batchBox.Multiline = true;
        _batchBox.ScrollBars = ScrollBars.Vertical;
        _batchBox.Dock = DockStyle.Fill;
        _batchBox.Margin = new Padding(0, 4, 10, 0);
        _batchBox.PlaceholderText = "批量粘贴：每行一个 ip:port（例如 192.168.1.21:5555），不带端口则用左侧端口";
        grid.Controls.Add(_batchBox, 0, 1);
        grid.SetColumnSpan(_batchBox, 4);

        _btnBatchAdd.Text = "批量添加";
        _btnBatchAdd.Dock = DockStyle.Fill;
        _btnBatchAdd.MinimumSize = new Size(104, 28);
        _btnBatchAdd.Margin = new Padding(0, 4, 0, 0);
        _btnBatchAdd.Click += (_, _) => AddBatch();
        grid.Controls.Add(_btnBatchAdd, 4, 1);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildUsbGroup(int defaultTcpipPort)
    {
        var group = new GroupBox
        {
            Text = "USB 一键转无线",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 6),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 6,
            RowCount = 2,
            Padding = new Padding(8, 4, 8, 6),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130F));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var lblUsb = new Label
        {
            Text = "在线 USB 设备:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0),
        };
        grid.Controls.Add(lblUsb, 0, 0);

        _usbCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _usbCombo.Dock = DockStyle.Fill;
        _usbCombo.Margin = new Padding(0, 4, 8, 4);
        grid.Controls.Add(_usbCombo, 1, 0);

        _btnRefreshUsb.Text = "刷新";
        _btnRefreshUsb.AutoSize = true;
        _btnRefreshUsb.MinimumSize = new Size(64, 28);
        _btnRefreshUsb.Margin = new Padding(0, 2, 10, 2);
        _btnRefreshUsb.Click += async (_, _) => await RefreshUsbDevicesAsync();
        grid.Controls.Add(_btnRefreshUsb, 2, 0);

        var lblPort = new Label
        {
            Text = "端口:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0),
        };
        grid.Controls.Add(lblPort, 3, 0);

        _tcpipPort.Minimum = 1;
        _tcpipPort.Maximum = 65535;
        _tcpipPort.Value = Math.Clamp(defaultTcpipPort, 1, 65535);
        _tcpipPort.Dock = DockStyle.Fill;
        _tcpipPort.Margin = new Padding(0, 4, 10, 4);
        grid.Controls.Add(_tcpipPort, 4, 0);

        _btnBootstrap.Text = "开启网络调试";
        _btnBootstrap.Dock = DockStyle.Fill;
        _btnBootstrap.MinimumSize = new Size(120, 28);
        _btnBootstrap.Margin = new Padding(0, 2, 0, 2);
        _btnBootstrap.Click += async (_, _) => await BootstrapAsync();
        grid.Controls.Add(_btnBootstrap, 5, 0);

        var hint = new Label
        {
            Text = "开启后 USB 会断开，设备保存后自动重连，可拔掉 USB 线；部分设备需在开发者选项允许「USB 调试（安全设置）」。",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.DimGray,
            AutoEllipsis = true,
            Margin = new Padding(0, 2, 0, 0),
        };
        grid.Controls.Add(hint, 0, 1);
        grid.SetColumnSpan(hint, 6);

        group.Controls.Add(grid);
        return group;
    }

    private GroupBox BuildSavedGroup()
    {
        var group = new GroupBox
        {
            Text = "已保存的网络设备（勾选 = 启用自动重连）",
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
        };
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(8, 4, 8, 6),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.CheckBoxes = true;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.ShowItemToolTips = true;
        _list.Margin = new Padding(0, 2, 0, 4);
        _list.Columns.Add("启用", 46);
        _list.Columns.Add("地址（IP:端口）", 155);
        _list.Columns.Add("名称/型号", 120);
        _list.Columns.Add("状态", 170);
        _list.Columns.Add("最后在线", 110);
        _list.ItemChecked += OnItemChecked;
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        grid.Controls.Add(_list, 0, 0);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 4, 0, 0),
        };
        _btnReconnect = MakeActionButton("立即重连", async (_, _) => await ReconnectSelectedAsync());
        _btnDisconnect = MakeActionButton("断开", async (_, _) => await DisconnectSelectedAsync());
        _btnSwitchUsb = MakeActionButton("切回 USB 模式", async (_, _) => await SwitchToUsbSelectedAsync());
        _btnRemove = MakeActionButton("移除", async (_, _) => await RemoveSelectedAsync());
        buttons.Controls.Add(_btnReconnect);
        buttons.Controls.Add(_btnDisconnect);
        buttons.Controls.Add(_btnSwitchUsb);
        buttons.Controls.Add(_btnRemove);
        grid.Controls.Add(buttons, 0, 1);

        group.Controls.Add(grid);
        return group;
    }

    private static Button MakeActionButton(string text, EventHandler handler)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(88, 28),
            Margin = new Padding(0, 0, 8, 0),
        };
        button.Click += handler;
        return button;
    }

    private void UpdateButtons()
    {
        var hasSelection = SelectedTarget() != null;
        _btnReconnect.Enabled = hasSelection;
        _btnDisconnect.Enabled = hasSelection;
        _btnSwitchUsb.Enabled = hasSelection;
        _btnRemove.Enabled = hasSelection;
    }

    /// <summary>安装/自动更新进行中时拦截会切断设备链路的操作，避免批量装到一半被断开。</summary>
    private bool BusyRejected()
    {
        if (_isBusy?.Invoke() != true) return false;
        MessageBox.Show(this,
            "当前有安装或自动更新任务正在进行，为避免中断正在安装的设备，请等任务结束后再操作网络设备。",
            "任务进行中", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return true;
    }

    private NetworkAdbTarget? SelectedTarget()
    {
        return _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as NetworkAdbTarget : null;
    }

    private void SetStatus(string message) => _status.Text = message;

    private void OnServiceChanged()
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed) RefreshTargets();
            }));
        }
        catch (InvalidOperationException) { /* 窗口已关闭或尚未创建句柄 */ }
    }

    private void RefreshTargets()
    {
        var selectedEndpoint = SelectedTarget()?.Endpoint;
        var targets = _service.GetTargets();
        _filling = true;
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (var t in targets)
            {
                var state = _service.GetState(t.Endpoint);
                var name = !string.IsNullOrWhiteSpace(t.Label) ? t.Label! : (t.Model ?? "");
                var item = new ListViewItem("") { Tag = t.Clone(), Checked = t.Enabled };
                item.SubItems.Add(t.Endpoint);
                item.SubItems.Add(name);
                item.SubItems.Add(StatusText(state));
                item.SubItems.Add(t.LastSeenUtc?.ToLocalTime().ToString("MM-dd HH:mm") ?? "—");
                item.ToolTipText = BuildTooltip(t, state);
                item.ForeColor = state.Status switch
                {
                    NetworkTargetStatus.Unauthorized => Color.DarkOrange,
                    NetworkTargetStatus.Backoff => Color.Gray,
                    NetworkTargetStatus.Disabled => Color.Gray,
                    _ => SystemColors.ControlText,
                };
                _list.Items.Add(item);
                if (selectedEndpoint != null &&
                    string.Equals(t.Endpoint, selectedEndpoint, StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                    item.Focused = true;
                }
            }
        }
        finally
        {
            _list.EndUpdate();
            _filling = false;
        }
        UpdateButtons();
    }

    private static string StatusText(NetworkTargetState state) => state.Status switch
    {
        NetworkTargetStatus.Online => "在线",
        NetworkTargetStatus.Connecting => "连接中…",
        NetworkTargetStatus.Backoff => $"等待重试（第 {state.ConsecutiveFailures} 次失败）",
        NetworkTargetStatus.Unauthorized => "未授权",
        NetworkTargetStatus.Disabled => "已停用",
        _ => "未连接",
    };

    private static string BuildTooltip(NetworkAdbTarget t, NetworkTargetState state)
    {
        var lines = new List<string> { $"地址：{t.Endpoint}" };
        if (!string.IsNullOrWhiteSpace(t.HwSerial)) lines.Add($"硬件序列号：{t.HwSerial}");
        if (!string.IsNullOrWhiteSpace(t.Model)) lines.Add($"型号：{t.Model}");
        if (t.LastSeenUtc != null) lines.Add($"最后在线：{t.LastSeenUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        if (!string.IsNullOrWhiteSpace(state.Message)) lines.Add($"状态说明：{state.Message}");
        if (state.NextAttemptUtc != null && state.Status == NetworkTargetStatus.Backoff)
            lines.Add($"下次重试：{state.NextAttemptUtc.Value.ToLocalTime():HH:mm:ss}");
        return string.Join(Environment.NewLine, lines);
    }

    private void OnItemChecked(object? sender, ItemCheckedEventArgs e)
    {
        if (_filling) return;
        if (e.Item.Tag is not NetworkAdbTarget target) return;
        var enabled = e.Item.Checked;
        _service.SetEnabled(target.Endpoint, enabled);
        SetStatus(enabled
            ? $"已启用 {target.Endpoint} 的自动重连（后台将自动连接，或点「立即重连」）"
            : $"已停用 {target.Endpoint} 的自动重连（当前连接不受影响，点「断开」可立即断开）");
    }

    private async Task RefreshUsbDevicesAsync()
    {
        var previous = (_usbCombo.SelectedItem as UsbItem)?.Serial;
        try
        {
            var devices = await _adb.ListDevicesAsync().ConfigureAwait(true);
            var usb = devices
                .Where(d => d.IsOnline && !NetworkAdbTarget.IsNetworkSerial(d.Serial))
                .Select(d => new UsbItem(d.Serial))
                .ToList();
            _usbCombo.BeginUpdate();
            try
            {
                _usbCombo.Items.Clear();
                foreach (var u in usb) _usbCombo.Items.Add(u);
                var idx = usb.FindIndex(u => string.Equals(u.Serial, previous, StringComparison.Ordinal));
                if (idx < 0 && usb.Count > 0) idx = 0;
                if (idx >= 0) _usbCombo.SelectedIndex = idx;
            }
            finally
            {
                _usbCombo.EndUpdate();
            }
        }
        catch (Exception ex)
        {
            SetStatus("刷新 USB 设备失败：" + ex.Message);
        }
    }

    private async Task AddSingleAsync()
    {
        if (BusyRejected()) return;
        var rawHost = _hostBox.Text.Trim();
        if (rawHost.Length == 0)
        {
            SetStatus("请输入 IP 地址（例如 192.168.1.100）");
            _hostBox.Focus();
            return;
        }
        var port = (int)_portBox.Value;
        if (!NetworkAdbTarget.TryParseEndpoint($"{rawHost}:{port}", port, out var host, out var parsedPort, out var error))
        {
            SetStatus("添加失败：" + error);
            MessageBox.Show(this, error, "添加网络设备", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var (added, target) = _service.AddOrUpdateTarget(host, parsedPort, "Manual");
        RefreshTargets();
        SetStatus((added ? "已添加 " : "已存在，已启用 ") + target.Endpoint + "，正在连接…");
        _btnAdd.Enabled = false;
        try
        {
            var result = await _service.ReconnectTargetAsync(target.Endpoint);
            if (result.Success)
            {
                _hostBox.Clear();
                SetStatus($"已添加并连接：{target.Endpoint}");
            }
            else
            {
                SetStatus($"已添加 {target.Endpoint}，暂时未连上：{result.Message}（后台会自动重试）");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"已添加 {target.Endpoint}，连接时出错：{ex.Message}（后台会自动重试）");
        }
        finally
        {
            _btnAdd.Enabled = true;
            RefreshTargets();
        }
    }

    private void AddBatch()
    {
        if (BusyRejected()) return;
        var lines = _batchBox.Text
            .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToList();
        if (lines.Count == 0)
        {
            SetStatus("请先在批量输入框粘贴地址（每行一个 ip:port）");
            _batchBox.Focus();
            return;
        }

        var defaultPort = (int)_portBox.Value;
        var added = 0;
        var errors = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (!NetworkAdbTarget.TryParseEndpoint(line, defaultPort, out var host, out var port, out var error))
            {
                errors.Add($"第 {i + 1} 行「{line}」：{error}");
                continue;
            }
            _service.AddOrUpdateTarget(host, port, "Manual");
            added++;
        }

        if (added > 0)
        {
            _batchBox.Clear();
            SetStatus($"已批量添加 {added} 个网络设备，后台正在连接…");
            // 不阻塞界面：后台触发一次 reconcile（后台循环也会继续重试）
            _ = Task.Run(async () =>
            {
                try { await _service.ReconcileOnceAsync().ConfigureAwait(false); }
                catch { /* 后台循环会继续处理 */ }
            });
        }
        else
        {
            SetStatus("没有添加任何设备，请检查输入的地址");
        }

        RefreshTargets();
        if (errors.Count > 0)
        {
            var preview = string.Join(Environment.NewLine, errors.Take(8));
            if (errors.Count > 8) preview += $"{Environment.NewLine}… 共 {errors.Count} 行有问题";
            MessageBox.Show(this,
                $"已添加 {added} 个，跳过 {errors.Count} 行：{Environment.NewLine}{Environment.NewLine}{preview}",
                "批量添加网络设备", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task BootstrapAsync()
    {
        if (BusyRejected()) return;
        if (_usbCombo.SelectedItem is not UsbItem item)
        {
            SetStatus("请先选择一台在线的 USB 设备（插好 USB 并在设备上允许调试）");
            return;
        }

        var port = (int)_tcpipPort.Value;
        var confirm = MessageBox.Show(this,
            $"开启网络调试会把设备 adbd 切换到 TCP 端口 {port}，之后同一局域网内任何设备都可以无密码连接并控制它。{Environment.NewLine}" +
            $"仅建议在可信局域网内使用。{Environment.NewLine}{Environment.NewLine}确定继续？",
            "开启网络调试", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes) return;

        _btnBootstrap.Enabled = false;
        SetStatus($"正在将 {item.Serial} 切换为网络调试（读取 Wi‑Fi IP → tcpip → connect）…");
        try
        {
            var result = await _service.BootstrapUsbToWirelessAsync(item.Serial, port);
            SetStatus(result.Message.Replace("\n", " "));
            MessageBox.Show(this, result.Message, result.Success ? "已开启网络调试" : "开启网络调试失败",
                MessageBoxButtons.OK, result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            SetStatus("开启网络调试失败：" + ex.Message);
        }
        finally
        {
            _btnBootstrap.Enabled = true;
            RefreshTargets();
            await RefreshUsbDevicesAsync();
        }
    }

    private async Task ReconnectSelectedAsync()
    {
        if (BusyRejected()) return;
        var target = SelectedTarget();
        if (target == null) return;
        _btnReconnect.Enabled = false;
        SetStatus($"正在连接 {target.Endpoint}…");
        try
        {
            var result = await _service.ReconnectTargetAsync(target.Endpoint);
            SetStatus(result.Success ? result.Message : $"连接 {target.Endpoint} 失败：{result.Message}");
        }
        catch (Exception ex)
        {
            SetStatus("连接失败：" + ex.Message);
        }
        finally
        {
            RefreshTargets();
        }
    }

    private async Task DisconnectSelectedAsync()
    {
        if (BusyRejected()) return;
        var target = SelectedTarget();
        if (target == null) return;
        _btnDisconnect.Enabled = false;
        try
        {
            var result = await _service.DisconnectTargetAsync(target.Endpoint);
            SetStatus(result.Message);
        }
        catch (Exception ex)
        {
            SetStatus("断开失败：" + ex.Message);
        }
        finally
        {
            RefreshTargets();
        }
    }

    private async Task SwitchToUsbSelectedAsync()
    {
        if (BusyRejected()) return;
        var target = SelectedTarget();
        if (target == null) return;
        var confirm = MessageBox.Show(this,
            $"将把 {target.Endpoint} 切回 USB 模式，并停用自动重连。{Environment.NewLine}" +
            $"之后需要重新插 USB 并再次「开启网络调试」。{Environment.NewLine}{Environment.NewLine}确定继续？",
            "切回 USB 模式", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes) return;

        _btnSwitchUsb.Enabled = false;
        SetStatus($"正在将 {target.Endpoint} 切回 USB 模式…");
        try
        {
            var result = await _service.SwitchToUsbAsync(target.Endpoint);
            SetStatus(result.Success ? result.Message : $"切回失败：{result.Message}");
        }
        catch (Exception ex)
        {
            SetStatus("切回 USB 模式失败：" + ex.Message);
        }
        finally
        {
            RefreshTargets();
            await RefreshUsbDevicesAsync();
        }
    }

    private async Task RemoveSelectedAsync()
    {
        if (BusyRejected()) return;
        var target = SelectedTarget();
        if (target == null) return;
        var confirm = MessageBox.Show(this,
            $"从列表移除网络设备 {target.Endpoint}？{Environment.NewLine}" +
            $"会断开当前连接并停止自动重连（不影响设备上的 App，也不会卸载任何东西）。",
            "移除网络设备", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes) return;

        _btnRemove.Enabled = false;
        try
        {
            await _service.RemoveTargetAsync(target.Endpoint);
            SetStatus($"已移除 {target.Endpoint}");
        }
        catch (Exception ex)
        {
            SetStatus("移除失败：" + ex.Message);
        }
        finally
        {
            RefreshTargets();
        }
    }
}
