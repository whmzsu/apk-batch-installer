using System.Text.Json;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// device-labels.json 的读写：设备别名 / 分组 / 标签。
/// 写入走临时文件 + 原子替换；文件损坏时备份为 .corrupt 并按空列表启动。
/// 与 network-adb.json 同风格，不引入数据库。
/// </summary>
public sealed class DeviceLabelStore
{
    private sealed class FileModel
    {
        public int Version { get; set; } = 1;
        public List<DeviceLabel> Devices { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly List<DeviceLabel> _devices = new();
    private static readonly char[] TagSeparators = { ',', '，', ';', '；', '、', ' ', '\t' };

    public string FilePath { get; }

    /// <summary>加载时的问题说明（文件损坏已备份、条目无效被忽略等），无问题为 null。</summary>
    public string? LoadWarning { get; private set; }

    /// <summary>数据落盘后触发，界面据此刷新设备行的别名/分组显示。</summary>
    public event Action? Changed;

    public DeviceLabelStore(string filePath)
    {
        FilePath = filePath;
        Load();
    }

    public IReadOnlyList<DeviceLabel> Devices => _devices;

    /// <summary>已有分组名（按名称排序、去重）。</summary>
    public IReadOnlyList<string> Groups => _devices
        .Where(d => !string.IsNullOrWhiteSpace(d.Group))
        .Select(d => d.Group!.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>已有标签（按名称排序、去重）。</summary>
    public IReadOnlyList<string> Tags => _devices
        .SelectMany(d => d.Tags)
        .Where(t => !string.IsNullOrWhiteSpace(t))
        .Select(t => t.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public void Load()
    {
        _devices.Clear();
        LoadWarning = null;
        if (!File.Exists(FilePath)) return;

        try
        {
            var json = File.ReadAllText(FilePath);
            var model = JsonSerializer.Deserialize<FileModel>(json, JsonOptions) ?? new FileModel();
            var seenSerial = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var label in model.Devices ?? new List<DeviceLabel>())
            {
                if (label == null) continue;
                label.Normalize();
                if (label.Serial.Length == 0) continue;
                if (!seenSerial.Add(label.Serial)) continue;
                _devices.Add(label);
            }
        }
        catch (Exception ex)
        {
            LoadWarning = $"读取设备标签文件失败（已按空列表启动）：{ex.Message}";
            try { File.Copy(FilePath, FilePath + ".corrupt", overwrite: true); }
            catch { /* 备份失败不影响启动 */ }
            _devices.Clear();
        }
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(new FileModel { Devices = _devices }, JsonOptions);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, FilePath, overwrite: true);
        Changed?.Invoke();
    }

    /// <summary>按序列号精确查找。</summary>
    public DeviceLabel? Find(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return null;
        return _devices.FirstOrDefault(d =>
            string.Equals(d.Serial, serial.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 查找标注：先按序列号，再按硬件序列号兜底（网络设备端口轮换 / USB↔无线切换后仍能认出）。
    /// 只读，不修改状态。
    /// </summary>
    public DeviceLabel? Resolve(string? serial, string? hwSerial = null)
    {
        var bySerial = Find(serial);
        if (bySerial != null) return bySerial;
        if (string.IsNullOrWhiteSpace(hwSerial)) return null;
        return _devices.FirstOrDefault(d =>
            !string.IsNullOrWhiteSpace(d.HwSerial) &&
            string.Equals(d.HwSerial, hwSerial.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 新增或整体替换一条标注（调用方先 Resolve().Clone() 再改字段）。
    /// 若硬件序列号命中已有条目但序列号不同，会改写其序列号，实现端口/通道变化跟随。
    /// 不自动落盘，由调用方在批量改完后 Save()。
    /// </summary>
    public void Upsert(DeviceLabel label)
    {
        label.Normalize();
        if (label.Serial.Length == 0) throw new ArgumentException("设备序列号不能为空", nameof(label));

        var existing = Find(label.Serial);
        if (existing == null && !string.IsNullOrWhiteSpace(label.HwSerial))
        {
            existing = _devices.FirstOrDefault(d =>
                !string.IsNullOrWhiteSpace(d.HwSerial) &&
                string.Equals(d.HwSerial, label.HwSerial, StringComparison.OrdinalIgnoreCase));
        }
        if (existing == null)
        {
            _devices.Add(label);
            return;
        }

        // 同一台设备换了 adb 通道/端口：保留标注，只改主键
        if (!string.Equals(existing.Serial, label.Serial, StringComparison.OrdinalIgnoreCase))
            existing.Serial = label.Serial;
        existing.HwSerial = label.HwSerial ?? existing.HwSerial;
        existing.Model = label.Model ?? existing.Model;
        existing.Alias = label.Alias;
        existing.Group = label.Group;
        existing.Tags = label.Tags.ToList();
    }

    /// <summary>删除若干设备的全部标注。</summary>
    public void Remove(IEnumerable<string> serials)
    {
        var set = new HashSet<string>(serials.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        if (set.Count == 0) return;
        _devices.RemoveAll(d => set.Contains(d.Serial));
    }

    /// <summary>把逗号/分号/空格/顿号分隔的标签文本拆成去重列表。</summary>
    public static IReadOnlyList<string> ParseTags(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        return text.Split(TagSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
