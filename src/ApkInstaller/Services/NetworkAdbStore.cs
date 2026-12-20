using System.Text.Json;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// network-adb.json 的读写：保存已接入的网络设备（host / port / 是否自动重连 / 最后在线等）。
/// 写入走临时文件 + 原子替换；文件损坏时备份为 .corrupt 并按空列表启动。
/// </summary>
public sealed class NetworkAdbStore
{
    private sealed class FileModel
    {
        public int Version { get; set; } = 1;
        public List<NetworkAdbTarget> Targets { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly List<NetworkAdbTarget> _targets = new();

    public string FilePath { get; }

    /// <summary>加载时的问题说明（文件损坏已备份、条目无效被忽略等），无问题为 null。</summary>
    public string? LoadWarning { get; private set; }

    public NetworkAdbStore(string filePath)
    {
        FilePath = filePath;
        Load();
    }

    public IReadOnlyList<NetworkAdbTarget> Targets => _targets;

    public void Load()
    {
        _targets.Clear();
        LoadWarning = null;
        if (!File.Exists(FilePath)) return;

        try
        {
            var json = File.ReadAllText(FilePath);
            var model = JsonSerializer.Deserialize<FileModel>(json, JsonOptions) ?? new FileModel();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in model.Targets ?? new List<NetworkAdbTarget>())
            {
                if (t == null) continue;
                var raw = $"{t.Host?.Trim()}:{t.Port}";
                if (!NetworkAdbTarget.TryParseEndpoint(raw, 5555, out var host, out var port, out _)) continue;
                t.Host = host;
                t.Port = port;
                if (!seen.Add(t.Endpoint)) continue;
                _targets.Add(t);
            }
        }
        catch (Exception ex)
        {
            LoadWarning = $"读取网络设备文件失败（已按空列表启动）：{ex.Message}";
            try
            {
                File.Copy(FilePath, FilePath + ".corrupt", overwrite: true);
            }
            catch
            {
                // 备份失败不影响启动
            }
            _targets.Clear();
        }
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(new FileModel { Targets = _targets }, JsonOptions);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, FilePath, overwrite: true);
    }

    public NetworkAdbTarget? Find(string endpoint)
    {
        return _targets.FirstOrDefault(t => string.Equals(t.Endpoint, endpoint?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>按 host+port 新增或更新；已存在时启用并保留原有元数据（除非新值非空）。</summary>
    public (bool Added, NetworkAdbTarget Target) AddOrUpdate(NetworkAdbTarget incoming)
    {
        var raw = $"{incoming.Host?.Trim()}:{incoming.Port}";
        if (!NetworkAdbTarget.TryParseEndpoint(raw, 5555, out var host, out var port, out var error))
            throw new ArgumentException(error);

        var existing = _targets.FirstOrDefault(t =>
            string.Equals(t.Host, host, StringComparison.OrdinalIgnoreCase) && t.Port == port);
        if (existing == null)
        {
            var created = incoming.Clone();
            created.Host = host;
            created.Port = port;
            created.Enabled = incoming.Enabled;
            if (string.IsNullOrWhiteSpace(created.Source)) created.Source = "Manual";
            _targets.Add(created);
            return (true, created);
        }

        existing.Enabled = incoming.Enabled;
        if (!string.IsNullOrWhiteSpace(incoming.Label)) existing.Label = incoming.Label;
        if (!string.IsNullOrWhiteSpace(incoming.HwSerial)) existing.HwSerial = incoming.HwSerial;
        if (!string.IsNullOrWhiteSpace(incoming.Model)) existing.Model = incoming.Model;
        if (!string.IsNullOrWhiteSpace(incoming.Source) && existing.Source != incoming.Source && incoming.Source != "Manual")
            existing.Source = incoming.Source;
        if (incoming.LastSeenUtc != null) existing.LastSeenUtc = incoming.LastSeenUtc;
        return (false, existing);
    }

    public bool Remove(string endpoint)
    {
        var target = Find(endpoint);
        if (target == null) return false;
        _targets.Remove(target);
        return true;
    }
}
