using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// 批量安装调度器：把「设备 × APK」的笛卡尔积并发执行，逐条产出结果并汇总。
/// 移植脚本 install_all 的全部行为：同版本跳过、干跑、强制、回滚、自启、四维统计、失败跳过。
/// </summary>
public sealed class InstallService
{
    private readonly IAdbClient _adb;
    private readonly IApkParser _parser;
    private readonly IApkSource _source;
    private readonly HistoryService _history;

    public InstallService(IAdbClient adb, IApkParser parser, IApkSource source, HistoryService history)
    {
        _adb = adb;
        _parser = parser;
        _source = source;
        _history = history;
    }

    /// <summary>APK 元数据准备完成后触发，参数为每个 APK 的解析结果。</summary>
    public event EventHandler<IReadOnlyList<ApkInfo>>? ApksPrepared;

    /// <summary>
    /// 执行批量安装。progress 用于逐条回传结果（UI 绑定后刷新表格/日志）。
    /// </summary>
    public async Task<InstallSummary> RunAsync(
        IReadOnlyList<DeviceInfo> devices,
        InstallOptions options,
        IProgress<InstallResult>? progress = null,
        CancellationToken ct = default)
    {
        var summary = new InstallSummary();
        var online = devices.Where(d => d.IsOnline).ToList();
        if (online.Count == 0) return summary;

        var paths = await _source.ListApksAsync(ct);
        if (paths.Count == 0) return summary;

        // 预解析 APK 元数据（脚本要求并发前完成）
        var apks = paths.Select(_parser.Parse).ToList();
        ApksPrepared?.Invoke(this, apks);

        var checkVersion = !options.NoVersionCheck && !options.Downgrade;
        summary.VersionCheckEnabled = checkVersion;

        var jobs = Math.Max(1, options.Jobs);
        using var gate = new SemaphoreSlim(jobs, jobs);
        var tasks = new List<Task<InstallResult>>();

        foreach (var device in online)
        {
            foreach (var apk in apks)
            {
                ct.ThrowIfCancellationRequested();
                tasks.Add(Task.Run(async () =>
                {
                    await gate.WaitAsync(ct);
                    try
                    {
                        return await InstallOneAsync(device.Serial, apk, options, checkVersion, ct);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }, ct));
            }
        }

        foreach (var task in tasks)
        {
            InstallResult result;
            try
            {
                result = await task;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result = new InstallResult
                {
                    Serial = "?",
                    ApkName = "?",
                    Status = InstallStatus.Fail,
                    Message = InstallFailureDiagnoser.Enrich($"内部错误: {ex.Message}"),
                };
            }

            summary.Add(result);
            progress?.Report(result);

            if (!options.DryRun && result.Status != InstallStatus.Will)
            {
                var apk = apks.FirstOrDefault(a => a.Name == result.ApkName);
                _history.Append(result, apk);
            }
        }

        return summary;
    }

    private async Task<InstallResult> InstallOneAsync(
        string serial,
        ApkInfo apk,
        InstallOptions options,
        bool checkVersion,
        CancellationToken ct)
    {
        // 回滚：先卸载（会丢数据）
        if (options.Downgrade && !string.IsNullOrEmpty(options.DowngradePackage))
            await _adb.UninstallAsync(serial, options.DowngradePackage!, ct);

        // 同版本跳过（回滚模式不做）
        if (checkVersion && !options.Force && apk.IsParsed)
        {
            var deviceCode = await _adb.GetVersionCodeAsync(serial, apk.PackageName!, ct);
            if (deviceCode == apk.VersionCode)
            {
                return new InstallResult
                {
                    Serial = serial,
                    ApkName = apk.Name,
                    Status = InstallStatus.Skip,
                    Message = $"版本相同 (v{apk.VersionName ?? apk.VersionCode!.Value.ToString()}) 已跳过",
                };
            }
        }

        // 干跑
        if (options.DryRun)
        {
            return new InstallResult
            {
                Serial = serial,
                ApkName = apk.Name,
                Status = InstallStatus.Will,
                Message = $"将安装 (v{apk.VersionName ?? "?"})",
            };
        }

        // 安装
        var (success, output) = await _adb.InstallAsync(serial, apk.Path, ct);
        var message = output;

        if (success && options.LaunchAfterInstall && !string.IsNullOrEmpty(apk.LaunchActivity))
        {
            var act = apk.LaunchActivity!;
            var component = act.StartsWith('.') ? apk.PackageName + act : apk.PackageName + "/" + act;
            try
            {
                await _adb.LaunchAsync(serial, component, ct);
                message += " (已自启)";
            }
            catch (Exception ex)
            {
                message += $" (自启失败: {ex.Message})";
            }
        }

        // 失败：原始 adb 输出 + 诊断说明（原因 / 建议），随结果进日志、统计失败明细与历史 CSV
        if (!success) message = InstallFailureDiagnoser.Enrich(message);

        return new InstallResult
        {
            Serial = serial,
            ApkName = apk.Name,
            Status = success ? InstallStatus.Ok : InstallStatus.Fail,
            Message = message,
        };
    }
}
