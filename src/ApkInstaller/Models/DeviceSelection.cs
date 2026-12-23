namespace ApkInstaller.Models;

/// <summary>
/// 设备列表勾选状态的合并规则（纯数据，便于无 UI 单测）。
/// 用于「刷新设备」重建列表时保留用户此前的勾选，避免一刷新就把手动取消勾选的设备重新全勾上。
/// </summary>
public static class DeviceSelection
{
    /// <summary>
    /// 计算刷新后应勾选的序列号集合。
    /// 首次加载（列表原本为空）时勾选全部在线设备，与旧行为一致；
    /// 后续刷新只保留此前已勾选且当前仍在线可见的设备，新出现的设备默认不勾（避免误装）。
    /// 离线设备在任何情况下都不勾（无法安装）。
    /// </summary>
    public static HashSet<string> RetainChecked(
        IEnumerable<DeviceInfo> visible,
        IReadOnlySet<string> previouslyChecked,
        bool hadItems)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in visible)
        {
            // 离线设备在任何情况下都不勾（无法安装）；首次加载全勾在线，后续刷新只还原此前勾选的在线设备。
            var keep = d.IsOnline && (hadItems ? previouslyChecked.Contains(d.Serial) : true);
            if (keep) result.Add(d.Serial);
        }
        return result;
    }
}
