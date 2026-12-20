using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// APK 仓库：用一个独立 JSON 文件维护仓库条目（路径、来源、元数据缓存）。
/// 目录扫描与手动拖拽的条目一视同仁地存放在这里；除「扫描目录」按当前目录同步
/// Directory 来源条目外，增删条目都只做增量操作，不触发全量重扫。
/// </summary>
public sealed class ApkRepository
{
    private readonly string _filePath;
    private readonly List<ApkRepositoryEntry> _entries = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public ApkRepository(string filePath)
    {
        _filePath = filePath;
    }

    public string FilePath => _filePath;
    public IReadOnlyList<ApkRepositoryEntry> Entries => _entries;
    public int Count => _entries.Count;

    /// <summary>加载时的问题说明（文件损坏已备份为 .corrupt），无问题为 null。</summary>
    public string? LoadWarning { get; private set; }

    /// <summary>读取仓库文件：去重、清理文件已不存在的条目、对变化过的文件重解析元数据。</summary>
    public RepositoryLoadResult Load(IApkParser parser)
    {
        _entries.Clear();
        LoadWarning = null;
        if (!File.Exists(_filePath))
            return new RepositoryLoadResult(0, 0, 0, false);

        RepositoryDocument doc;
        try
        {
            doc = JsonSerializer.Deserialize<RepositoryDocument>(File.ReadAllText(_filePath), JsonOptions)
                  ?? new RepositoryDocument();
        }
        catch (Exception ex)
        {
            // 与 network-adb.json 对称：先把损坏文件备份，再按空仓库启动，避免被后续 Save 直接覆盖
            LoadWarning = $"读取 APK 仓库文件失败（已按空仓库启动）：{ex.Message}";
            try { File.Copy(_filePath, _filePath + ".corrupt", overwrite: true); }
            catch { /* 备份失败不影响启动 */ }
            return new RepositoryLoadResult(0, 0, 0, false);
        }
        var source = doc.Entries ?? new List<ApkRepositoryEntry>();
        var originalCount = source.Count;
        var pruned = 0;
        var refreshed = 0;

        foreach (var entry in source)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Path))
            {
                pruned++;
                continue;
            }

            entry.Path = NormalizePath(entry.Path);
            if (!File.Exists(entry.Path))
            {
                pruned++;
                continue;
            }

            if (_entries.Any(e => PathEquals(e.Path, entry.Path)))
                continue;

            if (!IsFresh(entry))
            {
                RefreshEntry(entry, parser);
                refreshed++;
            }
            _entries.Add(entry);
        }

        var changed = pruned > 0 || refreshed > 0 || _entries.Count != originalCount;
        return new RepositoryLoadResult(_entries.Count, pruned, refreshed, changed);
    }

    public void Save()
    {
        var dir = System.IO.Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var doc = new RepositoryDocument { Entries = _entries.ToList() };
        var json = JsonSerializer.Serialize(doc, JsonOptions);
        var temp = _filePath + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, _filePath, overwrite: true);
    }

    /// <summary>添加一个手动/外部 APK；文件不存在或已在仓库中时返回 null。</summary>
    public ApkRepositoryEntry? TryAdd(string path, ApkSourceKind source, IApkParser parser)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string full;
        try { full = NormalizePath(path); }
        catch { return null; }
        if (!IsApk(full) || !File.Exists(full)) return null;
        if (_entries.Any(e => PathEquals(e.Path, full))) return null;

        var entry = CreateEntry(full, source, parser);
        _entries.Add(entry);
        return entry;
    }

    /// <summary>把旧版 appsettings.json 里的 ExtraApkPaths 迁移进仓库，返回新增数量。</summary>
    public int ImportManual(IEnumerable<string> paths, IApkParser parser)
    {
        var added = 0;
        foreach (var raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (TryAdd(raw, ApkSourceKind.Manual, parser) != null) added++;
        }
        return added;
    }

    /// <summary>扫描单个选定目录并同步仓库（多目录用 <see cref="SyncDirectories"/>）。</summary>
    public DirectorySyncResult SyncDirectory(string directory, bool recursive, IApkParser parser) =>
        SyncDirectories(string.IsNullOrWhiteSpace(directory) ? Array.Empty<string>() : new[] { directory }, recursive, parser);

    /// <summary>
    /// 扫描全部选定目录并同步仓库：新增目录里的 APK、刷新变化过的文件；
    /// 只移除 Directory 来源且已不在本次扫描范围内的条目（含已从目录列表移除的旧目录），
    /// Manual 条目不受影响。位于扫描范围内的 Manual 条目转为 Directory 由目录统一管理。
    /// </summary>
    public DirectorySyncResult SyncDirectories(IEnumerable<string> directories, bool recursive, IApkParser parser)
    {
        var existingDirs = new List<string>();
        foreach (var directory in directories ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            string full;
            try { full = System.IO.Path.GetFullPath(directory); }
            catch { continue; }
            if (Directory.Exists(full) && !existingDirs.Contains(full, StringComparer.OrdinalIgnoreCase))
                existingDirs.Add(full);
        }
        if (existingDirs.Count == 0) return new DirectorySyncResult(0, 0, 0);

        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in existingDirs)
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", option))
            {
                if (!IsApk(file)) continue;
                var full = NormalizePath(file);
                if (seen.Add(full)) files.Add(full);
            }
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        var fileSet = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);

        var added = 0;
        var updated = 0;
        var removed = 0;

        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (entry.Source == ApkSourceKind.Directory && !fileSet.Contains(entry.Path))
            {
                _entries.RemoveAt(i);
                removed++;
            }
        }

        foreach (var file in files)
        {
            var existing = _entries.FirstOrDefault(e => PathEquals(e.Path, file));
            if (existing == null)
            {
                _entries.Add(CreateEntry(file, ApkSourceKind.Directory, parser));
                added++;
            }
            else if (!IsFresh(existing))
            {
                RefreshEntry(existing, parser);
                existing.Source = ApkSourceKind.Directory;
                updated++;
            }
            else if (existing.Source != ApkSourceKind.Directory)
            {
                existing.Source = ApkSourceKind.Directory;
                updated++;
            }
        }

        return new DirectorySyncResult(added, updated, removed);
    }

    /// <summary>校验全部条目：移除文件已不存在的条目，重解析变化过的文件。</summary>
    public RepositoryRefreshResult Refresh(IApkParser parser)
    {
        var updated = 0;
        var removed = 0;
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (!File.Exists(entry.Path))
            {
                _entries.RemoveAt(i);
                removed++;
            }
            else if (!IsFresh(entry))
            {
                RefreshEntry(entry, parser);
                updated++;
            }
        }
        return new RepositoryRefreshResult(updated, removed);
    }

    /// <summary>按路径移除仓库条目（不区分来源，不删除文件）。</summary>
    public int Remove(IEnumerable<string> paths)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            try { set.Add(NormalizePath(path)); }
            catch { /* 忽略非法路径 */ }
        }
        if (set.Count == 0) return 0;
        return _entries.RemoveAll(e => set.Contains(e.Path));
    }

    public static string NormalizePath(string path) =>
        System.IO.Path.GetFullPath(path.Trim())
            .TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);

    private static bool IsApk(string path) =>
        path.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);

    private static bool PathEquals(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool IsFresh(ApkRepositoryEntry entry)
    {
        var fi = new FileInfo(entry.Path);
        return fi.Exists
               && fi.Length == entry.SizeBytes
               && fi.LastWriteTimeUtc.Ticks == entry.LastWriteUtcTicks;
    }

    private static ApkRepositoryEntry CreateEntry(string fullPath, ApkSourceKind source, IApkParser parser)
    {
        var entry = new ApkRepositoryEntry { Path = fullPath, Source = source };
        RefreshEntry(entry, parser);
        return entry;
    }

    private static void RefreshEntry(ApkRepositoryEntry entry, IApkParser parser)
    {
        var fi = new FileInfo(entry.Path);
        if (fi.Exists)
        {
            entry.SizeBytes = fi.Length;
            entry.LastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks;
        }
        var info = parser.Parse(entry.Path);
        entry.PackageName = info.PackageName;
        entry.VersionCode = info.VersionCode;
        entry.VersionName = info.VersionName;
        entry.LaunchActivity = info.LaunchActivity;
    }

    /// <summary>仓库文件的 JSON 根结构。</summary>
    public sealed class RepositoryDocument
    {
        public int Version { get; set; } = 1;
        public List<ApkRepositoryEntry> Entries { get; set; } = new();
    }
}
