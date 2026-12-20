using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// 网络 ADB 核心服务：
/// <list type="bullet">
/// <item>保存/管理已接入的网络设备（network-adb.json，经 <see cref="NetworkAdbStore"/>）</item>
/// <item>后台按间隔 reconcile：发现掉线 → 清理 offline 残留 → 自动重连（退避 5s→60s）并记录硬件序列号/型号</item>
/// <item>USB 一键转无线（tcpip + connect）与切回 USB（adb usb）</item>
/// <item>已隐藏/停用设备不重连；安装任务进行中让路</item>
/// </list>
/// </summary>
public sealed class NetworkAdbService : IDisposable
{
    private readonly NetworkAdbStore _store;
    private readonly Func<NetworkAdbContext> _contextProvider;
    private readonly Func<DateTime> _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private readonly Dictionary<string, NetworkTargetState> _states = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private DateTime? _nextMdnsPollUtc;

    public NetworkAdbService(
        string storePath,
        Func<NetworkAdbContext> contextProvider,
        Func<DateTime>? clock = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _store = new NetworkAdbStore(storePath);
        _contextProvider = contextProvider;
        _clock = clock ?? (() => DateTime.UtcNow);
        _delay = delay ?? ((ts, ct) => Task.Delay(ts, ct));
    }

    /// <summary>日志消息（可能在后台线程触发）。</summary>
    public event Action<AutoUpdateLogLevel, string>? Log;

    /// <summary>目标列表或连接状态发生变化（可能在后台线程触发），界面据此刷新。</summary>
    public event Action? Changed;

    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>
    /// 是否正在执行会操作 adb 连接的任务（reconcile / 断开 / 切回 USB 等）。
    /// 自动更新轮询据此让路，避免 connect/disconnect 与安装撞车。
    /// </summary>
    public bool IsOperating => _gate.CurrentCount == 0;

    public string? LoadWarning => _store.LoadWarning;

    public int TargetCount
    {
        get { lock (_sync) return _store.Targets.Count; }
    }

    public IReadOnlyList<NetworkAdbTarget> GetTargets()
    {
        lock (_sync)
        {
            return _store.Targets.Select(t => t.Clone()).ToList();
        }
    }

    public NetworkTargetState GetState(string endpoint)
    {
        lock (_sync)
        {
            if (_states.TryGetValue(endpoint, out var state)) return state;
            var target = _store.Find(endpoint);
            return target == null
                ? new NetworkTargetState(NetworkTargetStatus.Idle)
                : new NetworkTargetState(target.Enabled ? NetworkTargetStatus.Idle : NetworkTargetStatus.Disabled);
        }
    }

    public void Start()
    {
        if (_loop != null) return;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public void Stop()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { /* 已释放 */ }
    }

    public void Dispose()
    {
        Stop();
        // 等 loop 退出，避免释放后后台仍在使用 _gate 或回调 UI
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { /* 取消异常已由 loop 内部处理 */ }
        catch (ObjectDisposedException) { }
        _cts?.Dispose();
        _cts = null;
        _loop = null;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var interval = TimeSpan.FromSeconds(15);
            try
            {
                var ctx = _contextProvider();
                interval = ctx.ReconnectInterval;
                await ReconcileOnceAsync(ct).ConfigureAwait(false);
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
                EmitLog(AutoUpdateLogLevel.Error, "网络设备重连出错: " + ex.Message);
            }

            if (interval < TimeSpan.FromSeconds(3)) interval = TimeSpan.FromSeconds(3);
            try
            {
                await Task.Delay(interval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    // ---------- 目标管理（界面调用） ----------

    public (bool Added, NetworkAdbTarget Target) AddOrUpdateTarget(string host, int port, string source = "Manual", string? label = null)
    {
        bool added;
        NetworkAdbTarget result;
        string? saveError = null;
        lock (_sync)
        {
            var (a, t) = _store.AddOrUpdate(new NetworkAdbTarget
            {
                Host = host,
                Port = port,
                Enabled = true,
                Source = source,
                Label = label,
            });
            added = a;
            result = t.Clone();
            _states[result.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Idle);
            TrySaveLocked(out saveError);
        }
        if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
        EmitLog(AutoUpdateLogLevel.Info, added
            ? $"已添加网络设备：{result.Endpoint}"
            : $"网络设备已在列表中，已重新启用：{result.Endpoint}");
        RaiseChanged();
        return (added, result);
    }

    /// <summary>启用/停用自动重连（隐藏设备时由主界面调用以停用）。</summary>
    public void SetEnabled(string endpoint, bool enabled)
    {
        var found = false;
        string? saveError = null;
        lock (_sync)
        {
            var target = _store.Find(endpoint);
            if (target != null)
            {
                found = true;
                target.Enabled = enabled;
                if (!enabled)
                {
                    _states[target.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Disabled);
                }
                else if (_states.TryGetValue(target.Endpoint, out var st) &&
                         st.Status is NetworkTargetStatus.Disabled or NetworkTargetStatus.Backoff)
                {
                    _states[target.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Idle);
                }
                TrySaveLocked(out saveError);
            }
        }
        if (!found) return;
        if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
        EmitLog(AutoUpdateLogLevel.Info, enabled
            ? $"已启用网络设备自动重连：{endpoint}"
            : $"已停用网络设备自动重连：{endpoint}");
        RaiseChanged();
    }

    /// <summary>恢复被隐藏的设备时，把对应网络目标重新启用（保留原勾选状态与元数据）。</summary>
    public void RestoreHidden(IEnumerable<string> endpoints)
    {
        var set = new HashSet<string>(endpoints, StringComparer.OrdinalIgnoreCase);
        var restored = 0;
        string? saveError = null;
        lock (_sync)
        {
            foreach (var target in _store.Targets)
            {
                if (!set.Contains(target.Endpoint)) continue;
                if (!target.Enabled)
                {
                    target.Enabled = true;
                    restored++;
                }
                if (!_states.TryGetValue(target.Endpoint, out var st) || st.Status == NetworkTargetStatus.Disabled)
                    _states[target.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Idle);
            }
            if (restored > 0) TrySaveLocked(out saveError);
        }
        if (restored == 0) return;
        if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
        EmitLog(AutoUpdateLogLevel.Info, $"已恢复 {restored} 个网络设备的自动重连");
        RaiseChanged();
    }

    /// <summary>立即重连（会同时把该目标设为启用）；等待一次 reconcile 后返回结果。</summary>
    public async Task<AdbCommandResult> ReconnectTargetAsync(string endpoint, CancellationToken ct = default)
    {
        var ep = endpoint.Trim();
        string? saveError = null;
        lock (_sync)
        {
            var target = _store.Find(ep);
            if (target == null) return new AdbCommandResult(false, "未找到该网络设备");
            ep = target.Endpoint;
            target.Enabled = true;
            _states[ep] = new NetworkTargetState(NetworkTargetStatus.Idle);
            TrySaveLocked(out saveError);
        }
        if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
        RaiseChanged();

        await ReconcileOnceAsync(ct).ConfigureAwait(false);
        var state = GetState(ep);
        if (state.Status == NetworkTargetStatus.Online)
            return new AdbCommandResult(true, $"已连接 {ep}");
        return new AdbCommandResult(false, state.Message ?? state.Status switch
        {
            NetworkTargetStatus.Disabled => "设备已停用自动重连",
            NetworkTargetStatus.Idle => "当前有安装任务正在进行，请稍后再试",
            _ => "无法连接",
        });
    }

    /// <summary>断开网络连接并停用自动重连（设备仍保留在列表，可随时重新启用/重连）。</summary>
    public async Task<AdbCommandResult> DisconnectTargetAsync(string endpoint, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ep = endpoint.Trim();
            var ctx = _contextProvider();
            if (ctx.IsBusy)
                return new AdbCommandResult(false, "当前有安装/自动更新任务正在进行，请稍后再试");
            try { await ctx.NetworkAdb.DisconnectAsync(ep, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { /* 断开失败不阻塞状态更新 */ }

            var found = false;
            string? saveError = null;
            lock (_sync)
            {
                var target = _store.Find(ep);
                if (target != null)
                {
                    found = true;
                    ep = target.Endpoint;
                    target.Enabled = false;
                    _states[ep] = new NetworkTargetState(NetworkTargetStatus.Disabled);
                    TrySaveLocked(out saveError);
                }
            }
            if (!found) return new AdbCommandResult(false, "未找到该网络设备");
            if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
            EmitLog(AutoUpdateLogLevel.Info, $"已断开网络设备：{ep}，并停用自动重连");
            RaiseChanged();
            return new AdbCommandResult(true, $"已断开 {ep}（自动重连已停用）");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>移除已保存的网络设备（先断开连接、停止自动重连）。</summary>
    public async Task RemoveTargetAsync(string endpoint, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            NetworkAdbTarget? target;
            lock (_sync) target = _store.Find(endpoint.Trim())?.Clone();
            if (target == null) return;

            var ctx = _contextProvider();
            if (ctx.IsBusy)
            {
                EmitLog(AutoUpdateLogLevel.Warn, "当前有安装/自动更新任务正在进行，已取消移除网络设备操作");
                return;
            }
            try { await ctx.NetworkAdb.DisconnectAsync(target.Endpoint, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { /* 忽略 */ }

            string? saveError = null;
            lock (_sync)
            {
                _store.Remove(target.Endpoint);
                _states.Remove(target.Endpoint);
                TrySaveLocked(out saveError);
            }
            if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
            EmitLog(AutoUpdateLogLevel.Info, $"已移除网络设备：{target.Endpoint}（已断开连接并停止自动重连）");
            RaiseChanged();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>把网络设备切回 USB 模式（adb usb），并停用自动重连（需重新用 USB 开启网络调试）。</summary>
    public async Task<AdbCommandResult> SwitchToUsbAsync(string endpoint, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            NetworkAdbTarget? target;
            lock (_sync) target = _store.Find(endpoint.Trim())?.Clone();
            if (target == null) return new AdbCommandResult(false, "未找到该网络设备");

            var ctx = _contextProvider();
            if (ctx.IsBusy)
                return new AdbCommandResult(false, "当前有安装/自动更新任务正在进行，请稍后再试");
            AdbCommandResult result;
            try
            {
                result = await ctx.NetworkAdb.UsbAsync(target.Endpoint, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                result = new AdbCommandResult(false, ex.Message);
            }
            if (!result.Success)
                return new AdbCommandResult(false, $"切回 USB 模式失败：{result.Message}");

            try { await ctx.NetworkAdb.DisconnectAsync(target.Endpoint, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { /* 忽略 */ }

            string? saveError = null;
            lock (_sync)
            {
                var stored = _store.Find(target.Endpoint);
                if (stored != null)
                {
                    stored.Enabled = false;
                    _states[stored.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Disabled, 0, null, "已切回 USB 模式");
                    TrySaveLocked(out saveError);
                }
            }
            if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
            EmitLog(AutoUpdateLogLevel.Info, $"已将 {target.Endpoint} 切回 USB 模式（需重新用 USB 开启网络调试）");
            RaiseChanged();
            return new AdbCommandResult(true, "已切回 USB 模式");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// USB 一键转无线：读取 Wi‑Fi IP → adb tcpip → adb connect（重试 3 次）→ 保存目标。
    /// 成功后返回 endpoint，并提示可以拔掉 USB 线。
    /// </summary>
    public async Task<NetworkBootstrapResult> BootstrapUsbToWirelessAsync(string usbSerial, int port, CancellationToken ct = default)
    {
        if (port < 1 || port > 65535) return new NetworkBootstrapResult(false, "端口无效（应为 1–65535）");

        var ctx = _contextProvider();
        if (ctx.IsBusy) return new NetworkBootstrapResult(false, "当前有安装/卸载任务正在进行，请稍后再试");

        string? ip;
        try { ip = await ctx.NetworkAdb.GetWifiIpAsync(usbSerial, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch { ip = null; }
        if (string.IsNullOrWhiteSpace(ip))
            return new NetworkBootstrapResult(false, "未获取到设备的 Wi‑Fi IP：请确认设备已连接 Wi‑Fi（与电脑在同一局域网），而不是仅用 USB 共享网络");

        string? hwSerial = null;
        try { hwSerial = await ctx.NetworkAdb.GetHardwareSerialAsync(usbSerial, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch { /* 读不到硬件序列号不影响转无线 */ }

        AdbCommandResult tcp;
        try { tcp = await ctx.NetworkAdb.TcpipAsync(usbSerial, port, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { tcp = new AdbCommandResult(false, ex.Message); }
        if (!tcp.Success)
            return new NetworkBootstrapResult(false, $"开启网络调试失败：{tcp.Message}（部分设备需在开发者选项里允许「USB 调试（安全设置）」）");

        // adbd 重启需要一点时间（USB 序列号会暂时从 adb devices 消失）
        await _delay(TimeSpan.FromMilliseconds(800), ct).ConfigureAwait(false);

        var endpoint = $"{ip.Trim()}:{port}";
        if (!NetworkAdbTarget.TryParseEndpoint(endpoint, port, out var host, out var parsedPort, out var error))
            return new NetworkBootstrapResult(false, $"读取到的 Wi‑Fi IP 无效：{error}");
        endpoint = $"{host}:{parsedPort}";

        AdbCommandResult last = new(false, "未尝试连接");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try { last = await ctx.NetworkAdb.ConnectAsync(endpoint, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { last = new AdbCommandResult(false, ex.Message); }
            if (last.Success) break;
            if (attempt < 2) await _delay(TimeSpan.FromMilliseconds(800), ct).ConfigureAwait(false);
        }
        if (!last.Success)
            return new NetworkBootstrapResult(false,
                $"设备已切到 TCP 模式，但连接 {endpoint} 失败：{last.Message}（请确认电脑与设备在同一局域网，路由器未开启 AP 隔离/访客网络）");

        string? saveError = null;
        lock (_sync)
        {
            var (_, target) = _store.AddOrUpdate(new NetworkAdbTarget
            {
                Host = host,
                Port = parsedPort,
                Enabled = true,
                Source = "UsbBootstrap",
                HwSerial = hwSerial,
            });
            _states[target.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Online);
            TrySaveLocked(out saveError);
        }
        if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
        EmitLog(AutoUpdateLogLevel.Ok, $"USB 设备 {usbSerial} 已转为网络调试：{endpoint}，现在可以拔掉 USB 线");
        RaiseChanged();
        return new NetworkBootstrapResult(true, $"已开启网络调试：{endpoint}\n现在可以拔掉 USB 线，设备会自动重连并出现在设备列表里。", endpoint);
    }

    // ---------- N2：Android 11+ 无线调试配对与 mDNS ----------

    /// <summary>列出 adb 当前发现的 mDNS 服务（供界面刷新列表；失败降级为空列表）。</summary>
    public async Task<IReadOnlyList<MdnsService>> DiscoverMdnsAsync(CancellationToken ct = default)
    {
        var ctx = _contextProvider();
        try { return await ctx.NetworkAdb.ListMdnsServicesAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch { return Array.Empty<MdnsService>(); }
    }

    /// <summary>
    /// Android 11+ 无线调试配对：adb pair → 通过 mDNS 找对应的 connect 服务 → adb connect → 保存目标。
    /// 设备屏幕「使用配对码配对设备」给出配对 ip:端口 与 6 位码；连接端口与配对端口不同且随机。
    /// </summary>
    public async Task<NetworkPairResult> PairAsync(string pairEndpoint, string code, CancellationToken ct = default)
    {
        if (!NetworkAdbTarget.TryParseEndpoint(pairEndpoint, 5555, out var host, out var pairPort, out var error))
            return new NetworkPairResult(false, $"配对地址无效：{error}（应填设备屏幕上的 ip:配对端口）");
        var ep = $"{host}:{pairPort}";
        var pin = (code ?? "").Trim();
        if (pin.Length != 6 || !pin.All(char.IsDigit))
            return new NetworkPairResult(false, "配对码应为设备屏幕上显示的 6 位数字");

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ctx = _contextProvider();
            if (ctx.IsBusy)
                return new NetworkPairResult(false, "当前有安装/自动更新任务正在进行，请稍后再试");

            AdbCommandResult paired;
            try { paired = await ctx.NetworkAdb.PairAsync(ep, pin, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { paired = new AdbCommandResult(false, ex.Message); }
            if (!paired.Success)
                return new NetworkPairResult(false,
                    $"配对失败：{paired.Message}（配对码约 10 分钟内有效，过期请在设备上重新点「使用配对码配对设备」）");

            IReadOnlyList<MdnsService> services;
            try { services = await ctx.NetworkAdb.ListMdnsServicesAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { services = Array.Empty<MdnsService>(); }

            var pairing = services.FirstOrDefault(s => s.IsPairing &&
                string.Equals(s.Endpoint, ep, StringComparison.OrdinalIgnoreCase));
            var connect = services.FirstOrDefault(s => s.IsConnect &&
                    string.Equals(s.Host, host, StringComparison.OrdinalIgnoreCase) &&
                    (pairing == null || string.IsNullOrWhiteSpace(pairing.InstanceName) ||
                     string.Equals(s.InstanceName, pairing.InstanceName, StringComparison.OrdinalIgnoreCase)))
                ?? services.FirstOrDefault(s => s.IsConnect &&
                    string.Equals(s.Host, host, StringComparison.OrdinalIgnoreCase));

            if (connect == null)
            {
                EmitLog(AutoUpdateLogLevel.Ok, $"配对成功：{ep}（mDNS 暂未发现连接服务）");
                return new NetworkPairResult(true,
                    "配对成功，但未能通过 mDNS 自动发现连接端口。\n" +
                    "请在设备「无线调试」页面查看 IP 和端口，用「手动添加」填入；或点「刷新 mDNS 服务」后选连接服务。" +
                    "\n（Windows 防火墙拦截 mDNS / 旧版 adb 都可能造成此情况）");
            }

            if (!NetworkAdbTarget.TryParseEndpoint(connect.Endpoint, 5555, out var connectHost, out var connectPort, out _))
                return new NetworkPairResult(false, $"配对成功，但 mDNS 给出的连接地址无效：{connect.Endpoint}");

            var result = await TryConnectAndSaveAsync(ctx, connectHost, connectPort, "Pair",
                string.IsNullOrWhiteSpace(connect.InstanceName) ? null : connect.InstanceName, ct).ConfigureAwait(false);
            return result.Success
                ? new NetworkPairResult(true, $"配对并连接成功：{connectHost}:{connectPort}\n已保存为无线设备，端口变化会由 mDNS 自动跟随。", $"{connectHost}:{connectPort}")
                : new NetworkPairResult(false, $"配对成功，但 {result.Message}（可在「mDNS 服务」里重试连接）");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>一键连接 mDNS 发现的全部 connect 服务并保存为目标。</summary>
    public async Task<NetworkMdnsResult> ConnectMdnsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ctx = _contextProvider();
            if (ctx.IsBusy)
                return new NetworkMdnsResult(false, "当前有安装/自动更新任务正在进行，请稍后再试", Array.Empty<string>(), 0);

            IReadOnlyList<MdnsService> services;
            try { services = await ctx.NetworkAdb.ListMdnsServicesAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return new NetworkMdnsResult(false, "读取 mDNS 服务失败：" + ex.Message, Array.Empty<string>(), 0);
            }
            var connects = services.Where(s => s.IsConnect).ToList();
            if (connects.Count == 0)
                return new NetworkMdnsResult(true,
                    "未发现 _adb-tls-connect._tcp 服务：请确认设备已开启「开发者选项 → 无线调试」，且 Windows 防火墙未拦截 mDNS",
                    Array.Empty<string>(), 0);

            var connected = new List<string>();
            foreach (var svc in connects)
            {
                if (!NetworkAdbTarget.TryParseEndpoint(svc.Endpoint, 5555, out var host, out var port, out _)) continue;
                var r = await TryConnectAndSaveAsync(ctx, host, port, "Mdns",
                    string.IsNullOrWhiteSpace(svc.InstanceName) ? null : svc.InstanceName, ct).ConfigureAwait(false);
                if (r.Success) connected.Add($"{host}:{port}");
            }
            return new NetworkMdnsResult(true,
                $"发现 {connects.Count} 个无线调试服务，已连接 {connected.Count} 个", connected, 0);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>连接界面选中的单条 mDNS 服务。</summary>
    public async Task<AdbCommandResult> ConnectMdnsServiceAsync(MdnsService service, CancellationToken ct = default)
    {
        if (!NetworkAdbTarget.TryParseEndpoint(service?.Endpoint, 5555, out var host, out var port, out var error))
            return new AdbCommandResult(false, $"服务地址无效：{error}");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ctx = _contextProvider();
            if (ctx.IsBusy) return new AdbCommandResult(false, "当前有安装/自动更新任务正在进行，请稍后再试");
            return await TryConnectAndSaveAsync(ctx, host, port, "Mdns",
                string.IsNullOrWhiteSpace(service!.InstanceName) ? null : service.InstanceName, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 后台 mDNS 轮询：自动连接新发现的 connect 服务；同 IP 的 Pair/Mdns 目标端口变化时改写端口
    /// （Android 11+ 每次开关无线调试、重启设备端口都会变），实现端口轮换自动跟随。
    /// </summary>
    private async Task RefreshFromMdnsAsync(NetworkAdbContext ctx, CancellationToken ct)
    {
        IReadOnlyList<MdnsService> services;
        try { services = await ctx.NetworkAdb.ListMdnsServicesAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch { return; }

        var connects = services.Where(s => s.IsConnect).ToList();
        if (connects.Count == 0) return;

        var notes = new List<(AutoUpdateLogLevel Level, string Message)>();
        var stale = new List<string>();
        var changed = false;
        foreach (var svc in connects)
        {
            if (!NetworkAdbTarget.TryParseEndpoint(svc.Endpoint, 5555, out var host, out var port, out _)) continue;
            var ep = $"{host}:{port}";
            lock (_sync)
            {
                if (_store.Find(ep) != null) continue; // 已保存，reconcile 本轮会连接

                // 同一 IP 视为同一台设备：优先跟随 Pair/Mdns 来源的旧目标，其次任意不在线的目标，
                // 避免「USB 转无线」与「无线调试」同时存在时留下两条重复记录；在线的目标不动。
                var sameHost = _store.Targets.Where(t =>
                    string.Equals(t.Host, host, StringComparison.OrdinalIgnoreCase)).ToList();
                bool IsOnline(string endpoint) =>
                    _states.TryGetValue(endpoint, out var s) && s.Status == NetworkTargetStatus.Online;
                var rotating = sameHost.FirstOrDefault(t =>
                        (t.Source == "Pair" || t.Source == "Mdns") && !IsOnline(t.Endpoint))
                    ?? sameHost.FirstOrDefault(t => !IsOnline(t.Endpoint));
                if (rotating != null)
                {
                    var oldEp = rotating.Endpoint;
                    rotating.Port = port;
                    rotating.Source = "Mdns";
                    _states.Remove(oldEp);
                    _states[rotating.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Idle);
                    stale.Add(oldEp);
                    TrySaveLocked(out var saveError);
                    if (saveError != null) notes.Add((AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError));
                    notes.Add((AutoUpdateLogLevel.Info, $"mDNS 检测到无线调试端口变化：{oldEp} → {rotating.Endpoint}"));
                    changed = true;
                    continue;
                }

                var (_, target) = _store.AddOrUpdate(new NetworkAdbTarget
                {
                    Host = host,
                    Port = port,
                    Enabled = true,
                    Source = "Mdns",
                    Label = string.IsNullOrWhiteSpace(svc.InstanceName) ? null : svc.InstanceName,
                });
                _states[target.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Idle);
                TrySaveLocked(out var addError);
                if (addError != null) notes.Add((AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + addError));
                notes.Add((AutoUpdateLogLevel.Ok, $"mDNS 发现无线调试设备：{target.Endpoint}，将自动连接"));
                changed = true;
            }
        }

        foreach (var old in stale)
        {
            try { await ctx.NetworkAdb.DisconnectAsync(old, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { /* 旧端口条目清理失败不阻塞本轮 */ }
        }
        foreach (var note in notes) EmitLog(note.Level, note.Message);
        if (changed) RaiseChanged();
    }

    // ---------- N3：局域网扫描批量发现 ----------

    /// <summary>
    /// 探测本机活动网卡所在 /24 的指定端口（默认 5555），只返回端口开放的地址，不改任何状态。
    /// 需先在设置里开启「允许局域网扫描」。
    /// </summary>
    public async Task<NetworkScanResult> ProbeLanAsync(
        CancellationToken ct = default,
        IProgress<LanScanProgress>? progress = null,
        IReadOnlyList<LanSubnet>? subnets = null,
        Func<string, int, int, CancellationToken, Task<bool>>? probe = null)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ctx = _contextProvider();
            if (!ctx.ScanEnabled)
                return new NetworkScanResult(false,
                    "局域网扫描未启用：请在「设置 → 网络 ADB」勾选「允许局域网扫描」后重试",
                    Array.Empty<string>(), 0, 0);
            if (ctx.IsBusy)
                return new NetworkScanResult(false, "当前有安装/自动更新任务正在进行，请稍后再试",
                    Array.Empty<string>(), 0, 0);

            subnets ??= LanScanner.GetLocalSubnets();
            if (subnets.Count == 0)
                return new NetworkScanResult(false, "未找到活动的 IPv4 网卡（请确认电脑已连上局域网）",
                    Array.Empty<string>(), 0, 0);
            var hosts = LanScanner.EnumerateHosts(subnets, ctx.ScanMaxHosts);
            var open = await LanScanner.ScanAsync(hosts, ctx.ScanPort, ctx.ScanTimeoutMs,
                ctx.ScanConcurrency, ct, progress, probe).ConfigureAwait(false);
            var endpoints = open.Select(ip => $"{ip}:{ctx.ScanPort}").ToList();
            var segmentText = string.Join("、", subnets.Select(s => s.Display));
            return new NetworkScanResult(true,
                $"已探测 {hosts.Count} 个地址（网段 {segmentText}），发现 {endpoints.Count} 个开放 {ctx.ScanPort} 端口",
                endpoints, hosts.Count, endpoints.Count);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>对探测到的地址逐个 adb connect，成功的写入目标列表（Source=Scan）。</summary>
    public async Task<NetworkScanAddResult> AddScannedTargetsAsync(
        IEnumerable<string> endpoints, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ctx = _contextProvider();
            if (!ctx.ScanEnabled)
                return new NetworkScanAddResult(false, "局域网扫描未启用", Array.Empty<string>(), Array.Empty<string>());
            if (ctx.IsBusy)
                return new NetworkScanAddResult(false, "当前有安装/自动更新任务正在进行，请稍后再试",
                    Array.Empty<string>(), Array.Empty<string>());

            var added = new List<string>();
            var failed = new List<string>();
            foreach (var raw in endpoints)
            {
                if (!NetworkAdbTarget.TryParseEndpoint(raw, ctx.ScanPort, out var host, out var port, out var error))
                {
                    failed.Add($"{raw}：{error}");
                    continue;
                }
                var r = await TryConnectAndSaveAsync(ctx, host, port, "Scan", null, ct).ConfigureAwait(false);
                if (r.Success) added.Add($"{host}:{port}");
                else failed.Add(r.Message);
            }
            return new NetworkScanAddResult(true,
                $"已连接并添加 {added.Count} 个网络设备，失败 {failed.Count} 个", added, failed);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>连接一个地址并保存为网络目标（调用方需已持有 _gate）。</summary>
    private async Task<AdbCommandResult> TryConnectAndSaveAsync(
        NetworkAdbContext ctx, string host, int port, string source, string? label, CancellationToken ct)
    {
        var ep = $"{host}:{port}";
        AdbCommandResult result;
        try { result = await ctx.NetworkAdb.ConnectAsync(ep, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { result = new AdbCommandResult(false, ex.Message); }
        if (!result.Success)
            return new AdbCommandResult(false, $"连接 {ep} 失败：{result.Message}");

        string? saveError = null;
        lock (_sync)
        {
            var (_, target) = _store.AddOrUpdate(new NetworkAdbTarget
            {
                Host = host,
                Port = port,
                Enabled = true,
                Source = source,
                Label = label,
            });
            _states[target.Endpoint] = new NetworkTargetState(NetworkTargetStatus.Online);
            TrySaveLocked(out saveError);
        }
        if (saveError != null) EmitLog(AutoUpdateLogLevel.Error, "保存网络设备列表失败: " + saveError);
        EmitLog(AutoUpdateLogLevel.Ok, $"已连接并保存无线设备：{ep}（来源 {source}）");
        RaiseChanged();
        return new AdbCommandResult(true, $"已连接 {ep}");
    }

    // ---------- 后台 reconcile ----------

    /// <summary>执行一次 reconcile（后台循环调用；测试可直接驱动）。</summary>
    public async Task ReconcileOnceAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ctx = _contextProvider();

            // N2：按独立间隔轮询 mDNS，先让端口轮换 / 新设备并入列表，本轮 reconcile 就能直接连接
            if (ctx.MdnsAutoConnect)
            {
                var nowForMdns = _clock();
                DateTime? next;
                lock (_sync) next = _nextMdnsPollUtc;
                if (next == null || nowForMdns >= next.Value)
                {
                    lock (_sync) _nextMdnsPollUtc = nowForMdns.Add(ctx.MdnsPollInterval);
                    await RefreshFromMdnsAsync(ctx, ct).ConfigureAwait(false);
                }
            }

            List<NetworkAdbTarget> targets;
            lock (_sync)
            {
                targets = _store.Targets.Select(t => t.Clone()).ToList();
            }
            if (targets.Count == 0) return;

            var ignored = new HashSet<string>(ctx.IgnoredSerials ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var devices = await ctx.Adb.ListDevicesAsync(ct).ConfigureAwait(false);
            var bySerial = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in devices) bySerial[d.Serial] = d;

            var now = _clock();
            var changed = false;

            foreach (var snapshot in targets)
            {
                var ep = snapshot.Endpoint;
                if (ignored.Contains(ep))
                {
                    changed |= UpdateState(ep, new NetworkTargetState(NetworkTargetStatus.Disabled, 0, null, "已隐藏"));
                    continue;
                }

                var cur = GetState(ep);
                bySerial.TryGetValue(ep, out var dev);

                if (dev != null && dev.State == "device")
                {
                    if (cur.Status != NetworkTargetStatus.Online)
                    {
                        var meta = await FetchMetadataAsync(ctx, ep, ct).ConfigureAwait(false);
                        var saved = false;
                        lock (_sync)
                        {
                            var stored = _store.Find(ep);
                            if (stored != null)
                            {
                                stored.LastSeenUtc = now;
                                if (!string.IsNullOrWhiteSpace(meta.HwSerial)) stored.HwSerial = meta.HwSerial;
                                if (!string.IsNullOrWhiteSpace(meta.Model)) stored.Model = meta.Model;
                                TrySaveLocked(out _);
                                saved = true;
                            }
                            if (saved) _states[ep] = new NetworkTargetState(NetworkTargetStatus.Online);
                        }
                        if (saved)
                        {
                            changed = true;
                            var suffix = string.IsNullOrWhiteSpace(meta.Model) ? "" : $"（{meta.Model}）";
                            EmitLog(AutoUpdateLogLevel.Ok, $"网络设备已连接：{ep}{suffix}");
                        }
                    }
                    continue;
                }

                if (dev != null && dev.State == "unauthorized")
                {
                    if (cur.Status != NetworkTargetStatus.Unauthorized)
                        EmitLog(AutoUpdateLogLevel.Warn, $"网络设备 {ep} 未授权：请在设备上确认调试授权，或重新用 USB 授权后再试");
                    changed |= UpdateState(ep, new NetworkTargetState(NetworkTargetStatus.Unauthorized, 0, null, "未授权"));
                    continue;
                }

                if (!snapshot.Enabled)
                {
                    changed |= UpdateState(ep, new NetworkTargetState(NetworkTargetStatus.Disabled));
                    continue;
                }

                if (ctx.IsBusy)
                {
                    // 安装/卸载进行中：重连让路（保留退避计划，结束后下一轮继续）
                    if (cur.Status == NetworkTargetStatus.Online)
                        changed |= UpdateState(ep, new NetworkTargetState(NetworkTargetStatus.Idle, 0, cur.NextAttemptUtc, "安装进行中，稍后重连"));
                    continue;
                }

                if (dev != null && dev.State == "offline")
                {
                    // 清理 adb 里的残留 offline 条目，否则 connect 可能被旧条目挡住
                    try { await ctx.NetworkAdb.DisconnectAsync(ep, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                    catch { /* 忽略 */ }
                }

                if (cur.Status == NetworkTargetStatus.Backoff && cur.NextAttemptUtc is DateTime next && now < next)
                    continue;

                if (cur.Status != NetworkTargetStatus.Connecting)
                    changed |= UpdateState(ep, new NetworkTargetState(NetworkTargetStatus.Connecting, cur.ConsecutiveFailures, null, cur.Message));

                AdbCommandResult result;
                try { result = await ctx.NetworkAdb.ConnectAsync(ep, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { result = new AdbCommandResult(false, ex.Message); }

                if (result.Success)
                {
                    var meta = await FetchMetadataAsync(ctx, ep, ct).ConfigureAwait(false);
                    var saved = false;
                    lock (_sync)
                    {
                        var stored = _store.Find(ep);
                        if (stored != null)
                        {
                            stored.LastSeenUtc = now;
                            if (!string.IsNullOrWhiteSpace(meta.HwSerial)) stored.HwSerial = meta.HwSerial;
                            if (!string.IsNullOrWhiteSpace(meta.Model)) stored.Model = meta.Model;
                            TrySaveLocked(out _);
                            _states[ep] = new NetworkTargetState(NetworkTargetStatus.Online);
                            saved = true;
                        }
                    }
                    if (saved)
                    {
                        changed = true;
                        var suffix = string.IsNullOrWhiteSpace(meta.Model) ? "" : $"（{meta.Model}）";
                        EmitLog(AutoUpdateLogLevel.Ok, $"网络设备已连接：{ep}{suffix}");
                    }
                }
                else
                {
                    var failures = cur.ConsecutiveFailures + 1;
                    var delay = BackoffFor(failures);
                    lock (_sync)
                    {
                        if (_store.Find(ep) != null)
                            _states[ep] = new NetworkTargetState(NetworkTargetStatus.Backoff, failures, now.Add(delay), result.Message);
                    }
                    changed = true;
                    if (failures == 1)
                        EmitLog(AutoUpdateLogLevel.Warn, $"网络设备连接失败：{ep}：{result.Message}（将自动重试）");
                    else if (failures == 3)
                        EmitLog(AutoUpdateLogLevel.Warn, $"网络设备 {ep} 连续 {failures} 次连接失败，可能已重启；请用 USB 重新开启网络调试");
                }
            }

            if (changed) RaiseChanged();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(string? HwSerial, string? Model)> FetchMetadataAsync(NetworkAdbContext ctx, string endpoint, CancellationToken ct)
    {
        string? hw = null;
        string? model = null;
        try { hw = await ctx.NetworkAdb.GetHardwareSerialAsync(endpoint, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch { /* 读取失败不影响连接状态 */ }
        try
        {
            var props = await ctx.NetworkAdb.GetDevicePropsAsync(endpoint, ct).ConfigureAwait(false);
            model = props.Model;
        }
        catch (OperationCanceledException) { throw; }
        catch { /* 忽略 */ }
        return (hw, model);
    }

    internal static TimeSpan BackoffFor(int failures)
    {
        var seconds = failures switch
        {
            <= 1 => 5,
            2 => 10,
            3 => 20,
            4 => 40,
            _ => 60,
        };
        return TimeSpan.FromSeconds(seconds);
    }

    private bool UpdateState(string endpoint, NetworkTargetState state)
    {
        lock (_sync)
        {
            if (_states.TryGetValue(endpoint, out var old) && old == state) return false;
            _states[endpoint] = state;
            return true;
        }
    }

    private void TrySaveLocked(out string? error)
    {
        try
        {
            _store.Save();
            error = null;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
    }

    private void EmitLog(AutoUpdateLogLevel level, string message)
    {
        try { Log?.Invoke(level, message); }
        catch { /* 日志处理器异常不影响后台循环 */ }
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch { /* 界面刷新异常不影响后台循环 */ }
    }
}
