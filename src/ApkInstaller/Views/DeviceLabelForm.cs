using ApkInstaller.Models;
using ApkInstaller.Services;

namespace ApkInstaller.Views;

/// <summary>
/// 设备别名 / 分组 / 标签编辑对话框。
/// 别名留空即自动显示 adb 读到的型号（ro.product.model），也可点「用型号填充」改成自定义名字；
/// 勾选多台时只批量覆盖分组与标签，别名保留各自的值。
/// </summary>
public sealed class DeviceLabelForm : Form
{
    private readonly DeviceLabelStore _store;
    private readonly IReadOnlyList<DeviceInfo> _devices;
    private readonly IReadOnlyCollection<string> _initialSelection;
    private readonly Func<string, string?>? _hwResolver;

    private readonly ListView _list = new();
    private readonly Label _hint = new();
    private readonly TextBox _aliasBox = new();
    private readonly Button _btnFromModel = new();
    private readonly ComboBox _groupBox = new();
    private readonly TextBox _tagBox = new();
    private readonly Button _btnApply = new();
    private readonly Button _btnClear = new();
    private readonly Button _btnClose = new();
    private ListViewColumnSizer? _sizer;

    public DeviceLabelForm(
        DeviceLabelStore store,
        IReadOnlyList<DeviceInfo> devices,
        IReadOnlyCollection<string>? initialSelection = null,
        Func<string, string?>? hwResolver = null)
    {
        _store = store;
        _devices = devices;
        _initialSelection = initialSelection ?? Array.Empty<string>();
        _hwResolver = hwResolver;

        Text = "设备别名 / 分组 / 标签";
        Width = 840;
        Height = 600;
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        BuildUi();
        _list.SelectedIndexChanged += (_, _) => LoadEditorFromSelection();
        ReloadRows(_initialSelection);
        // 从主界面右键带一台设备进来时，直接高亮它，别名输入框即可用
        if (_initialSelection.Count == 1)
        {
            var serial = _initialSelection.First();
            var item = _list.Items.Cast<ListViewItem>().FirstOrDefault(i =>
                i.Tag is DeviceInfo d && string.Equals(d.Serial, serial, StringComparison.OrdinalIgnoreCase));
            if (item != null) { item.Selected = true; item.Focused = true; }
        }
        LoadEditorFromSelection();
        Shown += (_, _) => _sizer?.Apply();
        Resize += (_, _) => _sizer?.Apply();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 178F));

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.CheckBoxes = true;
        _list.FullRowSelect = true;
        _list.MultiSelect = true;
        _list.ShowItemToolTips = true;
        _list.Columns.Add("显示名（别名 / 型号）", 170);
        _list.Columns.Add("序列号", 170);
        _list.Columns.Add("型号", 110);
        _list.Columns.Add("分组", 110);
        _list.Columns.Add("标签", 160);
        _sizer = new ListViewColumnSizer(_list, new[] { 170, 170, 110, 110, 160 });
        root.Controls.Add(_list, 0, 0);

        _hint.AutoSize = false;
        _hint.Dock = DockStyle.Fill;
        _hint.TextAlign = ContentAlignment.MiddleLeft;
        _hint.ForeColor = Color.DimGray;
        _hint.Text = "勾选设备后编辑；分组与标签为覆盖式，别名仅单台可设（留空自动用型号）";
        root.Controls.Add(_hint, 0, 1);

        var editor = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 4,
            Margin = new Padding(0),
        };
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (var h in new[] { 34F, 34F, 34F, 46F })
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, h));

        AddLabel(editor, 0, "别名:");
        _aliasBox.Dock = DockStyle.Fill;
        _aliasBox.Margin = new Padding(4, 4, 8, 4);
        editor.Controls.Add(_aliasBox, 1, 0);
        _btnFromModel.Text = "用型号填充";
        _btnFromModel.AutoSize = true;
        _btnFromModel.Margin = new Padding(0, 3, 0, 3);
        _btnFromModel.Click += (_, _) => FillAliasFromModel();
        editor.Controls.Add(_btnFromModel, 2, 0);

        AddLabel(editor, 1, "分组:");
        _groupBox.Dock = DockStyle.Fill;
        _groupBox.DropDownStyle = ComboBoxStyle.DropDown;
        _groupBox.Margin = new Padding(4, 4, 8, 4);
        foreach (var g in _store.Groups) _groupBox.Items.Add(g);
        editor.Controls.Add(_groupBox, 1, 1);
        editor.Controls.Add(new Label
        {
            Text = "可填新分组", AutoSize = true, ForeColor = Color.DimGray,
            Anchor = AnchorStyles.Left,
        }, 2, 1);

        AddLabel(editor, 2, "标签:");
        _tagBox.Dock = DockStyle.Fill;
        _tagBox.Margin = new Padding(4, 4, 8, 4);
        editor.Controls.Add(_tagBox, 1, 2);
        editor.Controls.Add(new Label
        {
            Text = "逗号 / 空格 / 顿号分隔", AutoSize = true, ForeColor = Color.DimGray,
            Anchor = AnchorStyles.Left,
        }, 2, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0),
        };
        editor.SetColumnSpan(buttons, 3);
        _btnApply.Text = "应用到勾选 / 选中设备";
        _btnClear.Text = "清除选中设备标注";
        _btnClose.Text = "关闭";
        foreach (var b in new[] { _btnApply, _btnClear, _btnClose })
        {
            b.AutoSize = true;
            b.Margin = new Padding(0, 8, 10, 4);
            buttons.Controls.Add(b);
        }
        _btnApply.Click += (_, _) => ApplyToSelected();
        _btnClear.Click += (_, _) => ClearSelected();
        _btnClose.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        editor.Controls.Add(buttons, 0, 3);
        root.Controls.Add(editor, 0, 2);

        Controls.Add(root);
    }

    private static void AddLabel(TableLayoutPanel panel, int row, string text) =>
        panel.Controls.Add(new Label
        {
            Text = text, AutoSize = true, Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 0, 6, 0),
        }, 0, row);

    private void ReloadRows(IEnumerable<string>? forceChecked = null)
    {
        var checkedSerials = new HashSet<string>(
            forceChecked ?? _list.CheckedItems.Cast<ListViewItem>()
                .Select(i => (i.Tag as DeviceInfo)?.Serial)
                .Where(s => s != null)
                .Select(s => s!),
            StringComparer.OrdinalIgnoreCase);

        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (var d in _devices)
            {
                var label = _store.Resolve(d.Serial, _hwResolver?.Invoke(d.Serial));
                var display = label?.DisplayName(d.Model);
                if (string.IsNullOrEmpty(display)) display = d.Model ?? d.Serial;
                var item = new ListViewItem(display)
                {
                    Tag = d,
                    Checked = checkedSerials.Contains(d.Serial),
                    ToolTipText = $"序列号: {d.Serial}  型号: {d.Model ?? "未知"}",
                };
                item.SubItems.Add(d.Serial);
                item.SubItems.Add(d.Model ?? "");
                item.SubItems.Add(label?.Group ?? "");
                item.SubItems.Add(label is { Tags.Count: > 0 } ? string.Join(", ", label.Tags) : "");
                _list.Items.Add(item);
            }
        }
        finally
        {
            _list.EndUpdate();
        }
    }

    private List<DeviceInfo> Selection()
    {
        var items = _list.CheckedItems.Cast<ListViewItem>().ToList();
        if (items.Count == 0) items = _list.SelectedItems.Cast<ListViewItem>().ToList();
        return items.Select(i => i.Tag as DeviceInfo).Where(d => d != null).Select(d => d!).ToList();
    }

    private void LoadEditorFromSelection()
    {
        var selected = _list.SelectedItems.Cast<ListViewItem>().ToList();
        if (selected.Count == 1 && selected[0].Tag is DeviceInfo d)
        {
            var label = _store.Resolve(d.Serial, _hwResolver?.Invoke(d.Serial));
            _aliasBox.Enabled = true;
            _btnFromModel.Enabled = true;
            _aliasBox.Text = label?.Alias ?? "";
            _groupBox.Text = label?.Group ?? "";
            _tagBox.Text = label is { Tags.Count: > 0 } ? string.Join(", ", label.Tags) : "";
            _hint.Text = $"正在编辑 {d.Serial}；别名留空则自动显示型号「{d.Model ?? "未知"}」";
        }
        else
        {
            _aliasBox.Enabled = false;
            _btnFromModel.Enabled = false;
            _aliasBox.Text = "";
            _groupBox.Text = "";
            _tagBox.Text = "";
            _hint.Text = selected.Count == 0
                ? "勾选设备后编辑；分组与标签为覆盖式，别名仅单台可设（留空自动用型号）"
                : $"已高亮 {selected.Count} 台：仅批量覆盖分组与标签，各自别名保留";
        }
    }

    private void FillAliasFromModel()
    {
        if (_list.SelectedItems.Count != 1 || _list.SelectedItems[0].Tag is not DeviceInfo d) return;
        _aliasBox.Text = string.IsNullOrWhiteSpace(d.Model) ? d.Serial : d.Model!.Trim();
        _aliasBox.Focus();
    }

    private void ApplyToSelected()
    {
        var devices = Selection();
        if (devices.Count == 0)
        {
            MessageBox.Show(this, "请先勾选或选中要编辑的设备。", "设备标注",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var tags = DeviceLabelStore.ParseTags(_tagBox.Text);
        var group = string.IsNullOrWhiteSpace(_groupBox.Text) ? null : _groupBox.Text.Trim();
        var single = devices.Count == 1;
        var alias = single && !string.IsNullOrWhiteSpace(_aliasBox.Text) ? _aliasBox.Text.Trim() : null;

        foreach (var d in devices)
        {
            var hw = _hwResolver?.Invoke(d.Serial);
            var label = _store.Resolve(d.Serial, hw)?.Clone() ??
                        new DeviceLabel { Serial = d.Serial, HwSerial = hw, Model = d.Model };
            label.Serial = d.Serial;
            if (!string.IsNullOrWhiteSpace(hw)) label.HwSerial = hw;
            if (!string.IsNullOrWhiteSpace(d.Model)) label.Model = d.Model;
            if (single) label.Alias = alias;   // 多台批量时不动各自别名
            label.Group = group;
            label.Tags = tags.ToList();
            label.Normalize();

            if (string.IsNullOrWhiteSpace(label.Alias) && string.IsNullOrWhiteSpace(label.Group) && label.Tags.Count == 0)
                _store.Remove(new[] { d.Serial });  // 全空则删掉记录，不留垃圾
            else
                _store.Upsert(label);
        }
        _store.Save();
        ReloadRows();
        _hint.Text = $"已保存 {devices.Count} 台设备的标注（关闭后主界面列表立即更新）";
    }

    private void ClearSelected()
    {
        var devices = Selection();
        if (devices.Count == 0)
        {
            MessageBox.Show(this, "请先勾选或选中要清除标注的设备。", "设备标注",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var answer = MessageBox.Show(this,
            $"确定清除这 {devices.Count} 台设备的别名 / 分组 / 标签吗？（只改本机标注，不影响设备与安装记录）",
            "清除标注确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;

        _store.Remove(devices.Select(d => d.Serial));
        _store.Save();
        ReloadRows();
        LoadEditorFromSelection();
        _hint.Text = $"已清除 {devices.Count} 台设备的标注";
    }
}
