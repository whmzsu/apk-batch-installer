namespace ApkInstaller.Views;

/// <summary>
/// ListView 列宽自适应管理器：
/// - 按各列当前宽度比例填充 ListView 的可用宽度（随面板/窗口缩放自动伸缩）
/// - 用户手动拖动列分隔线后，自动把当前列宽记为新比例基准，后续缩放保持该比例
/// - 只在程序批量设置列宽时屏蔽事件，避免与用户拖动互相触发
/// </summary>
internal sealed class ListViewColumnSizer
{
    private const int MinColumnWidth = 40;
    private readonly ListView _view;
    private readonly List<float> _ratios = new();
    private bool _applying;

    public ListViewColumnSizer(ListView view, int[] initialWidths)
    {
        _view = view;
        for (int i = 0; i < view.Columns.Count; i++)
        {
            int w = i < initialWidths.Length ? initialWidths[i] : view.Columns[i].Width;
            _ratios.Add(Math.Max(MinColumnWidth, w));
        }
        Normalize();
        view.ColumnWidthChanged += OnColumnWidthChanged;
    }

    private void Normalize()
    {
        float total = 0f;
        foreach (var w in _ratios) total += w;
        if (total <= 0) return;
        for (int i = 0; i < _ratios.Count; i++) _ratios[i] /= total;
    }

    private void OnColumnWidthChanged(object? sender, ColumnWidthChangedEventArgs e)
    {
        if (_applying) return;                       // 程序设置列宽引起的，忽略
        if (_view.Columns.Count != _ratios.Count) return;
        // 用户拖动了一列：以当前全部列宽为新比例基准（原生拖动不改变其余列宽）
        for (int i = 0; i < _ratios.Count; i++)
            _ratios[i] = Math.Max(MinColumnWidth, _view.Columns[i].Width);
        Normalize();
    }

    /// <summary>按当前比例把列宽重新分配到 ListView 的可用宽度。</summary>
    public void Apply()
    {
        if (_view.Columns.Count == 0 || _view.ClientSize.Width <= 0) return;
        if (_view.Columns.Count != _ratios.Count) return;

        int available = _view.ClientSize.Width;
        // 可用宽度不足以容纳所有列的最小宽度时，跳过本次分配（避免负宽度）
        if (available < _ratios.Count * MinColumnWidth) return;

        _applying = true;
        try
        {
            int assigned = 0;
            for (int i = 0; i < _ratios.Count; i++)
            {
                int w = i == _ratios.Count - 1
                    ? available - assigned                                  // 末列吸收取整误差
                    : Math.Max(MinColumnWidth, (int)Math.Round(available * _ratios[i]));
                w = Math.Max(MinColumnWidth, w);
                _view.Columns[i].Width = w;
                assigned += w;
            }
        }
        finally
        {
            _applying = false;
        }
    }
}
