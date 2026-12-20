using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// 版本落后看板的数据来源：对每台在线设备、每个目标 APK 查询设备上已装 versionCode 并比较。
/// </summary>
public sealed class VersionChecker
{
    private readonly int _maxParallel;

    public VersionChecker(int maxParallel = 4)
    {
        _maxParallel = Math.Max(1, maxParallel);
    }

    public async Task<IReadOnlyList<VersionCheckRow>> CheckAsync(
        IAdbClient adb,
        IReadOnlyList<DeviceInfo> devices,
        IReadOnlyList<ApkInfo> apks,
        CancellationToken ct = default)
    {
        var online = devices.Where(d => d.IsOnline).ToList();
        if (online.Count == 0 || apks.Count == 0) return Array.Empty<VersionCheckRow>();

        using var gate = new SemaphoreSlim(_maxParallel, _maxParallel);
        var tasks = new List<Task<List<VersionCheckRow>>>();
        foreach (var device in online)
        {
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var rows = new List<VersionCheckRow>();
                    foreach (var apk in apks)
                    {
                        ct.ThrowIfCancellationRequested();
                        rows.Add(await CheckOneAsync(adb, device.Serial, apk, ct).ConfigureAwait(false));
                    }
                    return rows;
                }
                finally
                {
                    gate.Release();
                }
            }, ct));
        }

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.SelectMany(r => r).ToList();
    }

    private static async Task<VersionCheckRow> CheckOneAsync(
        IAdbClient adb, string serial, ApkInfo apk, CancellationToken ct)
    {
        if (!apk.IsParsed)
        {
            return new VersionCheckRow
            {
                Serial = serial,
                ApkName = apk.Name,
                PackageName = apk.PackageName ?? apk.Name,
                RepoVersionCode = apk.VersionCode,
                RepoVersionName = apk.VersionName,
                State = VersionState.Unknown,
                Apk = apk,
            };
        }

        try
        {
            var deviceCode = await adb.GetVersionCodeAsync(serial, apk.PackageName!, ct).ConfigureAwait(false);
            var state = deviceCode == null
                ? VersionState.NotInstalled
                : deviceCode.Value < apk.VersionCode!.Value
                    ? VersionState.Outdated
                    : VersionState.UpToDate;
            return new VersionCheckRow
            {
                Serial = serial,
                ApkName = apk.Name,
                PackageName = apk.PackageName!,
                DeviceVersionCode = deviceCode,
                RepoVersionCode = apk.VersionCode,
                RepoVersionName = apk.VersionName,
                State = state,
                Apk = apk,
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new VersionCheckRow
            {
                Serial = serial,
                ApkName = apk.Name,
                PackageName = apk.PackageName!,
                RepoVersionCode = apk.VersionCode,
                RepoVersionName = apk.VersionName,
                State = VersionState.Unknown,
                Apk = apk,
            };
        }
    }
}
