using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// APK 来源抽象：回答「从哪里拿到待安装的 APK」。
/// <para>
/// 隔离最易变的部分——当前是本地目录，未来 1.1/2.0 若要支持在线源
/// （HTTP 仓库 / 网盘同步 / 公共镜像），只需新增一个实现，InstallService 不用改。
/// </para>
/// </summary>
public interface IApkSource
{
    /// <summary>来源名称，用于 UI 与日志显示（如「本地目录 apks/」）。</summary>
    string Name { get; }

    /// <summary>枚举当前来源中所有可用的 APK 文件完整路径。</summary>
    Task<IReadOnlyList<string>> ListApksAsync(CancellationToken ct = default);
}

/// <summary>固定路径列表来源：供「只装勾选的 APK」「自动更新目标」等单次任务使用。</summary>
public sealed class ListApkSource : IApkSource
{
    private readonly IReadOnlyList<string> _paths;

    public ListApkSource(IReadOnlyList<string> paths)
    {
        _paths = paths;
    }

    public string Name => "指定 APK 列表";

    public Task<IReadOnlyList<string>> ListApksAsync(CancellationToken ct = default) =>
        Task.FromResult(_paths);
}
