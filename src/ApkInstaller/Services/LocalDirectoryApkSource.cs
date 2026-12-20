namespace ApkInstaller.Services;

/// <summary>
/// 本地目录 APK 源：扫描目录下的 .apk（不递归，与脚本 resolve_apks 一致）。
/// </summary>
public sealed class LocalDirectoryApkSource : IApkSource
{
    private readonly string _directory;

    public LocalDirectoryApkSource(string directory)
    {
        _directory = directory;
    }

    public string Name => $"本地目录 {_directory}";

    public Task<IReadOnlyList<string>> ListApksAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_directory))
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

        var files = Directory.EnumerateFiles(_directory, "*", SearchOption.TopDirectoryOnly)
            .Where(p => p.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Task.FromResult<IReadOnlyList<string>>(files);
    }
}
