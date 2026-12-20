# 网络 ADB 设计（草案）

> 状态：**N1 / N2 / N3 均已实现**（N1 1.3.0，N2 / N3 1.4.0）。本文保留设计约束与分期记录，实现说明以 README 为准。关联：`docs/ARCHITECTURE.md`、`docs/ROADMAP.md`、`README.md`。

## 1. 目标与边界

**目标**：让设备在「插一次 USB 完成初始化」之后脱离线缆，在同一局域网内继续批量安装、自动更新与版本检查。

**典型场景**
- 桌面/机柜放不下几十根 USB 线，初始化后拔线；
- 已部署的设备通过 Wi‑Fi 做日常补装 / 自动更新；
- 设备数量多、分散在同一个 AP 下，按需重连。

**明确不做**
- 不做跨网段 / 公网 / 云端中继，只在 PC 能直达的同一局域网内工作；
- 不绕过 Android 安全模型：首次必须本机确认（USB 调试授权，或 Android 11+ 无线调试配对）；不存在「完全无接触首次接入」；
- 不做无线投屏 / 文件传输等其它 adb 能力。

**三个现实约束（决定设计的根本）**
1. **传统 tcpip 模式**：先 USB 执行 `adb tcpip 5555`，adbd 切到 TCP 监听（同时 USB 会断开），之后 `adb connect ip:5555`。**设备重启后 adbd 回到 USB 模式，需重新插 USB 初始化**（除非 root 写 `persist.adb.tcp.port`，本项目不依赖 root）。
2. **端口不固定**：传统 tcpip 固定 5555；Android 11+ 无线调试使用随机端口，且每次开关无线调试 / 重启都可能变化，只能靠 mDNS 发现新端口或用户重看设备屏幕。
3. **链路不稳定**：Wi‑Fi 休眠、漫游、DHCP 续租、设备重启都会掉线；`adb connect` 失败时返回码仍可能是 0，必须解析输出文本；大 APK 无线安装耗时明显长于 USB。

## 2. 身份模型

| 概念 | 值 | 用途 |
|---|---|---|
| 传输序列号 `Serial` | `adb devices` 里的 `ip:端口` | 所有 `adb -s` 命令、历史 CSV、自动更新、隐藏名单继续沿用，**核心执行层零改动** |
| 目标 `Endpoint` | `host:port` | 保存的无线设备主键（Host + Port） |
| 硬件序列号 `HwSerial` | `getprop ro.serialno`（失败回退 `ro.boot.serialno`） | 逻辑身份：IP 变化后认出旧设备、USB 与无线同时连接时去重、未来设备别名的基础 |

- 网络设备在 `adb devices` 中天然就是 `ip:port`，`InstallService` / `VersionChecker` / `AutoUpdateService` 不需要区分传输方式。
- 同一台设备同时插 USB 和连无线时，adb 会出现两行（USB 序列号一行、`ip:port` 一行）。**处理原则：按 `HwSerial` 识别为同一台，界面折叠为一行并优先保留 USB 传输**（更稳、更快），避免重复安装；无线行仅作为备份，USB 断开后自动恢复为无线行。
- 历史 CSV 保持原格式不变：网络设备的 `serial` 列即 `ip:port`。别名/型号只用于界面展示，不改 CSV 兼容性。

## 3. 新增组件

### 3.1 模型与存储

- `Models/NetworkAdbTarget.cs`

```csharp
public sealed class NetworkAdbTarget
{
    public string Host { get; set; } = "";          // IP 或主机名（mDNS 可写 .local）
    public int Port { get; set; } = 5555;
    public bool Enabled { get; set; } = true;       // 是否自动重连
    public string? Label { get; set; }              // 可选备注名（如「会议室 3 号机」）
    public string? HwSerial { get; set; }           // 上次连接时记录的硬件序列号
    public string? Model { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public string Source { get; set; } = "Manual";  // Manual / UsbBootstrap / Mdns / Scan
    public string Endpoint => $"{Host}:{Port}";
}
```

- `Services/NetworkAdbStore.cs`：保存在 exe 同目录的 `network-adb.json`（独立于 `appsettings.json`，避免后台重连频繁写设置文件；也便于 30 台设备规模维护），写入用临时文件 + 替换，损坏时备份后重建为空列表。
  - 选择独立文件而不是塞进 `settings`：目标带易变的运行态（LastSeen / Model / HwSerial），且网络设备列表会增长；全局行为开关仍留在 `appsettings.json`。

### 3.2 `IAdbClient` 扩展

全部走 `ProcessRunner`，可注入超时；解析文本优先于退出码。

| 方法 | 实现要点 |
|---|---|
| `ConnectAsync(endpoint)` | `adb connect host:port`；输出含 `connected to` / `already connected` 视为成功，其余（`cannot connect`、`failed to connect`、`refused`、超时）带原因返回 |
| `DisconnectAsync(endpoint)` | `adb disconnect host:port`；失败忽略 |
| `TcpipAsync(serial, port)` | `adb -s <serial> tcpip <port>`；输出 `restarting in TCP mode port` 视为成功 |
| `UsbAsync(serial)` | `adb -s <serial> usb`（网络连接可用时切回 USB 模式） |
| `PairAsync(endpoint, code)`（N2 ✅） | `adb pair host:port code`，输出 `Successfully paired` 视为成功；12 秒超时 |
| `ListMdnsServicesAsync()`（N2 ✅） | `adb mdns services`，`AdbOutputParser.ParseMdnsServices` 按 token 特征解析 `_adb-tls-connect._tcp` / `_adb-tls-pairing._tcp` 服务与 `ip:port`；失败降级空列表 |
| `GetWifiIpAsync(serial)` | `adb -s <serial> shell ip -o -4 addr show`，跳过 `lo`，优先 `wlan*`/`eth*`；失败回退 `ip route get 8.8.8.8` 的 `src` |
| `GetHardwareSerialAsync(serial)` | `getprop ro.serialno`，空则 `ro.boot.serialno` |

超时：`adb connect` 默认 8 秒，`tcpip` 10 秒；安装超时按传输区分——USB 维持 120 秒，网络设备默认 300 秒（`NetworkInstallTimeoutSeconds`，可配置），`AdbClient` 内部按 serial 是否 `host:port` 选择。

### 3.3 `NetworkAdbService`（新增，核心）

职责：保存的目标列表 + 后台重连循环 + 对外事件；不依赖 UI。

```
每 NetworkReconnectIntervalSeconds（默认 15 秒）执行一次 reconcile：
  1. adb devices 取当前快照
  2. 遍历已保存且 Enabled 的目标：
     - 已在 devices 且状态 device → Online，清零失败计数，记录 LastSeen/Model/HwSerial
     - 状态 unauthorized → 标未授权（与 USB 一致），不重试
     - 状态 offline → adb disconnect 清掉残留条目，进入待重连
     - 不在 devices 中、当前未到下次尝试时间 → 跳过
     - 到时间且没有安装任务在跑 → adb connect
        成功：记录在线；失败：失败计数 +1，下次尝试 = now + min(60, 5 × 2^(n-1)) 秒
  3. 状态变化通过事件回传 UI（日志只在首次失败 / 恢复成功时各写一次，避免刷屏）
```

- **与手动任务互斥**：宿主的「安装 / 卸载进行中」判定为真时，本轮不发起 `connect`（重连让路，安装结束后下一轮继续）。
- **与自动更新的关系**：`AutoUpdateService` 不需要改——网络设备上线后与 USB 设备一样经防抖进入监听/定时/灰度流程；已隐藏设备跳过逻辑继续生效。
- **隐藏语义**：在设备列表「删除（隐藏）」网络设备时，把其 `ip:port` 加入 `IgnoredDeviceSerials` 并将对应目标 `Enabled=false`（停止自动重连）；「恢复已隐藏设备」时恢复该目标为 `Enabled=true`。
- **长期失败提示**：连续失败 ≥ 3 次时状态文字提示「可能已重启，请用 USB 重新开启网络调试」，重连仍在后台按 60 秒上限低频重试，不放弃也不刷日志。
- 可测性：`Func<DateTime>` 注入时钟、`IAdbClient` / `INetworkAdbClient` 注入假实现，与 `AutoUpdateServiceTests` 同风格。
- N2 / N3 扩展：`PairAsync`（配对 → mDNS 找 connect 服务 → 连接 → 保存 `Source=Pair`）、`ConnectMdnsAsync` / `ConnectMdnsServiceAsync`、`DiscoverMdnsAsync`；后台按 `MdnsPollInterval` 轮询 `RefreshFromMdnsAsync` 做**端口轮换跟随**（同 IP 的 Pair/Mdns 目标改端口、清理旧条目并落盘，在线目标不动）；`ProbeLanAsync` / `AddScannedTargetsAsync` 走 `LanScanner`。所有新操作经 `_gate` 与 `ctx.IsBusy` 双重守卫。

### 3.3.1 `LanScanner`（N3，新增）

纯函数 + 小并发探测，与 adb 解耦：

- `GetLocalSubnets()`：枚举活动网卡 IPv4，跳过 loopback / APIPA，统一取主机所在 `/24`（不做跨网段 / 公网）
- `EnumerateHosts(subnets, maxHosts)`：展开为待探测 IPv4，排除网络号与广播地址，总上限 1024
- `ScanAsync(hosts, port, timeoutMs, concurrency, ct, progress, probe)`：`TcpClient.ConnectAsync` + 单次超时（默认 300ms）、`SemaphoreSlim` 限并发（默认 64）、`IProgress<LanScanProgress>` 回报进度；`probe` 可注入便于单测

### 3.4 UI

**入口**：设备面板顶部按钮「网络调试...」打开 `NetworkAdbForm`；设备列表右键菜单增加对应动作。

`NetworkAdbForm` 分区：

1. **已保存的网络设备**（列表）
   - 列：启用勾选、地址（ip:port）、名称/型号、状态（在线 / 重连中 / 等待重试 n 秒 / 未授权 / 已停用）、最后在线
   - 操作：添加、编辑地址、移除、启用/停用自动重连、立即重连、断开
2. **USB 一键转无线**
   - 下拉选择当前在线 USB 设备（或取设备列表勾选的 USB 设备）
   - 自动显示读取到的 Wi‑Fi IP + 端口（默认 `NetworkTcpipPort`=5555，可改）
   - 点「开启网络调试」：
     1. 先读 Wi‑Fi IP 与硬件序列号（`tcpip` 之后 USB 会断，必须先读）
     2. `adb -s <serial> tcpip <port>`
     3. 等待该 USB serial 从 `adb devices` 消失（最多 3 秒）
     4. `adb connect <ip>:<port>`，最多重试 3 次（每次间隔 1 秒）
     5. 成功后写入目标（Source=UsbBootstrap）并提示「已可拔掉 USB 线」
   - 失败分支：无 Wi‑Fi IP（未连 Wi‑Fi / 只走有线）→ 明确提示；`tcpip` 报错→ 展示原始输出；设备消失但 connect 超时 → 提示检查是否同一局域网 / 路由器是否开启 AP 隔离
3. **手动添加**（N1 就做）
   - 支持单个 `ip:port`，也支持多行批量粘贴（每行一个，导入 30 台盒子）
4. **无线调试配对（Android 11+）**（N2 ✅ 已实现，第二个选项卡）
   - 「刷新 mDNS 服务」列出连接 / 配对服务（类型、实例名、地址）；可「连接选中服务」「一键连接全部」
   - 配对地址 + 6 位配对码（设备屏幕「使用配对码配对设备」中显示）→ `adb pair` → 自动找同实例 connect 服务 → `adb connect` → 保存 `Source=Pair`
   - mDNS 不可用兜底：提示在设备无线调试页面查看端口，改用「手动添加」
5. **扫描局域网**（N3 ✅ 已实现，第三个选项卡）
   - 端口输入 + 「开始扫描」：仅扫本机活动网卡所在 /24，并发 TCP 探测（默认 5555 / 300ms / 64 并发）
   - 结果列表可勾选，「连接并添加勾选」逐台 `adb connect` 并保存 `Source=Scan`；默认关闭、显式点击才执行

**设备列表展示**
- 状态列：网络设备显示 `在线·无线` / `未授权·点允许` / `离线·无线重连中`；悬停 ToolTip 显示完整 `ip:port`、名称、最后在线。
- 状态栏：`无线设备: N 在线 / M 已保存`。
- 右键设备：USB 设备增加「开启网络调试...」；无线设备增加「断开无线连接」「切回 USB 模式」。

### 3.5 设置项（`appsettings.json` 新增）

| 字段 | 默认 | 说明 |
|---|---|---|
| `NetworkReconnectIntervalSeconds` | `15` | 后台 reconcile 周期 |
| `NetworkTcpipPort` | `5555` | 「USB 一键转无线」默认端口 |
| `NetworkInstallTimeoutSeconds` | `300` | 网络设备安装超时（秒） |
| `NetworkMdnsAutoConnect` | `true` | N2 ✅：后台 mDNS 发现、自动连接与随机端口跟随 |
| `NetworkMdnsPollSeconds` | `30` | N2 ✅：mDNS 轮询间隔（秒），独立于重连周期 |
| `NetworkScanEnabled` | `false` | N3 ✅：允许局域网扫描（默认关） |
| `NetworkScanTimeoutMs` | `300` | N3 ✅：单地址 TCP 探测超时（毫秒，50–5000） |
| `NetworkScanConcurrency` | `64` | N3 ✅：探测并发上限（1–256） |

## 4. 关键流程

### 4.1 USB 初始化 → 无线接管

```
用户点「开启网络调试」→ 前置检查：选中的是 USB 在线设备
→ getprop 读 Wi‑Fi IP / hwSerial（必须在 tcpip 之前）
→ adb -s usbSerial tcpip 5555
→ 等 USB serial 从 devices 消失（adbd 重启）
→ adb connect 192.168.x.y:5555（重试 3 次）
→ 成功：写入 network-adb.json（Enabled=true）→ UI 增量出现 在线·无线 行
→ 拔掉 USB：无线行继续在线，可正常安装 / 自动更新
```

### 4.2 自动重连状态机

```
Disabled ←（用户停用 / 隐藏）
Idle → Connecting → Online ──(掉线 / offline)──→ 清理 offline 条目 → Backoff → Connecting ...
                      └→ Backoff（connect 失败，5s→10s→20s→40s→60s 上限）
Online 每轮确认仍在 devices 中；失败计数仅在成功连接后清零
```

### 4.3 Android 11+ 配对（N2 ✅ 已实现）

```
设备：开发者选项 → 无线调试 → 使用配对码配对设备（屏幕给出 ip:配对端口 与 6 位码）
→ 选中 mDNS 配对服务（或手填配对 ip:port）
→ adb pair ip:pairPort code（10 秒超时）
→ 成功 → adb mdns services 找 _adb-tls-connect._tcp 的 ip:connectPort
→ adb connect ip:connectPort → 写入目标（Source=Pair）
```

### 4.4 端口轮换自动跟随（N2 ✅ 已实现）

```
每 NetworkMdnsPollSeconds（默认 30 秒，独立于 15 秒 reconcile）：
  adb mdns services → 取 _adb-tls-connect._tcp
  ├─ 该 ip:port 已保存 → 不动，reconcile 正常连接
  ├─ 同 IP 有不在线的 Pair/Mdns 目标 → 改端口、清理旧端口 adb 条目、落盘（在线目标不动）
  └─ 全新设备 → 添加 Source=Mdns 目标，本轮 reconcile 直接连接
```

### 4.5 局域网扫描（N3 ✅ 已实现）

```
设置里开 NetworkScanEnabled → 点「开始扫描」
→ GetLocalSubnets() / EnumerateHosts() 得 /24 地址
→ LanScanner.ScanAsync 小并发 TCP 探测 5555（只探测，不改状态）
→ 结果勾选 → AddScannedTargetsAsync 逐台 adb connect + 保存 Source=Scan
```

## 5. 风险与对策

| 风险 | 对策 |
|---|---|
| 5555 明文无认证，同局域网任何人可控制设备 | 开启前弹确认说明；仅建议可信局域网；Android 11+ 优先用无线调试配对（TLS）；不做默认自动开启 |
| `adb connect` 返回码为 0 但实际失败 | 全部按输出文本判定（`connected to` / `already connected`） |
| 设备重启后 adbd 回 USB，永远连不上 | 重试上限 60 秒低频 + 状态提示「可能已重启，请 USB 重开」；文档写明该限制 |
| DHCP 换 IP / 随机端口变化 | N1：可编辑地址；N2：mDNS 自动发现并连接；N3：网段扫描兜底 |
| `adb devices` 残留 `offline` 条目 | 重连前先 `adb disconnect <endpoint>` |
| 无线安装慢导致 120s 超时误判失败 | 网络设备安装超时单独默认 300s；失败诊断已有连接类原因说明 |
| 同设备 USB + 无线同时在线重复显示 / 重复安装 | 按 `HwSerial` 折叠，优先 USB 行；网络行标记为备份 |
| 后台重连与安装抢 adb / 抢设备 | 安装/卸载进行中跳过本轮重连；只重连不在线的目标 |
| 公共 Wi‑Fi 客户端隔离（AP isolation） | 开启失败时提示检查路由器 AP 隔离 / 是否同网段 |
| Windows mDNS 被防火墙拦截 | N2 提供手填配对兜底；故障排除写入 README |
| 大量设备同时掉线导致 connect 风暴 | reconcile 串行/小并发（如最多 4 个 connect 并发），各自退避 |

## 6. 分期

| 阶段 | 范围 | 价值 |
|---|---|---|
| **N1（MVP）✅ 已实现** | 目标持久化 + `NetworkAdbService` 自动重连 + 手动添加/批量粘贴 + USB 一键转无线 + 断开/切回 USB + 设备列表无线标识与 hwSerial 去重 + 超时设置 + 测试 | 覆盖主路径：「USB 初始化一次 → 之后无线自动重连」，可脱离线缆跑批量安装和自动更新 |
| **N2 ✅ 已实现（1.4.0）** | Android 11+ 无线调试配对 + `adb mdns services` 发现 + 端口轮换自动跟随 | 无需 USB 即可接入现代手机；自动跟上随机端口 |
| **N3 ✅ 已实现（1.4.0）** | 局域网 5555 扫描批量发现（`LanScanner` + 批量连接添加） | 30+ 台首次部署省事；批量 USB 初始化未做（可多选后依次执行） |

## 7. 测试计划

**单元测试（xUnit，假 `IAdbClient` + 假时钟）**
- `ConnectAsync` 输出解析：connected / already connected / cannot connect / failed to connect / 超时
- reconcile 状态机：离线→connect 失败→退避递增→上限 60s→成功清零；offline 残留先 disconnect；unauthorized 不重试；Disabled 跳过；安装忙时跳过
- 隐藏设备：删除后停用目标、恢复后重新启用
- `GetWifiIpAsync` 输出解析（多网卡、IPv6、无 Wi‑Fi）
- mDNS 输出解析、`ParsePair` 输出解析（N2 ✅）
- `NetworkAdbStore` 持久化、损坏文件降级、原子写入
- `AdbClient` 网络设备安装超时取 `NetworkInstallTimeoutSeconds`、USB 仍 120s
- N2 ✅：配对成功 / 失败 / 无 mDNS 兜底、一键连接全部、mDNS 自动添加、端口轮换落盘、轮询间隔、mDNS 关闭、忙碌拒绝
- N3 ✅：`LanScanner` 网段展开（/24、/25、上限、排除网络号/广播）、注入式并发探测与进度、扫描开关/忙碌、批量添加与错误行

已落地 152 项单测（其中 N2/N3 30 项），全部通过。

**手工验证矩阵**
- Android 10 传统 tcpip：开启 → 拔线 → 安装 → 重启设备 → 提示重开 → USB 重开
- Android 11+ 无线调试：配对 → 连接 → 关开无线调试（端口变化）→ mDNS 跟随（N2）
- Wi‑Fi 断开/恢复、IP 变化、USB 与无线同时连接、多设备并发连接同一个 AP、`adb usb` 切回 USB
- 自动更新：无线设备插拔监听（监听模式防抖）、定时更新、灰度、未授权提示
- 大 APK（>100 MB）无线安装耗时是否落在 300s 内

## 8. 待确认决策（均已按推荐方案落地）

1. **N1 范围**：先只做「USB 一键转无线 + 目标持久化 + 自动重连 + 手动添加」（已按此实现），N2 再做 Android 11+ 配对与 mDNS。
2. **隐藏网络设备的语义**：删除（隐藏）时同时停用自动重连，恢复时重新启用（推荐）。
3. **存储位置**：独立 `network-adb.json`（推荐）还是并入 `appsettings.json`。
4. **重复连接策略**：USB 与无线同时在线时折叠为一行并优先 USB（推荐），还是各显示一行。
5. **网络安装超时**：默认 300 秒（推荐），是否需要在设置页暴露给用户。
