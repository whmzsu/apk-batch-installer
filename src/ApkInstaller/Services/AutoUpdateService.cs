using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// M1.1 自动更新引擎：
/// <list type="bullet">
/// <item>监听模式：轮询 adb，发现新在线设备后等防抖时间（等授权/系统就绪），仍在线则自动检查更新；设备拔掉重插会再次触发。</item>
/// <item>定时窗口：每隔 N 分钟对所有在线（且未隐藏）设备检查一次更新。</item>
/// <item>灰度发布：超过 N 台时先推 N 台，灰度批无失败才继续推送剩余设备，有失败立即拦截。</item>
/// <item>复用 <see cref="InstallService"/>：同版本默认跳过、失败不阻塞其他设备、写历史。</item>
/// </list>
/// 手动安装任务进行中时自动更新会让路（下一轮询再试），两者不会并发抢占设备。
/// </summary>
public sealed class AutoUpdateService : IDisposable
{
    private readonly Func<AutoUpdateContext> _contextProvider;
    private readonly Func<bool> _isManualBusy;
    private readonly Func<DateTime> _clock;
    private readonly TaskCoordinator? _coordinator;
    private readonly Func<bool>? _isNetworkBusy;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly HashSet<string> _knownOnline = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _pendingSince = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _lastStates = new(StringComparer.Ordinal);
    private DateTime? _lastScheduleRun;

    // 运行态快照（P2）：后台线程写、UI 线程读，统一走 _statusLock
    private readonly object _statusLock = new();
    private DateTime? _lastRunAt;
    private AutoUpdateRunResult? _lastResult;
    private bool _pushing;

    private CancellationTokenSource? _cts;
    private Task? _loop;

    public AutoUpdateService(
        Func<AutoUpdateContext> contextProvider,
        Func<bool> isManualBusy,
        Func<DateTime>? clock = null,
        TaskCoordinator? coordinator = null,
        Func<bool>? isNetworkBusy = null)
    {
        _contextProvider = contextProvider;
        _isManualBusy = isManualBusy;
        _clock = clock ?? (() => DateTime.Now);
        // 推送期间登记忙信号，供网络设备重连与界面按钮让路
        _coordinator = coordinator;
        // 网络设备服务正在 connect/disconnect 时，本轮自动更新也让路
        _isNetworkBusy = isNetworkBusy;
    }

    /// <summary>日志消息（可能在后台线程触发）。</summary>
    public event Action<AutoUpdateLogLevel, string>? Log;

    /// <summary>逐条安装结果（可能在后台线程触发）。</summary>
    public event Action<InstallResult>? ResultReported;

    /// <summary>发现新接入的在线设备（防抖等待期间触发，可能在后台线程触发）。</summary>
    public event Action<DeviceInfo>? DeviceDetected;

    /// <summary>
    /// 任一设备状态出现/变化（在线 / 未授权 / 离线）时触发一次，可能在后台线程触发。
    /// 供界面实时显示未授权设备并提示「在手机上点允许」。
    /// </summary>
    public event Action<DeviceInfo>? DeviceStateChanged;

    /// <summary>一轮自动更新推送完成。</summary>
    public event Action<AutoUpdateRunResult>? RunCompleted;

    /// <summary>运行态变化（开始/完成一轮、定时点更新），供界面与托盘刷新状态展示。</summary>
    public event Action? StatusChanged;

    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>按当前配置返回运行态快照（可能在 UI 线程调用）。</summary>
    public AutoUpdateStatus GetStatus(AppSettings settings)
    {
        lock (_statusLock)
        {
            DateTime? next = null;
            if (settings.AutoScheduleEnabled && _lastScheduleRun.HasValue)
                next = _lastScheduleRun.Value +
                       TimeSpan.FromMinutes(Math.Max(1, settings.AutoScheduleMinutes));
            return new AutoUpdateStatus(
                settings.AutoWatchEnabled, settings.AutoScheduleEnabled,
                _lastRunAt, _lastResult, next, _pushing);
        }
    }

    /// <summary>手动/托盘触发一次立即检查（复用同一套推送逻辑），任务忙时返回 null 不排队。</summary>
    public async Task<AutoUpdateRunResult?> RunNowAsync(CancellationToken ct = default)
    {
        if (_isManualBusy() || (_isNetworkBusy?.Invoke() ?? false)) return null;
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false)) return null;
        try
        {
            var ctx = _contextProvider();
            var devices = await ctx.Adb.ListDevicesAsync(ct).ConfigureAwait(false);
            var ignored = new HashSet<string>(ctx.IgnoredSerials, StringComparer.Ordinal);
            var online = devices.Where(d => d.IsOnline && !ignored.Contains(d.Serial)).ToList();
            if (online.Count == 0)
            {
                EmitLog(AutoUpdateLogLevel.Info, "立即检查：当前没有在线设备");
                return null;
            }
            return await RunTargetsAsync(ctx, online, "立即检查更新", ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EmitStatusChanged() => StatusChanged?.Invoke();

    /// <summary>启动后台轮询循环（重复调用无副作用）。是否真正执行由每轮上下文里的开关决定。</summary>
    public void Start()
    {
        if (_loop != null) return;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    /// <summary>停止后台循环。</summary>
    public void Stop()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { /* 已释放 */ }
    }

    public void Dispose()
    {
        Stop();
        // 等 loop 真正退出再释放 gate：否则后台仍可能在使用已释放的信号量
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { /* loop 里已 catch 的取消异常 */ }
        catch (ObjectDisposedException) { }
        _cts?.Dispose();
        _cts = null;
        _loop = null;
        _gate.Dispose();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            AutoUpdateContext? ctx = null;
            try
            {
                ctx = _contextProvider();
                await PollOnceCoreAsync(ctx, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                EmitLog(AutoUpdateLogLevel.Error, "轮询出错: " + ex.Message);
            }

            var delay = ctx?.PollInterval ?? TimeSpan.FromSeconds(3);
            if (delay < TimeSpan.FromMilliseconds(100)) delay = TimeSpan.FromMilliseconds(100);
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>执行一次轮询（循环每秒/每几秒调用；测试可直接按假时钟驱动）。</summary>
    public async Task PollOnceAsync(CancellationToken ct = default)
    {
        var ctx = _contextProvider();
        await PollOnceCoreAsync(ctx, ct).ConfigureAwait(false);
    }

    private async Task PollOnceCoreAsync(AutoUpdateContext ctx, CancellationToken ct)
    {
        var now = _clock();
        if (!ctx.WatchEnabled && !ctx.ScheduleEnabled)
        {
            _knownOnline.Clear();
            _pendingSince.Clear();
            _lastStates.Clear();
            _lastScheduleRun = null;
            return;
        }

        var ignored = new HashSet<string>(ctx.IgnoredSerials, StringComparer.Ordinal);
        var devices = await ctx.Adb.ListDevicesAsync(ct).ConfigureAwait(false);
        var visible = devices.Where(d => !ignored.Contains(d.Serial)).ToList();
        var online = visible.Where(d => d.IsOnline).ToList();
        var onlineSerials = new HashSet<string>(online.Select(d => d.Serial), StringComparer.Ordinal);

        // 设备状态镜像（含未授权/离线）：新增或状态变化时通知界面刷新行与提示
        EmitStateChanges(visible);

        var watchDue = new List<DeviceInfo>();
        if (ctx.WatchEnabled)
        {
            // 掉线的设备从已知集合移除，重插时视为新设备再次触发
            foreach (var gone in _knownOnline.Where(s => !onlineSerials.Contains(s)).ToList())
                _knownOnline.Remove(gone);
            foreach (var gone in _pendingSince.Keys.Where(s => !onlineSerials.Contains(s)).ToList())
                _pendingSince.Remove(gone);

            foreach (var device in online)
            {
                if (!_knownOnline.Add(device.Serial)) continue;
                _pendingSince[device.Serial] = now;
                DeviceDetected?.Invoke(device);
                EmitLog(AutoUpdateLogLevel.Info,
                    $"发现设备 {device.Serial}，等待 {FormatDuration(ctx.Debounce)} 后自动检查更新");
            }

            watchDue = online
                .Where(d => _pendingSince.TryGetValue(d.Serial, out var since) && now - since >= ctx.Debounce)
                .ToList();
        }
        else
        {
            _knownOnline.Clear();
            _pendingSince.Clear();
        }

        var scheduleDue = false;
        if (ctx.ScheduleEnabled)
        {
            _lastScheduleRun ??= now; // 启用后先完整等一个间隔
            if (now - _lastScheduleRun.Value >= ctx.ScheduleInterval) scheduleDue = true;
        }
        else
        {
            _lastScheduleRun = null;
        }

        if (watchDue.Count == 0 && !scheduleDue) return;
        // 手动安装或网络设备连接操作进行中：不消耗 pending / 定时点，下轮再试
        if (_isManualBusy() || (_isNetworkBusy?.Invoke() ?? false)) return;
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false)) return;

        try
        {
            var targets = new List<DeviceInfo>();
            var reasons = new List<string>();
            if (watchDue.Count > 0)
            {
                targets.AddRange(watchDue);
                reasons.Add("插入设备自动更新");
                // 本轮已处理：失败不自动重试（避免死循环），重新插拔会再次触发
                foreach (var device in watchDue) _pendingSince.Remove(device.Serial);
            }

            if (scheduleDue)
            {
                _lastScheduleRun = now;
                EmitStatusChanged();
                foreach (var device in online)
                {
                    if (targets.All(t => !string.Equals(t.Serial, device.Serial, StringComparison.Ordinal)))
                        targets.Add(device);
                }
                reasons.Add($"定时检查（每 {FormatDuration(ctx.ScheduleInterval)}）");
            }

            if (targets.Count == 0)
            {
                EmitLog(AutoUpdateLogLevel.Info, "自动更新：当前没有在线设备");
                return;
            }

            await RunTargetsAsync(ctx, targets, string.Join(" + ", reasons), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 对指定设备执行一次自动更新推送（含灰度分批逻辑）。测试可直接调用。
    /// </summary>
    public async Task<AutoUpdateRunResult> RunTargetsAsync(
        AutoUpdateContext ctx,
        IReadOnlyList<DeviceInfo> targets,
        string reason,
        CancellationToken ct = default)
    {
        // 整个推送期间登记「任务忙」，网络设备后台重连与界面破坏性操作据此让路
        using var busyScope = _coordinator?.Enter();
        using var pushScope = new PushScope(this);

        var apks = ctx.Apks;
        if (apks.Count == 0)
        {
            EmitLog(AutoUpdateLogLevel.Warn, $"{reason}：APK 仓库里没有可自动更新的 APK（需解析出包名和 versionCode）");
            var empty = new AutoUpdateRunResult(0, 0, 0, targets.Count, 0, false, reason);
            MarkCompleted(empty);
            RunCompleted?.Invoke(empty);
            return empty;
        }

        // ctx.Apks 已是仓库元数据缓存里解析好的最新包，直接复用，避免每轮重复跑一遍 aapt
        var source = new ListApkSource(apks.Select(a => a.Path).ToList());
        // 定时巡检每轮都会产生大量「同版本跳过」，写进 CSV 只会无限膨胀且无诊断价值；
        // 成功与失败仍照常记录，手动安装的跳过记录不受影响。
        var installer = new InstallService(ctx.Adb, ctx.Parser, source, ctx.History,
            preParsedApks: apks, recordSkipHistory: false);
        var options = new InstallOptions
        {
            Jobs = Math.Max(1, ctx.Jobs),
            DryRun = ctx.DryRun,
            LaunchAfterInstall = ctx.LaunchAfterInstall,
        };
        var progress = new CallbackProgress<InstallResult>(r => ResultReported?.Invoke(r));

        var canary = Math.Max(0, ctx.CanaryCount);
        EmitLog(AutoUpdateLogLevel.Info,
            $"{reason}：{targets.Count} 台设备 × {apks.Count} 个 APK" +
            (ctx.DryRun ? "（干跑，不真装）" : "") +
            (canary > 0 && targets.Count > canary ? $"，灰度每批先推 {canary} 台" : ""));

        int ok = 0, skip = 0, fail = 0;
        var stoppedAtCanary = false;

        if (canary > 0 && targets.Count > canary)
        {
            var first = targets.Take(canary).ToList();
            var rest = targets.Skip(canary).ToList();
            EmitLog(AutoUpdateLogLevel.Info,
                $"灰度批（{first.Count} 台）：{string.Join(", ", first.Select(d => d.Serial))}");
            var s1 = await installer.RunAsync(first, options, progress, ct).ConfigureAwait(false);
            ok += s1.Ok;
            skip += s1.Skip;
            fail += s1.Fail;

            if (s1.Fail > 0)
            {
                stoppedAtCanary = true;
                EmitLog(AutoUpdateLogLevel.Error,
                    $"灰度批出现 {s1.Fail} 个失败，已停止全量推送（剩余 {rest.Count} 台未推送）");
            }
            else
            {
                EmitLog(AutoUpdateLogLevel.Ok,
                    $"灰度批通过（成功 {s1.Ok} / 跳过 {s1.Skip}），继续推送剩余 {rest.Count} 台");
                var s2 = await installer.RunAsync(rest, options, progress, ct).ConfigureAwait(false);
                ok += s2.Ok;
                skip += s2.Skip;
                fail += s2.Fail;
            }
        }
        else
        {
            var summary = await installer.RunAsync(targets, options, progress, ct).ConfigureAwait(false);
            ok += summary.Ok;
            skip += summary.Skip;
            fail += summary.Fail;
        }

        var result = new AutoUpdateRunResult(ok, skip, fail, targets.Count, apks.Count, stoppedAtCanary, reason);
        MarkCompleted(result);
        EmitLog(fail > 0 ? AutoUpdateLogLevel.Warn : AutoUpdateLogLevel.Ok,
            $"自动更新完成：成功 {ok} / 跳过 {skip} / 失败 {fail}" + (stoppedAtCanary ? "（灰度拦截，已停止全量）" : ""));
        RunCompleted?.Invoke(result);
        return result;
    }

    private void MarkCompleted(AutoUpdateRunResult result)
    {
        lock (_statusLock)
        {
            _lastRunAt = _clock();
            _lastResult = result;
        }
        EmitStatusChanged();
    }

    private void EmitStateChanges(IReadOnlyList<DeviceInfo> visible)
    {
        var current = new HashSet<string>(visible.Select(d => d.Serial), StringComparer.Ordinal);
        foreach (var gone in _lastStates.Keys.Where(s => !current.Contains(s)).ToList())
            _lastStates.Remove(gone);
        foreach (var device in visible)
        {
            if (_lastStates.TryGetValue(device.Serial, out var previous) && previous == device.State) continue;
            _lastStates[device.Serial] = device.State;
            DeviceStateChanged?.Invoke(device);
        }
    }

    private void EmitLog(AutoUpdateLogLevel level, string message) => Log?.Invoke(level, message);

    private static string FormatDuration(TimeSpan span)
    {
        if (span.TotalSeconds < 1) return "0 秒";
        if (span.TotalSeconds < 60) return $"{span.TotalSeconds:0.#} 秒";
        if (span.TotalMinutes < 60) return $"{span.TotalMinutes:0.#} 分钟";
        return $"{span.TotalHours:0.#} 小时";
    }

    /// <summary>用 using 作用域保证异常时「正在推送」标志也会复位。</summary>
    private sealed class PushScope : IDisposable
    {
        private readonly AutoUpdateService _owner;
        public PushScope(AutoUpdateService owner)
        {
            _owner = owner;
            lock (owner._statusLock) { owner._pushing = true; }
            owner.EmitStatusChanged();
        }
        public void Dispose()
        {
            lock (_owner._statusLock) { _owner._pushing = false; }
            _owner.EmitStatusChanged();
        }
    }

    private sealed class CallbackProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;
        public CallbackProgress(Action<T> handler) => _handler = handler;
        public void Report(T value) => _handler(value);
    }
}
