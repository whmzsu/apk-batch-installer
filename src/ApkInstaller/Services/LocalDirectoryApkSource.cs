namespace ApkInstaller.Services;

/// <summary>
/// 本地目录 APK 源：扫描目录下的 .apk；默认不递归（与脚本 resolve_apks 一致），
/// 可开启递归扫描所有子目录。
/// </summary>
public sealed class LocalDirectoryApkSource : IApkSource
{
    private readonly string _directory;
    private readonly bool _recursive;

    public LocalDirectoryApkSource(string directory, bool recursive = false)
    {
        _directory = directory;
        _recursive = recursive;
    }

    public string Name => $"本地目录 {_directory}";

    public Task<IReadOnlyList<string>> ListApksAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_directory))
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

        var option = _recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = Directory.EnumerateFiles(_directory, "*", option)
            .Where(p => p.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Task.FromResult<IReadOnlyList<string>>(files);
    }
}
