namespace ApkInstaller.Models;

/// <summary>
/// 一台设备的本机标注：自定义别名、分组与标签。
/// 以 adb serial 为主键（网络设备为 ip:port），另存硬件序列号用于端口轮换 / USB↔无线切换后认出同一台设备。
/// </summary>
public sealed class DeviceLabel
{
    /// <summary>adb devices 里的序列号；网络设备为 ip:port。</summary>
    public string Serial { get; set; } = "";

    /// <summary>ro.serialno，可能为空（未授权/无法读取时）。</summary>
    public string? HwSerial { get; set; }

    /// <summary>最近一次读到的 ro.product.model，供离线时兜底显示。</summary>
    public string? Model { get; set; }

    /// <summary>自定义别名；留空时自动用 adb 读到的型号。</summary>
    public string? Alias { get; set; }

    /// <summary>分组名（如「门店 A」），用于按分组批量勾选设备。</summary>
    public string? Group { get; set; }

    /// <summary>自由标签（如「常用」「测试机」）。</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>列表里显示的名字：自定义别名 → 实时型号 → 缓存型号 → 空（由界面回退到序列号）。</summary>
    public string DisplayName(string? liveModel = null)
    {
        if (!string.IsNullOrWhiteSpace(Alias)) return Alias.Trim();
        if (!string.IsNullOrWhiteSpace(liveModel)) return liveModel.Trim();
        if (!string.IsNullOrWhiteSpace(Model)) return Model.Trim();
        return "";
    }

    /// <summary>「分组·标签」列文本。</summary>
    public string GroupAndTagsText()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Group)) parts.Add(Group.Trim());
        var tags = Tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);
        parts.AddRange(tags);
        return string.Join(" · ", parts);
    }

    /// <summary>规范化：去空白、空串转 null、标签去空去重。</summary>
    public void Normalize()
    {
        Serial = Serial?.Trim() ?? "";
        HwSerial = TrimOrNull(HwSerial);
        Model = TrimOrNull(Model);
        Alias = TrimOrNull(Alias);
        Group = TrimOrNull(Group);
        Tags = (Tags ?? new List<string>())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>批量编辑时先复制一份，避免直接改动 store 里的对象。</summary>
    public DeviceLabel Clone() => new()
    {
        Serial = Serial,
        HwSerial = HwSerial,
        Model = Model,
        Alias = Alias,
        Group = Group,
        Tags = Tags.ToList(),
    };

    private static string? TrimOrNull(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
