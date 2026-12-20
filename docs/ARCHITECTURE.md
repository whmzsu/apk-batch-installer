# 架构设计

## 技术选型

- **框架**：C# WinForms (.NET 8, LTS)
- **发布**：单文件 self-contained exe，双击即用，无需装 .NET 运行时
- **外部依赖**：本机 `adb.exe` + `aapt.exe`，通过进程调用，不引入第三方库

选择 WinForms 的理由：真 Windows 原生控件，托盘 / 拖拽 / 进度条自然；单文件发布比 PyInstaller 干净（无杀毒误报、启动快）。

## 分层

```
UI 层       Views/          设备面板 / APK 仓库 / 任务控制 / 日志统计
   ↓
服务层      Services/       设备发现 / 版本检测 / 安装调度 / 历史记录
   ↓
适配层      Services/       IAdbClient（adb 进程）/ IApkParser（aapt 进程）/ IApkSource（APK 来源）
   ↓
工具层                      本机 adb.exe + aapt.exe
```

## 三条核心决策

1. **GUI 不调用脚本，而是移植核心逻辑**。脚本的 Bash 特性（关联数组 / mktemp / wait -n）让 GUI 解析终端输出既拿不到实时进度，又难取消任务。脚本保留在 `archive/` 作为行为参考，两者共用 `apks/` 目录和 `install-history.csv` 格式。

2. **设备状态用定时轮询**。沿用脚本 `--watch` 的思路：每 3 秒扫一次 `adb devices`，对比 serial 集合算出"新增 / 拔出"。Android USB 插拔没有轻量事件 API，轮询最稳。

3. **长任务全异步**。`adb install` 和 `aapt dump badging` 都可能卡住，放进后台任务 + 超时保护，UI 通过事件更新进度条和日志。并发数用信号量控制（对应脚本的 `-j`）。

## 数据模型

- `DeviceInfo`：serial、state、model、androidVersion
- `ApkInfo`：path、packageName、versionCode、versionName、launchActivity
- `ApkRepositoryEntry`：仓库文件条目（path、来源 Directory/Manual、大小与元数据缓存）；由 `ApkRepository` 维护 `apk-repository.json`
- `InstallResult`：serial、apkName、status（Ok/Skip/Fail/Will）、message、timestamp

`InstallStatus` 的四种状态与脚本输出口径一致：Ok=装成功，Skip=同版本跳过，Fail=失败，Will=干跑预览。

## 关键坑（实现时必须处理）

1. Android 默认拒绝降级安装，回滚要先卸载再装旧包（会丢数据，需警告）。
2. 覆盖安装要求签名一致，换签名会失败——M2 加入签名校验。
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
| 设备发现（网络 ADB / mDNS） | 1.1+ 再做 | serial 已通用，届时是「新增发现服务」而非重构 |
| 任务队列持久化 | M4 规模化再做 | 信号量并发对几十台足够；上百台才需要队列防中断丢失 |
| 跨平台 | 不做 | 服务层是纯 .NET 可复用，WinForms 锁 Windows 但符合「Windows 原生 GUI」定位 |

一句话：**换界面、换通道已铺路；换安装源已补 `IApkSource`；换存储/规模化是未来事，现在不预支复杂度。**
