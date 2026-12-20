# 架构设计

## 技术选型

- **框架**：C# WinForms (.NET 8, LTS)
- **发布**：单文件 self-contained exe，双击即用，无需装 .NET 运行时；正式发版走 `.github/workflows/release.yml`（GitHub Actions 线上 publish + 创建 Release），本地 `tools/publish.ps1` 仅作离线开发
- **外部依赖**：本机 `adb.exe` + `aapt.exe`，通过进程调用，不引入第三方库

选择 WinForms 的理由：真 Windows 原生控件，托盘 / 拖拽 / 进度条自然；单文件发布比 PyInstaller 干净（无杀毒误报、启动快）。

## 分层

```
UI 层       Views/          设备面板 / APK 仓库 / 任务控制 / 日志统计版本看板 / 设置
   ↓
服务层      Services/       设备发现 / 版本检测 / 安装调度 / 历史记录 / 仓库持久化 /
                            自动更新调度 / 目录监听 / 失败诊断
   ↓
适配层      Services/       IAdbClient（adb 进程）/ IApkParser（aapt 进程）/ IApkSource（APK 来源）
   ↓
工具层                      本机 adb.exe + aapt.exe
```

M1.1 / 1.2 在此骨架上增加的服务（均不反向依赖 UI）：

- `AutoUpdateService`：后台轮询 `adb devices`，按监听 / 定时触发，复用 `InstallService` 执行；防抖、任务互斥、灰度拦截（`AutoCanaryCount`）都在此层；通过事件向 UI 回传日志、安装结果、设备新增与状态变化
- `TaskCoordinator`：统一「任务忙」计数（手动安装 / 自动更新推送进入 scope），网络 ADB 后台重连与界面按钮读取它决定让路；`AutoUpdateService` 与 `NetworkAdbService` 双向互斥，避免 `adb connect` / `disconnect` 与正在进行的安装撞车
- `NetworkAdbService`：`network-adb.json` 目标持久化 + 后台 reconcile（退避 5→60 秒）+ USB 一键转无线 + Android 11+ 配对 / mDNS 端口轮换跟随 + 局域网扫描批量发现；破坏性操作在任务忙时拒绝
- `LanScanner`（N3）：枚举本机 /24 网段、纯函数展开待探测地址、小并发 TCP 探测（可注入 probe + 进度回报），不经 adb
- `AdbOutputParser`：adb 文本输出的纯函数解析层（connect / tcpip / usb / Wi‑Fi IP / route src / pair / mDNS 服务），隔离不同 platform-tools 版本差异
- `VersionChecker` + `ApkSelection`：`LatestPerPackage` 选每包最新版，`VersionChecker` 并发比对在线设备已装版本，输出 `VersionCheckRow`（落后 / 最新 / 未安装 / 未知）
- `ApkRepository`：仓库文件 `apk-repository.json` 的读写、元数据缓存、按目录增量同步
- `RepositoryWatcher`：`FileSystemWatcher` 监听已配置 APK 目录，防抖后回调 UI 做增量同步
- `InstallFailureDiagnoser`：把 adb 输出中的错误码 / 连接问题翻译成「原因 + 建议」，包在 `InstallService` 的失败结果里
- `DeviceLabelStore`（1.5.0）：`device-labels.json` 读写设备别名 / 分组 / 标签，按 serial → 硬件序列号解析并迁移主键；`Changed` 事件让 UI 只重绘标注列。型号 / Android 版本由 `MainForm.EnrichDevicePropsAsync` 后台限流读 `getprop` 增量补齐，`DeviceLabelForm` 负责编辑
- `AutoUpdateStatus`（1.6.0）：不可变运行态快照（模式 / 上次完成 / 本轮结果 / 下次预计 / 是否推送中），由 `AutoUpdateService.GetStatus()` 产出，状态栏与托盘菜单共用同一份数据源，格式化逻辑是纯函数
- `StartupManager`（1.6.0）：开机自启命令构造 / 解析（纯函数）+ `HKCU\...\Run` 读写，`--tray` 参数让程序静默驻留托盘；不写 HKLM、不需要管理员
- `HistoryRowFilter`（1.6.0）：历史页关键字过滤的纯函数（跨列匹配、不改变原数据）
- 托盘 / 菜单（1.6.0，UI 层）：`MainForm` 内 `NotifyIcon` + 右键菜单、`MenuStrip` + `ProcessCmdKey` 按焦点列表派发快捷键；`Program` 挂 `ThreadException` / `UnhandledException` / `UnobservedTaskException` 写 `error.log` 并回主界面日志

## 三条核心决策

1. **GUI 不调用脚本，而是移植核心逻辑**。脚本的 Bash 特性（关联数组 / mktemp / wait -n）让 GUI 解析终端输出既拿不到实时进度，又难取消任务。脚本保留在 `archive/` 作为行为参考，两者共用 `apks/` 目录和 `install-history.csv` 格式。

2. **设备状态用定时轮询**。沿用脚本 `--watch` 的思路：每 3 秒扫一次 `adb devices`，对比 serial 集合算出"新增 / 拔出"。Android USB 插拔没有轻量事件 API，轮询最稳。

3. **长任务全异步**。`adb install` 和 `aapt dump badging` 都可能卡住，放进后台任务 + 超时保护，UI 通过事件更新进度条和日志。并发数用信号量控制（对应脚本的 `-j`）。1.5.1 起 `RefreshDevices` 与硬件序列号探测同样全异步 + 4 并发限流，UI 线程不再 `GetAwaiter().GetResult()`；状态栏以「进度 N/Total + 连续进度条」承接逐条 `InstallResult`，告警独立成可点击标签。

## 数据模型

- `DeviceInfo`：serial、state、model、androidVersion
- `ApkInfo`：path、packageName、versionCode、versionName、launchActivity、sizeBytes
- `ApkRepositoryEntry`：仓库文件条目（path、来源 Directory/Manual、大小与元数据缓存）；由 `ApkRepository` 维护 `apk-repository.json`
- `InstallResult`：serial、apkName、status（Ok/Skip/Fail/Will）、message、timestamp（失败时 message 含原因与建议）
- `VersionCheckRow`：版本看板行（设备、包名、已装 / 最新 versionCode、状态）

`InstallStatus` 的四种状态与脚本输出口径一致：Ok=装成功，Skip=同版本跳过，Fail=失败，Will=干跑预览。

## 关键坑（实现时必须处理）

1. Android 默认拒绝降级安装，回滚要先卸载再装旧包（会丢数据，需警告）。
2. 覆盖安装要求签名一致，换签名会失败——当前通过 `InstallFailureDiagnoser` 给出明确原因；安装前预检（M2 签名校验）尚未实现。
3. `aapt` 输出末尾 `compileSdkVersionCodename='9'` 会让包名正则贪婪匹配成 "9"，必须锚定 `^package: name='...'` 解析。
4. 设备重启 / 刷机后 ADB 授权失效，需重新在设备上点"允许"，UI 要识别 unauthorized 状态并提示。

## 扩展性边界（设计评审结论）

评审从六个维度审视了扩展性，区分「真扩展点」与「有意收敛的天花板」。结论是：**该有的抓手已在骨架中，不该有的保持最小，不额外抽象。**

### 已具备的五个抓手

| 维度 | 现状 | 扩展路径 |
|---|---|---|
| 界面替换 | UI → 服务单向依赖 | 换 Web/CLI 只换 UI 层，服务层直接复用 |
| 外部进程适配 | `IAdbClient` / `IApkParser` 接口 | 可 mock、可替换实现 |
| 配置 | `appsettings.json` 外置 | 路径/并发/开关不改代码 |
| 设备通道 | `DeviceInfo.Serial` 不假设 USB | 网络 ADB 的 serial 是 `ip:port`，模型层不用动，加发现服务即可 |
| 状态语义 | `InstallStatus` 四态 | 统计/历史/灰度共用口径 |

### 已补的抽象：IApkSource

- **决策**：M1 就加入 `IApkSource`，当前实现 `LocalDirectoryApkSource`（扫本地目录）。
- **理由**：安装源是唯一一处「现在不用、将来一定会变」的边界——1.1 定时更新若支持在线拉包，没有这层就要回头改 `InstallService`。成本仅一个接口 + 一个实现，收益是未来零改动。
- **职责划分**：`IApkSource` 回答「从哪拿 APK」，`IApkParser` 回答「APK 是什么」，两者由 `InstallService` 组合。

### 明确不做（避免过度设计）

| 维度 | 决策 | 原因 |
|---|---|---|
| 持久化抽象（`IHistoryStore`） | 暂不做，直写 CSV | 几十台量 CSV 够用，且与脚本历史格式兼容；真要换 SQLite 时加接口成本很低 |
| 设备发现（网络 ADB / mDNS） | N2/N3 已落地 | 印证了「新增发现服务而非重构」：`INetworkAdbClient` 加方法 + `LanScanner` / `MdnsService`，`DeviceInfo.Serial` 与安装链路零改动 |
| 任务队列持久化 | M4 规模化再做 | 信号量并发对几十台足够；上百台才需要队列防中断丢失 |
| 跨平台 | 不做 | 服务层是纯 .NET 可复用，WinForms 锁 Windows 但符合「Windows 原生 GUI」定位 |

一句话：**换界面、换通道已铺路；换安装源已补 `IApkSource`；换存储/规模化是未来事，现在不预支复杂度。**
