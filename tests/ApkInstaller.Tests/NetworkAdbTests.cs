using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class NetworkAdbTests
{
    // ---------- 测试替身 ----------

    private sealed class FakeNetAdb : IAdbClient, INetworkAdbClient
    {
        public List<DeviceInfo> Devices { get; } = new();
        public HashSet<string> FailEndpoints { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> ConnectCalls { get; } = new();
        public List<string> DisconnectCalls { get; } = new();
        public List<(string Serial, int Port)> TcpipCalls { get; } = new();
        public List<string> UsbCalls { get; } = new();
        public string? WifiIp { get; set; } = "192.168.1.50";
        public string? HwSerial { get; set; } = "HW-1";
        public string? Model { get; set; } = "Pixel 9";
        public bool TcpipSuccess { get; set; } = true;
        public bool UsbSuccess { get; set; } = true;
        public List<MdnsService> MdnsServices { get; } = new();
        public List<(string Endpoint, string Code)> PairCalls { get; } = new();
        public int MdnsCalls { get; private set; }
        public bool PairSuccess { get; set; } = true;

        public Task<IReadOnlyList<DeviceInfo>> ListDevicesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DeviceInfo>>(
                Devices.Select(d => new DeviceInfo { Serial = d.Serial, State = d.State }).ToList());

        public Task<long?> GetVersionCodeAsync(string serial, string packageName, CancellationToken ct = default) =>
            Task.FromResult<long?>(null);

        public Task<(bool Success, string Output)> InstallAsync(string serial, string apkPath, CancellationToken ct = default) =>
            Task.FromResult((true, "Success"));

        public Task UninstallAsync(string serial, string packageName, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task LaunchAsync(string serial, string component, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task<AdbCommandResult> ConnectAsync(string endpoint, CancellationToken ct = default)
        {
            ConnectCalls.Add(endpoint);
            if (FailEndpoints.Contains(endpoint))
                return Task.FromResult(new AdbCommandResult(false, $"cannot connect to {endpoint}: Connection refused"));
            Devices.RemoveAll(d => string.Equals(d.Serial, endpoint, StringComparison.OrdinalIgnoreCase));
            Devices.Add(new DeviceInfo { Serial = endpoint, State = "device" });
            return Task.FromResult(new AdbCommandResult(true, $"connected to {endpoint}"));
        }

        public Task DisconnectAsync(string endpoint, CancellationToken ct = default)
        {
            DisconnectCalls.Add(endpoint);
            Devices.RemoveAll(d => string.Equals(d.Serial, endpoint, StringComparison.OrdinalIgnoreCase));
            return Task.CompletedTask;
        }

        public Task<AdbCommandResult> TcpipAsync(string serial, int port, CancellationToken ct = default)
        {
            TcpipCalls.Add((serial, port));
            if (!TcpipSuccess)
                return Task.FromResult(new AdbCommandResult(false, "error: closed"));
            Devices.RemoveAll(d => string.Equals(d.Serial, serial, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(new AdbCommandResult(true, $"restarting in TCP mode port: {port}"));
        }

        public Task<AdbCommandResult> UsbAsync(string serial, CancellationToken ct = default)
        {
            UsbCalls.Add(serial);
            if (!UsbSuccess)
                return Task.FromResult(new AdbCommandResult(false, "error: device not found"));
            return Task.FromResult(new AdbCommandResult(true, "restarting in USB mode"));
        }

        public Task<string?> GetWifiIpAsync(string serial, CancellationToken ct = default) =>
            Task.FromResult(WifiIp);

        public Task<string?> GetHardwareSerialAsync(string serial, CancellationToken ct = default) =>
            Task.FromResult(HwSerial);

        public Task<(string? Model, string? Android)> GetDevicePropsAsync(string serial, CancellationToken ct = default) =>
            Task.FromResult<(string? Model, string? Android)>((Model, "15"));

        public Task<AdbCommandResult> PairAsync(string endpoint, string code, CancellationToken ct = default)
        {
            PairCalls.Add((endpoint, code));
            return Task.FromResult(PairSuccess
                ? new AdbCommandResult(true, $"Successfully paired to {endpoint} [guid=adb-1]")
                : new AdbCommandResult(false, $"error: failed to pair to {endpoint}"));
        }

        public Task<IReadOnlyList<MdnsService>> ListMdnsServicesAsync(CancellationToken ct = default)
        {
            MdnsCalls++;
            return Task.FromResult<IReadOnlyList<MdnsService>>(MdnsServices.ToList());
        }
    }

    private sealed class Harness : IDisposable
    {
        public FakeNetAdb Adb { get; } = new();
        public DateTime Now { get; set; } = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public bool Busy { get; set; }
        public bool MdnsAutoConnect { get; set; }
        public TimeSpan MdnsPollInterval { get; set; } = TimeSpan.FromSeconds(30);
        public bool ScanEnabled { get; set; }
        public int ScanPort { get; set; } = 5555;
        public List<string> Logs { get; } = new();
        public string Dir { get; }
        public string StorePath { get; }
        public NetworkAdbService Service { get; }

        public Harness()
        {
            Dir = Path.Combine(Path.GetTempPath(), "apk-net-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            StorePath = Path.Combine(Dir, "network-adb.json");
            Service = new NetworkAdbService(
                StorePath,
                () => new NetworkAdbContext
                {
                    Adb = Adb,
                    NetworkAdb = Adb,
                    IsBusy = Busy,
                    MdnsAutoConnect = MdnsAutoConnect,
                    MdnsPollInterval = MdnsPollInterval,
                    ScanEnabled = ScanEnabled,
                    ScanPort = ScanPort,
                },
                () => Now,
                (_, _) => Task.CompletedTask);
            Service.Log += (_, message) => Logs.Add(message);
        }

        public void Advance(double seconds) => Now = Now.AddSeconds(seconds);

        public void Dispose()
        {
            Service.Dispose();
            try { Directory.Delete(Dir, true); } catch { /* 临时目录清理失败忽略 */ }
        }
    }

    // ---------- 地址解析 ----------

    [Theory]
    [InlineData("192.168.1.5:5555", 5555, "192.168.1.5", 5555)]
    [InlineData(" 192.168.1.5 ", 5555, "192.168.1.5", 5555)]
    [InlineData("192.168.1.5:37001", 5555, "192.168.1.5", 37001)]
    [InlineData("MyPhone.local:5556", 5555, "myphone.local", 5556)]
    public void Target_TryParseEndpoint_Valid(string text, int defaultPort, string host, int port)
    {
        Assert.True(NetworkAdbTarget.TryParseEndpoint(text, defaultPort, out var h, out var p, out var error));
        Assert.Equal("", error);
        Assert.Equal(host, h);
        Assert.Equal(port, p);
    }

    [Theory]
    [InlineData("")]
    [InlineData("192.168.1.5:0")]
    [InlineData("192.168.1.5:70000")]
    [InlineData("192.168.1.5:abc")]
    [InlineData("[fe80::1]:5555")]
    [InlineData("192.168.1.5:5555:1")]
    [InlineData("bad host:5555")]
    public void Target_TryParseEndpoint_Invalid(string text)
    {
        Assert.False(NetworkAdbTarget.TryParseEndpoint(text, 5555, out _, out _, out var error));
        Assert.NotEqual("", error);
    }

    [Theory]
    [InlineData("192.168.1.5:5555", true)]
    [InlineData("mydevice:37001", true)]
    [InlineData("USB123", false)]
    [InlineData("emulator-5554", false)]
    [InlineData("192.168.1.5:99999", false)]
    public void Target_IsNetworkSerial(string serial, bool expected)
    {
        Assert.Equal(expected, NetworkAdbTarget.IsNetworkSerial(serial));
    }

    // ---------- adb 输出解析 ----------

    [Theory]
    [InlineData(0, "connected to 192.168.1.5:5555", true)]
    [InlineData(0, "already connected to 192.168.1.5:5555", true)]
    [InlineData(0, "cannot connect to 192.168.1.5:5555: Connection refused", false)]
    [InlineData(0, "failed to connect to '192.168.1.5:5555': Connection timed out", false)]
    [InlineData(1, "unable to connect to 192.168.1.5:5555", false)]
    [InlineData(0, "", false)]
    [InlineData(1, "something weird", false)]
    public void Parser_Connect(int code, string output, bool expected)
    {
        Assert.Equal(expected, AdbOutputParser.ParseConnect(code, output).Success);
    }

    [Fact]
    public void Parser_Tcpip_And_Usb()
    {
        Assert.True(AdbOutputParser.ParseTcpip(0, "restarting in TCP mode port: 5555").Success);
        Assert.False(AdbOutputParser.ParseTcpip(0, "error: protocol fault (couldn't read status)").Success);
        Assert.False(AdbOutputParser.ParseTcpip(1, "restarting in TCP mode port: 5555").Success);
        Assert.True(AdbOutputParser.ParseUsb(0, "restarting in USB mode").Success);
        Assert.False(AdbOutputParser.ParseUsb(0, "error: device not found").Success);
    }

    [Fact]
    public void Parser_WifiIp_PrefersWlan_AndSkipsLoopback()
    {
        const string output =
            "1: lo    inet 127.0.0.1/8 scope host lo\\       valid_lft forever\n" +
            "2: wlan0    inet 192.168.1.31/24 brd 192.168.1.255 scope global wlan0\\       valid_lft forever\n" +
            "3: rmnet0    inet 10.0.0.8/24 scope global rmnet0\\       valid_lft forever\n";
        Assert.Equal("192.168.1.31", AdbOutputParser.ParseWifiIp(output));
        Assert.Null(AdbOutputParser.ParseWifiIp("1: lo    inet 127.0.0.1/8 scope host lo\n"));
        Assert.Null(AdbOutputParser.ParseWifiIp(""));
        Assert.Equal("192.168.1.31", AdbOutputParser.ParseRouteSourceIp("8.8.8.8 via 192.168.1.1 dev wlan0 src 192.168.1.31 uid 0"));
        Assert.Null(AdbOutputParser.ParseRouteSourceIp("unreachable"));
    }

    // ---------- 存储 ----------

    [Fact]
    public void Store_AddUpdateRemove_AndReload()
    {
        var dir = Path.Combine(Path.GetTempPath(), "apk-net-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "network-adb.json");
            var store = new NetworkAdbStore(path);
            var (added, target) = store.AddOrUpdate(new NetworkAdbTarget { Host = " 192.168.1.9 ", Port = 5555, Label = "盒子 1" });
            Assert.True(added);
            Assert.Equal("192.168.1.9:5555", target.Endpoint);
            Assert.True(target.Enabled);
            store.Save();

            var reloaded = new NetworkAdbStore(path);
            Assert.Null(reloaded.LoadWarning);
            Assert.Single(reloaded.Targets);
            Assert.Equal("盒子 1", reloaded.Targets[0].Label);

            // 重复添加：不算新增，启用并保留/更新元数据
            var (added2, same) = reloaded.AddOrUpdate(new NetworkAdbTarget { Host = "192.168.1.9", Port = 5555, Enabled = true, Source = "UsbBootstrap", HwSerial = "HW9" });
            Assert.False(added2);
            Assert.Equal("HW9", same.HwSerial);
            Assert.Equal("盒子 1", same.Label);

            Assert.True(reloaded.Remove("192.168.1.9:5555"));
            reloaded.Save();
            Assert.Empty(new NetworkAdbStore(path).Targets);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Store_CorruptFile_BacksUpAndStartsEmpty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "apk-net-corrupt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "network-adb.json");
            File.WriteAllText(path, "{ not valid json");
            var store = new NetworkAdbStore(path);
            Assert.Empty(store.Targets);
            Assert.NotNull(store.LoadWarning);
            Assert.True(File.Exists(path + ".corrupt"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ---------- 服务：自动重连状态机 ----------

    [Fact]
    public async Task Reconcile_ConnectsSavedTarget_RecordsMetadata_AndPersists()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.20", 5555);
        Assert.Equal("192.168.1.20:5555", target.Endpoint);
        Assert.Empty(h.Adb.ConnectCalls);

        await h.Service.ReconcileOnceAsync();

        Assert.Equal(new[] { "192.168.1.20:5555" }, h.Adb.ConnectCalls);
        var state = h.Service.GetState(target.Endpoint);
        Assert.Equal(NetworkTargetStatus.Online, state.Status);
        var saved = h.Service.GetTargets().Single();
        Assert.Equal("HW-1", saved.HwSerial);
        Assert.Equal("Pixel 9", saved.Model);
        Assert.Equal(h.Now, saved.LastSeenUtc);
        Assert.Contains(h.Logs, l => l.Contains("网络设备已连接"));
        // 已落盘
        var reloaded = new NetworkAdbStore(h.StorePath);
        Assert.Equal("HW-1", reloaded.Targets.Single().HwSerial);
    }

    [Fact]
    public async Task Reconcile_BackoffGrowsToCap_AndResetsOnSuccess()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.21", 5555);
        var ep = target.Endpoint;
        h.Adb.FailEndpoints.Add(ep);

        var expectedBackoffs = new[] { 5, 10, 20, 40, 60, 60 };
        for (var i = 0; i < expectedBackoffs.Length; i++)
        {
            await h.Service.ReconcileOnceAsync();
            var state = h.Service.GetState(ep);
            Assert.Equal(NetworkTargetStatus.Backoff, state.Status);
            Assert.Equal(i + 1, state.ConsecutiveFailures);
            Assert.Equal(expectedBackoffs[i], (state.NextAttemptUtc!.Value - h.Now).TotalSeconds);
            Assert.Equal(i + 1, h.Adb.ConnectCalls.Count);

            // 退避期内不再尝试
            h.Advance(expectedBackoffs[i] - 1);
            await h.Service.ReconcileOnceAsync();
            Assert.Equal(i + 1, h.Adb.ConnectCalls.Count);
            h.Advance(1);
        }

        Assert.Contains(h.Logs, l => l.Contains("连续 3 次连接失败"));
        Assert.Single(h.Logs, l => l.Contains("将自动重试"));

        h.Adb.FailEndpoints.Clear();
        await h.Service.ReconcileOnceAsync();
        var online = h.Service.GetState(ep);
        Assert.Equal(NetworkTargetStatus.Online, online.Status);
        Assert.Equal(0, online.ConsecutiveFailures);
        Assert.Equal(expectedBackoffs.Length + 1, h.Adb.ConnectCalls.Count);
    }

    [Fact]
    public async Task Reconcile_OfflineResidue_DisconnectsBeforeConnecting()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.22", 5555);
        h.Adb.Devices.Add(new DeviceInfo { Serial = target.Endpoint, State = "offline" });

        await h.Service.ReconcileOnceAsync();

        Assert.Contains(target.Endpoint, h.Adb.DisconnectCalls);
        Assert.Single(h.Adb.ConnectCalls);
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(target.Endpoint).Status);
    }

    [Fact]
    public async Task Reconcile_Busy_SkipsReconnect_AndKeepsBackoffPlan()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.23", 5555);
        h.Busy = true;

        await h.Service.ReconcileOnceAsync();
        Assert.Empty(h.Adb.ConnectCalls);

        h.Busy = false;
        await h.Service.ReconcileOnceAsync();
        Assert.Single(h.Adb.ConnectCalls);
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(target.Endpoint).Status);
    }

    [Fact]
    public async Task Reconcile_DisabledTarget_DoesNotConnect()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.24", 5555);
        h.Service.SetEnabled(target.Endpoint, false);

        await h.Service.ReconcileOnceAsync();

        Assert.Empty(h.Adb.ConnectCalls);
        Assert.Equal(NetworkTargetStatus.Disabled, h.Service.GetState(target.Endpoint).Status);
    }

    [Fact]
    public async Task Reconcile_Unauthorized_DoesNotRetry()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.25", 5555);
        h.Adb.Devices.Add(new DeviceInfo { Serial = target.Endpoint, State = "unauthorized" });

        await h.Service.ReconcileOnceAsync();
        await h.Service.ReconcileOnceAsync();

        Assert.Empty(h.Adb.ConnectCalls);
        Assert.Equal(NetworkTargetStatus.Unauthorized, h.Service.GetState(target.Endpoint).Status);
        Assert.Single(h.Logs, l => l.Contains("未授权"));
    }

    [Fact]
    public async Task ReconnectTarget_EnablesAndConnects_OrReturnsFailureReason()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.26", 5555);
        h.Service.SetEnabled(target.Endpoint, false);
        h.Adb.FailEndpoints.Add(target.Endpoint);

        var failed = await h.Service.ReconnectTargetAsync(target.Endpoint);
        Assert.False(failed.Success);
        Assert.Contains("cannot connect", failed.Message);
        Assert.True(h.Service.GetTargets().Single().Enabled);

        h.Adb.FailEndpoints.Clear();
        h.Advance(10);
        var ok = await h.Service.ReconnectTargetAsync(target.Endpoint);
        Assert.True(ok.Success);
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(target.Endpoint).Status);
    }

    [Fact]
    public async Task DisconnectTarget_StopsAutoReconnect_AndRestoreHiddenReenables()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.27", 5555);
        await h.Service.ReconcileOnceAsync();
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(target.Endpoint).Status);

        var r = await h.Service.DisconnectTargetAsync(target.Endpoint);
        Assert.True(r.Success);
        Assert.Contains(target.Endpoint, h.Adb.DisconnectCalls);
        Assert.False(h.Service.GetTargets().Single().Enabled);
        Assert.Equal(NetworkTargetStatus.Disabled, h.Service.GetState(target.Endpoint).Status);

        await h.Service.ReconcileOnceAsync();
        Assert.Single(h.Adb.ConnectCalls); // 停用后不再重连

        h.Service.RestoreHidden(new[] { target.Endpoint });
        Assert.True(h.Service.GetTargets().Single().Enabled);
        await h.Service.ReconcileOnceAsync();
        Assert.Equal(2, h.Adb.ConnectCalls.Count);
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(target.Endpoint).Status);
    }

    [Fact]
    public async Task RemoveTarget_DisconnectsAndForgets()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.28", 5555);
        await h.Service.ReconcileOnceAsync();

        await h.Service.RemoveTargetAsync(target.Endpoint);

        Assert.Contains(target.Endpoint, h.Adb.DisconnectCalls);
        Assert.Empty(h.Service.GetTargets());
        Assert.Empty(new NetworkAdbStore(h.StorePath).Targets);
    }

    [Fact]
    public async Task SwitchToUsb_DisablesAutoReconnect()
    {
        using var h = new Harness();
        var (_, target) = h.Service.AddOrUpdateTarget("192.168.1.29", 5555);
        await h.Service.ReconcileOnceAsync();

        var r = await h.Service.SwitchToUsbAsync(target.Endpoint);

        Assert.True(r.Success);
        Assert.Contains(target.Endpoint, h.Adb.UsbCalls);
        Assert.False(h.Service.GetTargets().Single().Enabled);
        Assert.Equal(NetworkTargetStatus.Disabled, h.Service.GetState(target.Endpoint).Status);
    }

    // ---------- 服务：USB 一键转无线 ----------

    [Fact]
    public async Task Bootstrap_Success_AddsTargetAndMarksOnline()
    {
        using var h = new Harness();
        h.Adb.Devices.Add(new DeviceInfo { Serial = "USB123", State = "device" });

        var r = await h.Service.BootstrapUsbToWirelessAsync("USB123", 5555);

        Assert.True(r.Success);
        Assert.Equal("192.168.1.50:5555", r.Endpoint);
        Assert.Equal(("USB123", 5555), h.Adb.TcpipCalls.Single());
        Assert.Contains("192.168.1.50:5555", h.Adb.ConnectCalls);
        var saved = h.Service.GetTargets().Single();
        Assert.Equal("192.168.1.50:5555", saved.Endpoint);
        Assert.Equal("UsbBootstrap", saved.Source);
        Assert.Equal("HW-1", saved.HwSerial);
        Assert.True(saved.Enabled);
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(saved.Endpoint).Status);
    }

    [Fact]
    public async Task Bootstrap_NoWifiIp_FailsBeforeTcpip()
    {
        using var h = new Harness();
        h.Adb.WifiIp = null;

        var r = await h.Service.BootstrapUsbToWirelessAsync("USB123", 5555);

        Assert.False(r.Success);
        Assert.Contains("Wi‑Fi IP", r.Message);
        Assert.Empty(h.Adb.TcpipCalls);
        Assert.Empty(h.Service.GetTargets());
    }

    [Fact]
    public async Task Bootstrap_TcpipFails_ReturnsReason()
    {
        using var h = new Harness();
        h.Adb.TcpipSuccess = false;

        var r = await h.Service.BootstrapUsbToWirelessAsync("USB123", 5555);

        Assert.False(r.Success);
        Assert.Contains("开启网络调试失败", r.Message);
        Assert.Empty(h.Adb.ConnectCalls);
        Assert.Empty(h.Service.GetTargets());
    }

    [Fact]
    public async Task Bootstrap_ConnectRetriesThreeTimes_ThenFailsWithoutSaving()
    {
        using var h = new Harness();
        h.Adb.FailEndpoints.Add("192.168.1.50:5555");

        var r = await h.Service.BootstrapUsbToWirelessAsync("USB123", 5555);

        Assert.False(r.Success);
        Assert.Equal(3, h.Adb.ConnectCalls.Count(c => c == "192.168.1.50:5555"));
        Assert.Empty(h.Service.GetTargets());
        Assert.Contains("AP 隔离", r.Message);
    }

    [Fact]
    public async Task Bootstrap_Busy_FailsWithoutCallingAdb()
    {
        using var h = new Harness();
        h.Busy = true;

        var r = await h.Service.BootstrapUsbToWirelessAsync("USB123", 5555);

        Assert.False(r.Success);
        Assert.Empty(h.Adb.TcpipCalls);
    }

    // ---------- 设置项 ----------

    [Fact]
    public void AppSettings_NetworkDefaults_AndClamp()
    {
        var s = new AppSettings();
        Assert.Equal(15, s.NetworkReconnectIntervalSeconds);
        Assert.Equal(5555, s.NetworkTcpipPort);
        Assert.Equal(300, s.NetworkInstallTimeoutSeconds);

        s.NetworkReconnectIntervalSeconds = 0;
        s.NetworkTcpipPort = 70000;
        s.NetworkInstallTimeoutSeconds = 1;
        s.Normalize();
        Assert.Equal(15, s.NetworkReconnectIntervalSeconds);
        Assert.Equal(5555, s.NetworkTcpipPort);
        Assert.Equal(300, s.NetworkInstallTimeoutSeconds);

        s.NetworkReconnectIntervalSeconds = 99999;
        s.NetworkInstallTimeoutSeconds = 99999;
        s.Normalize();
        Assert.Equal(3600, s.NetworkReconnectIntervalSeconds);
        Assert.Equal(3600, s.NetworkInstallTimeoutSeconds);
    }

    // ---------- 任务忙时拒绝破坏性操作 ----------

    [Fact]
    public async Task Disconnect_IsRejected_WhenTaskBusy()
    {
        using var h = new Harness();
        h.Service.AddOrUpdateTarget("192.168.1.50", 5555);
        h.Busy = true;

        var r = await h.Service.DisconnectTargetAsync("192.168.1.50:5555");

        Assert.False(r.Success);
        Assert.Contains("任务", r.Message);
        Assert.Empty(h.Adb.DisconnectCalls);
        Assert.True(h.Service.GetTargets()[0].Enabled);
    }

    [Fact]
    public async Task SwitchToUsb_IsRejected_WhenTaskBusy()
    {
        using var h = new Harness();
        h.Service.AddOrUpdateTarget("192.168.1.50", 5555);
        h.Busy = true;

        var r = await h.Service.SwitchToUsbAsync("192.168.1.50:5555");

        Assert.False(r.Success);
        Assert.Empty(h.Adb.UsbCalls);
        Assert.Empty(h.Adb.DisconnectCalls);
    }

    [Fact]
    public async Task Remove_IsRejected_WhenTaskBusy()
    {
        using var h = new Harness();
        h.Service.AddOrUpdateTarget("192.168.1.50", 5555);
        h.Busy = true;

        await h.Service.RemoveTargetAsync("192.168.1.50:5555");

        Assert.Single(h.Service.GetTargets());
        Assert.Empty(h.Adb.DisconnectCalls);
    }

    [Fact]
    public void IsOperating_ReflectsGateOccupation()
    {
        using var h = new Harness();
        Assert.False(h.Service.IsOperating);
    }

    // ================= N2：Android 11+ 配对与 mDNS =================

    [Theory]
    [InlineData(0, "Successfully paired to 192.168.1.5:37829 [guid=adb-1]", true)]
    [InlineData(0, "error: failed to pair to 192.168.1.5:37829", false)]
    [InlineData(0, "Failed to pair: connection refused", false)]
    [InlineData(1, "", false)]
    [InlineData(0, "something unexpected", false)]
    public void Parser_Pair(int code, string output, bool expected)
    {
        Assert.Equal(expected, AdbOutputParser.ParsePair(code, output).Success);
    }

    [Fact]
    public void Parser_MdnsServices_HandlesColumnOrder_AndFiltersNoise()
    {
        const string output =
            "List of discovered mdns services\n" +
            "adb-ABC123\t_adb-tls-connect._tcp\t192.168.1.5:37123\n" +
            "_adb-tls-pairing._tcp\tadb-ABC123\t192.168.1.5:37829\n" +
            "_some-other._tcp\tprinter\t192.168.1.9:9100\n" +
            "adb-ABC123\t_adb-tls-connect._tcp\t192.168.1.5:37123\n"; // 重复行去重
        var services = AdbOutputParser.ParseMdnsServices(output);
        Assert.Equal(2, services.Count);
        var connect = Assert.Single(services, s => s.IsConnect);
        Assert.Equal("192.168.1.5:37123", connect.Endpoint);
        Assert.Equal("adb-ABC123", connect.InstanceName);
        var pairing = Assert.Single(services, s => s.IsPairing);
        Assert.Equal("192.168.1.5:37829", pairing.Endpoint);
        Assert.Equal("adb-ABC123", pairing.InstanceName);
        Assert.Empty(AdbOutputParser.ParseMdnsServices(""));
        Assert.Empty(AdbOutputParser.ParseMdnsServices("List of discovered mdns services\n"));
    }

    [Fact]
    public async Task Pair_ConnectsMatchingConnectService_AndSavesAsPair()
    {
        using var h = new Harness();
        h.Adb.MdnsServices.Add(new MdnsService(MdnsServiceTypes.Pairing, "adb-ABC", "192.168.1.50", 37829));
        h.Adb.MdnsServices.Add(new MdnsService(MdnsServiceTypes.Connect, "adb-ABC", "192.168.1.50", 37123));

        var r = await h.Service.PairAsync("192.168.1.50:37829", "123456");

        Assert.True(r.Success);
        Assert.Equal("192.168.1.50:37123", r.Endpoint);
        Assert.Equal(("192.168.1.50:37829", "123456"), h.Adb.PairCalls.Single());
        Assert.Contains("192.168.1.50:37123", h.Adb.ConnectCalls);
        Assert.DoesNotContain("192.168.1.50:37829", h.Adb.ConnectCalls); // 配对端口不是连接端口
        var target = h.Service.GetTargets().Single();
        Assert.Equal("Pair", target.Source);
        Assert.Equal("adb-ABC", target.Label);
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(target.Endpoint).Status);
    }

    [Theory]
    [InlineData("", "123456")]
    [InlineData("192.168.1.50:37829", "12345")]
    [InlineData("192.168.1.50:37829", "abcdef")]
    [InlineData("bad host:37829", "123456")]
    public async Task Pair_InvalidInput_RejectsBeforeCallingAdb(string endpoint, string code)
    {
        using var h = new Harness();
        var r = await h.Service.PairAsync(endpoint, code);
        Assert.False(r.Success);
        Assert.Empty(h.Adb.PairCalls);
        Assert.Empty(h.Adb.ConnectCalls);
    }

    [Fact]
    public async Task Pair_AdbFailure_ReturnsReason()
    {
        using var h = new Harness();
        h.Adb.PairSuccess = false;
        var r = await h.Service.PairAsync("192.168.1.50:37829", "123456");
        Assert.False(r.Success);
        Assert.Contains("配对失败", r.Message);
        Assert.Empty(h.Adb.ConnectCalls);
    }

    [Fact]
    public async Task Pair_NoMdns_ReturnsManualFallbackGuidance()
    {
        using var h = new Harness();
        var r = await h.Service.PairAsync("192.168.1.50:37829", "123456");
        Assert.True(r.Success);   // 配对本身成功了
        Assert.Null(r.Endpoint);
        Assert.Contains("手动添加", r.Message);
        Assert.Empty(h.Service.GetTargets());
    }

    [Fact]
    public async Task Pair_Busy_IsRejected()
    {
        using var h = new Harness();
        h.Busy = true;
        var r = await h.Service.PairAsync("192.168.1.50:37829", "123456");
        Assert.False(r.Success);
        Assert.Empty(h.Adb.PairCalls);
    }

    [Fact]
    public async Task ConnectMdnsAsync_ConnectsOnlyConnectServices()
    {
        using var h = new Harness();
        h.Adb.MdnsServices.Add(new MdnsService(MdnsServiceTypes.Pairing, "adb-P", "192.168.1.60", 37829));
        h.Adb.MdnsServices.Add(new MdnsService(MdnsServiceTypes.Connect, "adb-P", "192.168.1.60", 37123));
        h.Adb.MdnsServices.Add(new MdnsService(MdnsServiceTypes.Connect, "adb-Q", "192.168.1.61", 38211));

        var r = await h.Service.ConnectMdnsAsync();

        Assert.True(r.Success);
        Assert.Equal(2, r.Connected.Count);
        Assert.Equal(2, h.Service.GetTargets().Count);
        Assert.All(h.Service.GetTargets(), t => Assert.Equal("Mdns", t.Source));
        Assert.DoesNotContain("192.168.1.60:37829", h.Adb.ConnectCalls);
    }

    [Fact]
    public async Task ConnectMdnsAsync_NoServices_ReturnsGuidance()
    {
        using var h = new Harness();
        var r = await h.Service.ConnectMdnsAsync();
        Assert.True(r.Success);
        Assert.Empty(r.Connected);
        Assert.Contains("无线调试", r.Message);
    }

    [Fact]
    public async Task Reconcile_MdnsAutoConnect_AddsNewServiceAndConnects()
    {
        using var h = new Harness();
        h.MdnsAutoConnect = true;
        h.Adb.MdnsServices.Add(new MdnsService(MdnsServiceTypes.Connect, "adb-N", "192.168.1.70", 39001));

        await h.Service.ReconcileOnceAsync();

        var target = h.Service.GetTargets().Single();
        Assert.Equal("192.168.1.70:39001", target.Endpoint);
        Assert.Equal("Mdns", target.Source);
        Assert.Equal("adb-N", target.Label);
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(target.Endpoint).Status);
        Assert.Contains(h.Adb.ConnectCalls, c => c == target.Endpoint);
    }

    [Fact]
    public async Task Reconcile_MdnsRotatesPort_ForSameHost()
    {
        using var h = new Harness();
        h.MdnsAutoConnect = true;
        h.Service.AddOrUpdateTarget("192.168.1.80", 37123, "Pair");
        var oldEp = "192.168.1.80:37123";
        h.Adb.MdnsServices.Add(new MdnsService(MdnsServiceTypes.Connect, "adb-R", "192.168.1.80", 40001));

        await h.Service.ReconcileOnceAsync();

        var target = h.Service.GetTargets().Single();
        Assert.Equal("192.168.1.80:40001", target.Endpoint);
        Assert.Equal("Mdns", target.Source);
        Assert.Contains(oldEp, h.Adb.DisconnectCalls);
        Assert.Contains("192.168.1.80:40001", h.Adb.ConnectCalls);
        Assert.Contains(h.Logs, l => l.Contains("端口变化"));
        Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(target.Endpoint).Status);
        // 已落盘，重启后仍是新端口
        Assert.Equal("192.168.1.80:40001", new NetworkAdbStore(h.StorePath).Targets.Single().Endpoint);
    }

    [Fact]
    public async Task Reconcile_MdnsPollInterval_IsRespected()
    {
        using var h = new Harness();
        h.MdnsAutoConnect = true;
        h.MdnsPollInterval = TimeSpan.FromSeconds(30);
        await h.Service.ReconcileOnceAsync();
        Assert.Equal(1, h.Adb.MdnsCalls);

        h.Advance(10);
        h.Adb.MdnsServices.Add(new MdnsService(MdnsServiceTypes.Connect, "adb-L", "192.168.1.90", 39001));
        await h.Service.ReconcileOnceAsync();
        Assert.Equal(1, h.Adb.MdnsCalls);
        Assert.Empty(h.Service.GetTargets());

        h.Advance(25); // 距上次 mDNS 轮询 35 秒
        await h.Service.ReconcileOnceAsync();
        Assert.Equal(2, h.Adb.MdnsCalls);
        Assert.Single(h.Service.GetTargets());
    }

    [Fact]
    public async Task Reconcile_MdnsDisabled_DoesNotCallMdns()
    {
        using var h = new Harness();
        h.Service.AddOrUpdateTarget("192.168.1.91", 5555);
        await h.Service.ReconcileOnceAsync();
        Assert.Equal(0, h.Adb.MdnsCalls);
    }

    // ================= N3：局域网扫描 =================

    [Fact]
    public void LanScanner_EnumerateHosts_24_ExcludesNetworkAndBroadcast()
    {
        var subnet = new LanSubnet(LanScanner.ParseIp("192.168.7.0"), 24);
        var hosts = LanScanner.EnumerateHosts(new[] { subnet });
        Assert.Equal(254, hosts.Count);
        Assert.Equal("192.168.7.1", hosts[0]);
        Assert.Equal("192.168.7.254", hosts[^1]);
        Assert.DoesNotContain("192.168.7.0", hosts);
        Assert.DoesNotContain("192.168.7.255", hosts);
    }

    [Fact]
    public void LanScanner_EnumerateHosts_25_AndCap()
    {
        var subnet = new LanSubnet(LanScanner.ParseIp("10.0.0.0"), 25);
        Assert.Equal(126, LanScanner.EnumerateHosts(new[] { subnet }).Count);
        Assert.Equal(10, LanScanner.EnumerateHosts(new[] { subnet }, 10).Count);
        Assert.Equal("192.168.1.5", LanScanner.ToIp(LanScanner.ParseIp("192.168.1.5")));
    }

    [Fact]
    public async Task LanScanner_ScanAsync_UsesInjectedProbe_AndReportsProgress()
    {
        var hosts = new List<string> { "192.168.1.1", "192.168.1.2", "192.168.1.3", "192.168.1.4" };
        var openSet = new HashSet<string> { "192.168.1.2", "192.168.1.4" };
        var progress = new List<LanScanProgress>();
        var result = await LanScanner.ScanAsync(hosts, 5555, 300, 2, default,
            new Progress<LanScanProgress>(progress.Add),
            (ip, _, _, _) => Task.FromResult(openSet.Contains(ip)));

        Assert.Equal(new[] { "192.168.1.2", "192.168.1.4" }, result);
        Assert.Equal(hosts.Count, progress.Count);
        Assert.Contains(progress, p => p.Total == 4);
    }

    [Fact]
    public async Task ProbeLan_Disabled_ReturnsGuidance()
    {
        using var h = new Harness();
        var r = await h.Service.ProbeLanAsync();
        Assert.False(r.Success);
        Assert.Contains("未启用", r.Message);
        Assert.Empty(r.Endpoints);
    }

    [Fact]
    public async Task ProbeLan_Busy_IsRejected()
    {
        using var h = new Harness();
        h.ScanEnabled = true;
        h.Busy = true;
        var r = await h.Service.ProbeLanAsync();
        Assert.False(r.Success);
        Assert.Contains("任务", r.Message);
    }

    [Fact]
    public async Task ProbeLan_WithInjectedSubnetsAndProbe_ReturnsOpenEndpoints()
    {
        using var h = new Harness();
        h.ScanEnabled = true;
        var subnets = new[] { new LanSubnet(LanScanner.ParseIp("192.168.9.0"), 24) };
        var openSet = new HashSet<string> { "192.168.9.7", "192.168.9.9" };

        var r = await h.Service.ProbeLanAsync(default, null, subnets,
            (ip, _, _, _) => Task.FromResult(openSet.Contains(ip)));

        Assert.True(r.Success);
        Assert.Equal(254, r.ProbedCount);
        Assert.Equal(2, r.OpenCount);
        Assert.Equal(new[] { "192.168.9.7:5555", "192.168.9.9:5555" }, r.Endpoints);
        Assert.Empty(h.Adb.ConnectCalls); // 只探测，不连接
    }

    [Fact]
    public async Task AddScannedTargets_ConnectsAndSaves()
    {
        using var h = new Harness();
        h.ScanEnabled = true;
        var r = await h.Service.AddScannedTargetsAsync(new[] { "192.168.9.7:5555", "192.168.9.9:5555" });

        Assert.True(r.Success);
        Assert.Equal(2, r.Added.Count);
        Assert.Equal(2, h.Service.GetTargets().Count);
        Assert.All(h.Service.GetTargets(), t => Assert.Equal("Scan", t.Source));
        Assert.All(h.Service.GetTargets(), t => Assert.Equal(NetworkTargetStatus.Online, h.Service.GetState(t.Endpoint).Status));
        Assert.Contains("192.168.9.7:5555", h.Adb.ConnectCalls);
        Assert.Contains("192.168.9.9:5555", h.Adb.ConnectCalls);
    }

    [Fact]
    public async Task AddScannedTargets_ReportsInvalidLines()
    {
        using var h = new Harness();
        h.ScanEnabled = true;
        var r = await h.Service.AddScannedTargetsAsync(new[] { "192.168.9.7:5555", "bad host:5555" });
        Assert.Single(r.Added);
        Assert.Single(r.Failed);
        Assert.Single(h.Service.GetTargets());
    }

    [Fact]
    public async Task AddScannedTargets_Busy_IsRejected()
    {
        using var h = new Harness();
        h.ScanEnabled = true;
        h.Busy = true;
        var r = await h.Service.AddScannedTargetsAsync(new[] { "192.168.9.7:5555" });
        Assert.False(r.Success);
        Assert.Empty(h.Adb.ConnectCalls);
    }

    [Fact]
    public void AppSettings_N2N3Defaults_AndClamp()
    {
        var s = new AppSettings();
        Assert.True(s.NetworkMdnsAutoConnect);
        Assert.Equal(30, s.NetworkMdnsPollSeconds);
        Assert.False(s.NetworkScanEnabled);
        Assert.Equal(300, s.NetworkScanTimeoutMs);
        Assert.Equal(64, s.NetworkScanConcurrency);

        s.NetworkMdnsPollSeconds = 0;
        s.NetworkScanTimeoutMs = 1;
        s.NetworkScanConcurrency = 0;
        s.Normalize();
        Assert.Equal(30, s.NetworkMdnsPollSeconds);
        Assert.Equal(300, s.NetworkScanTimeoutMs);
        Assert.Equal(64, s.NetworkScanConcurrency);

        s.NetworkMdnsPollSeconds = 99999;
        s.NetworkScanTimeoutMs = 99999;
        s.NetworkScanConcurrency = 99999;
        s.Normalize();
        Assert.Equal(3600, s.NetworkMdnsPollSeconds);
        Assert.Equal(5000, s.NetworkScanTimeoutMs);
        Assert.Equal(256, s.NetworkScanConcurrency);
    }
}
