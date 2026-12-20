namespace ApkInstaller.Services;

/// <summary>
/// 监听 APK 目录的文件变动（拷入/覆盖/删除/重命名 .apk），防抖后触发一次 <see cref="Changed"/>。
/// 用于向 APK 目录拷入新版本后自动同步仓库，免去手动点「刷新仓库」。
/// 只做「有变化」的通知，不关心具体变的是哪个文件——由仓库按目录整体同步（增量比对元数据）。
/// </summary>
public sealed class RepositoryWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly System.Threading.Timer _debounce;
    private readonly int _debounceMs;
    private readonly object _sync = new();
    private bool _disposed;

    /// <summary>目录内 APK 有变动且防抖结束（在线程池线程触发）。</summary>
    public event Action? Changed;

    public RepositoryWatcher(IEnumerable<string>? directories, bool recursive, int debounceMs = 1500)
    {
        _debounceMs = Math.Max(50, debounceMs);
        _debounce = new System.Threading.Timer(_ => Fire(), null, Timeout.Infinite, Timeout.Infinite);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in directories ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try { full = Path.GetFullPath(raw.Trim()); }
            catch { continue; }
            if (!seen.Add(full) || !Directory.Exists(full)) continue;

            try
            {
                // Filter = "*"：不过滤扩展名，改名/目录改名/删目录都能收到（是否相关在回调里判断）
                var watcher = new FileSystemWatcher(full)
                {
                    IncludeSubdirectories = recursive,
                    Filter = "*",
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                                   | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                    InternalBufferSize = 64 * 1024,
                };
                watcher.Created += OnFsEvent;
                watcher.Changed += OnFsEvent;
                watcher.Deleted += OnFsEvent;
                watcher.Renamed += OnRenamed;
                watcher.Error += OnError;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch
            {
                // 目录无权限/已被移除：跳过该目录，不影响其余目录
            }
        }
    }

    /// <summary>实际成功监听的目录数。</summary>
    public int WatchedCount => _watchers.Count;

    private void OnFsEvent(object sender, FileSystemEventArgs e)
    {
        // Created/Changed 只关心 .apk（拷入临时文件不触发）；
        // Deleted 不判断扩展名：删掉子目录时里面 APK 不会再逐个报事件，需整体同步一次。
        if (e.ChangeType == WatcherChangeTypes.Deleted || IsApkPath(e.FullPath)) Schedule();
    }

    // 重命名一律同步（.tmp → .apk、目录改名等都可能导致 APK 集合变化）
    private void OnRenamed(object sender, RenamedEventArgs e) => Schedule();

    // 缓冲区溢出等错误：丢事件了，整体同步一次兜底
    private void OnError(object sender, ErrorEventArgs e) => Schedule();

    private static bool IsApkPath(string path) => path.EndsWith(".apk", StringComparison.OrdinalIgnoreCase);

    private void Schedule()
    {
        lock (_sync)
        {
            if (_disposed) return;
            try { _debounce.Change(_debounceMs, Timeout.Infinite); }
            catch (ObjectDisposedException) { /* 正在释放 */ }
        }
    }

    private void Fire()
    {
        lock (_sync)
        {
            if (_disposed) return;
        }
        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
        }
        foreach (var watcher in _watchers)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            catch { /* 已释放 */ }
        }
        _watchers.Clear();
        _debounce.Dispose();
    }
}
