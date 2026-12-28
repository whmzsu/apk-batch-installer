# APK 批量安装器

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D4)
![License](https://img.shields.io/badge/license-MIT-green)
[![CI](https://github.com/whmzsu/apk-batch-installer/actions/workflows/ci.yml/badge.svg)](https://github.com/whmzsu/apk-batch-installer/actions/workflows/ci.yml)
[![Release](https://github.com/whmzsu/apk-batch-installer/actions/workflows/release.yml/badge.svg)](https://github.com/whmzsu/apk-batch-installer/actions/workflows/release.yml)

**Windows 原生 GUI 工具：通过 USB / 网络 ADB 把 APK 批量安装、定期更新到多台安卓设备。**

面向「自己维护几十台设备」的场景（手机、平板、电视盒子、掌机）：不 root、不装设备端 App，插上 USB 就能批量装，也可以插一次 USB 初始化后转为无线（网络 ADB）继续安装与自动更新；支持插入自动装、定时巡检、版本落后看板和灰度发布，日常扩容和发版基本不用逐台手工点。

## 功能一览

- **批量安装**：多设备并发（默认 1，最稳）、同版本自动跳过、单台失败不影响其余设备、干跑预览、强制重装、跳过版本检测、装完自动启动 App
- **APK 仓库**：多目录（一行一个）、扫描子目录、拖拽入库（只记路径不移动文件）、JSON 持久化与元数据缓存、文件变动自动刷新、大小/路径排序、右键批量操作
- **设备管理**：在线 / 未授权 / 离线状态、未授权橙色提示与操作引导、隐藏干扰设备、全选 / 反选；**别名（留空自动用 adb 读到的型号）/ 分组 / 标签**与按分组批量勾选
- **网络 ADB（无线调试）**：手动添加 IP + 端口（支持批量粘贴）、USB 一键转无线、已保存设备后台自动重连（退避 5→60 秒）、切回 USB、同设备 USB/无线折叠去重；Android 11+ 无线调试配对 + mDNS 随机端口自动跟随、局域网 5555 扫描批量发现
- **自动更新**：监听插入自动装、定时窗口巡检、版本落后看板、灰度发布（灰度批零失败才全量）；状态栏展示上次完成 / 本轮结果 / 下次预计
- **结果可追溯**：四维统计（总计 / 按设备 / 按 APK / 失败明细分列）、历史 CSV（支持关键字筛选）、实时日志
- **失败可读**：把 `INSTALL_FAILED_*` 等错误码与连接类问题翻译成「原因 + 建议」，写进日志、统计和历史
- **回滚**：勾选旧版 APK 先卸载再安装（带数据丢失二次确认）
- **原生体验**：高 DPI 缩放适配、列宽比例自适应且可手动拖动、设置页集中管理外部依赖、菜单栏 + 快捷键（全选 / 反选 / 刷新 / 折叠底栏）、底部面板可拖拽折叠、单文件 exe 双击即用
- **后台常驻**：系统托盘图标与右键菜单（自动更新状态、显示主界面、监听开关、立即检查、退出）、关闭 / 最小化收进托盘、气泡通知、开机自启（`--tray` 静默启动）

## 界面速览

主界面三栏 + 底部标签页；三栏之间的分隔条可左右拖动调整宽度（设备栏占比与 APK 栏占比自动持久化到 `appsettings.json`，窗口缩放时按比例保持）：

- **顶部菜单栏** —— 文件 / 选择 / 设备 / 仓库 / 视图 / 帮助；批量操作都有菜单入口，快捷键 `Ctrl+A` 全选、`Ctrl+Shift+A` 全不选、`Ctrl+I` 反选、`F5` 刷新设备、`Ctrl+O` 添加目录、`Ctrl+R` 刷新仓库、`F6` 折叠/展开底部面板、`F1` 关于
- **左：设备列表** —— 序列号 / 状态 / 别名·型号 / 分组·标签 / Android 版本，行首勾选框为操作对象；右键可全选、反选、按分组勾选、编辑别名/分组/标签、隐藏设备（不影响设备本身）。刷新设备（F5）会按序列号保留此前勾选，手动取消的设备不会被重新全勾上；新设备默认不勾，需手动勾选确认后再装
- **中：APK 仓库** —— APK 文件 / 包名 / 版本名 / versionCode / 大小 / 绝对路径，点表头排序；支持右键全选 / 反选 / 移除条目 / 删除文件
- **右：任务控制** —— 并发数、选项（强制重装、跳过版本检测、干跑、装完自启、监听模式）、开始安装 / 取消 / 回滚
- **设备面板底部** ——「刷新设备」与「网络设备...」按钮（三个选项卡：手动添加 / USB 初始化、Android 11+ 配对 / mDNS、局域网扫描；下方是已保存无线设备列表）
- **底部** —— 日志 / 统计 / 历史 / 版本看板，可拖动分隔条调整高度或折叠（`F6`）
- **顶部** —— APK 目录多行输入框、「添加目录...」「刷新仓库」「设置」
- **状态栏** —— 左侧操作结果，安装时显示「进度 N/Total」与进度条，中间为独立告警（未授权设备、找不到 adb/aapt 时可点开设置），右侧为自动更新 / 仓库 / 无线设备概要；设备或仓库为空时列表区会显示「下一步做什么」的引导
- 设备列表右键菜单还提供「添加/管理网络设备（IP + 端口）...」

## 环境要求

- Windows 10 / 11 x64
- `adb.exe`（Android platform-tools）—— 必需
- `aapt.exe`（Android SDK build-tools）—— 用于解析 APK 的包名 / 版本 / 启动 Activity；缺失时仓库条目的包名与版本显示为空，「同版本跳过」和「版本看板」不可用，但手动安装仍可进行
- 设备已开启「开发者选项 → USB 调试」，并在弹窗中信任本机

程序启动时会自动探测常见安装位置（PATH、`ANDROID_HOME`、`ANDROID_SDK_ROOT` 等）；找不到时到「设置」里填写实际路径，点「检测」可验证是否可执行，留空则恢复自动探测。

## 快速开始

1. **获取程序**：从 [Releases](https://github.com/whmzsu/apk-batch-installer/releases/latest) 下载 `ApkInstaller.exe`（单文件自包含，无需安装 .NET 运行时），放到任意目录双击运行；或按下方「开发」自行构建。
2. **准备 APK**：启动后把 `.apk` 拖进「APK 仓库」窗口，或在顶部填写 / 添加 APK 目录（默认 `apks/`，相对 exe 所在目录）。目录里的 APK 会被自动扫描，之后拷入 / 替换 / 删除也会自动同步。
3. **连接设备**：插上 USB 并在设备上点「允许 USB 调试」，点「刷新设备」。未授权的设备会以橙色「未授权·点允许」显示，在设备屏幕上允许后会自动变为在线。
4. **开始安装**：勾选目标设备和要装的 APK，按需调整并发数和选项，点「开始安装」。
5. **查看结果**：底部「日志」实时输出每台结果，「统计」页给出汇总与失败明细，「历史」页可追溯历次记录。

## 使用指南

### APK 仓库

仓库条目保存在 exe 同目录的 `apk-repository.json`（目录扫描来源与手动拖入来源一视同仁）：

- **APK 目录**：顶部多行文本框，**一行一个目录**，可直接手填，也可点「添加目录...」追加文件夹（不覆盖已有目录）。
- **扫描目录**：按全部已配置目录同步「目录来源」条目（新增 / 更新 / 移除）；某个目录从列表移除后只清理该目录的条目，手动添加的条目不受影响；勾选「扫描子目录」可递归。
- **拖拽添加**：从资源管理器把 `.apk` 文件或文件夹拖进「APK 仓库」，只记录路径、不移动文件。
- **目录变动自动刷新**（默认开，可在设置页关闭）：向已配置目录拷入 / 替换 / 删除 `.apk` 后约 1.5 秒防抖自动同步；安装进行中触发的变动会等安装结束后补一次同步；非 APK 文件变动忽略。
- **刷新仓库**：只校验文件存在并刷新变化过的元数据，不重新枚举目录、不恢复已移除条目。元数据有缓存，文件大小与修改时间没变时不会重复调用 aapt。
- **右键菜单**：「从仓库移除条目（保留文件）」或「删除条目并删除文件（永久，二次确认）」；全选 / 不选 / 反选针对「勾选状态」，与高亮选中行区分开。

### 设备管理

- 状态列显示「在线 / 未授权·点允许 / 离线」；未授权行橙色高亮，鼠标悬停有操作说明，每台设备首次发现时在日志中提示一次。
- 开启监听或定时后，轮询发现的新设备 / 未授权设备会自动更新到设备列表，授权后自动进入正常更新流程，无需手动刷新或重插。
- 右键菜单可全选、反选、删除所选（隐藏）。「删除」仅在本机隐藏该序列号（记入 `IgnoredDeviceSerials`），不会卸载 App 或断开设备；隐藏的设备可在设备列表右键菜单点「恢复已隐藏设备」恢复。

### 设备别名 / 分组 / 标签

设备列表右键「编辑别名 / 分组 / 标签...」打开对话框，标注保存在 exe 同目录的 `device-labels.json`。

- **别名自动取型号**：`adb shell getprop ro.product.model` 读到的机型（如 `SM-T500`）会作为默认显示名，无需手工录入；同一处还读 `ro.build.version.release` 填 Android 版本列。刷新设备与监听模式发现新设备时后台限流补读，读完增量刷新行、不改变已有勾选。想改成「前台-1」这类自定义名字，可点「用型号填充」后在别名框里改。
- **分组 / 标签**：分组可下拉选已有或填新分组，标签用逗号 / 空格 / 顿号分隔。勾选多台时批量**覆盖**分组与标签，各自别名保留；「清除选中设备标注」可一次清空。
- **按分组勾选**：右键「按分组勾选」子菜单只勾选该组在线设备，便于按分组批量安装或灰度。
- **端口轮换跟随**：标注另存硬件序列号（`ro.serialno`），Android 11+ 无线调试随机端口变化或 USB↔无线切换后仍能认出同一台设备并自动迁移记录。
- 悬停设备行可看到别名、型号、分组、标签、硬件序列号与 adb 序列号；标注变化只重绘相关列，不重建列表、不动勾选。

### 网络 ADB（无线调试）

入口：设备面板下方「网络设备...」按钮，或设备列表右键「添加/管理网络设备（IP + 端口）...」。适合「插一次 USB 初始化，之后拔线在局域网里用」，不要求设备 root。窗口顶部三个选项卡对应 N1 / N2 / N3，下方是已保存设备列表。

**① 手动添加 / USB 初始化（N1）**

- **手动添加（IP + 端口）**：填 IP 地址与端口（默认 `5555`），点「添加设备」立即保存并尝试连接；文本框可**批量粘贴**，每行一个 `ip:port`（不带端口时使用左侧端口，`#` 开头为注释），适合一次录入多台盒子/手机。
- **USB 一键转无线**：选择一台在线 USB 设备与端口，点「开启网络调试」（先弹安全确认）：读取 Wi‑Fi IP 与硬件序列号 → `adb tcpip <端口>` → `adb connect <IP>:<端口>`（失败重试 3 次）→ 保存。成功后 USB 会断开，可以拔线。

**② Android 11+ 配对 / mDNS（N2）**

无需插 USB 即可接入现代手机，且能自动跟上随机端口：

- 设备打开「开发者选项 → 无线调试 → 使用配对码配对设备」，屏幕给出**配对 `ip:端口` 与 6 位配对码**。
- 点「刷新 mDNS 服务」列出局域网内的 `_adb-tls-connect._tcp`（连接服务）与 `_adb-tls-pairing._tcp`（配对服务）；也可直接「连接选中服务」或「一键连接全部」。
- 在上行填入配对地址与 6 位码，点「配对并连接」：程序执行 `adb pair`，再从 mDNS 找同实例的**连接服务**（配对端口 ≠ 连接端口，且每次开关无线调试都会变）→ `adb connect` → 保存为 `Source=Pair`。若 Windows 防火墙拦了 mDNS 或 adb 太旧，会提示在设备无线调试页面查看端口并用「手动添加」兜底。
- **端口轮换自动跟随**（`NetworkMdnsAutoConnect`，默认开）：后台每 `NetworkMdnsPollSeconds`（默认 30 秒）轮询一次 mDNS，同 IP 的配对/mDNS 目标端口变化时自动改写端口、清理旧 adb 条目并落盘；新发现的连接服务自动加入并连接。

**③ 局域网扫描（N3）**

- 先在「设置 → 网络 ADB」勾选「允许局域网扫描」（默认关）；扫描**只在显式点「开始扫描」时执行**，不会后台自动发起。
- 只扫本机活动网卡所在 `/24` 的指定端口（默认 5555），小并发 TCP 探测（默认超时 300ms、并发 64），最多 1024 个地址；结果列出来后可全选/反选，点「连接并添加勾选」逐台 `adb connect` 并保存为 `Source=Scan`。
- 仅建议在可信局域网使用；跨网段 / 公网不做。

**通用**

- **自动重连**：后台每 `NetworkReconnectIntervalSeconds`（默认 15 秒）检查已保存设备；掉线或 `offline` 残留先清理再重连，失败按 5 / 10 / 20 / 40 / 60 秒退避；连续失败 3 次提示「设备可能已重启，请用 USB 重新开启网络调试」。安装/卸载任务进行中时重连与配对/扫描/连接操作一律让路。
- **已保存网络设备列表**：勾选 = 启用自动重连；可「立即重连」「断开」「切回 USB 模式」「移除」。鼠标悬停可看来源、硬件序列号、型号、最后在线时间、失败原因与下次重试时间。
- **与现有功能的关系**：无线设备与 USB 设备在同一设备列表里，支持批量安装、版本看板、监听模式、定时窗口、灰度发布与历史记录；状态列显示「在线·无线 / 离线·无线」，状态栏显示「无线设备: N 在线 / M 已保存」。同一台设备同时插 USB 又连无线时，按硬件序列号折叠为一行并优先保留 USB。
- **隐藏语义**：在设备列表删除（隐藏）一台无线设备会同时停用它的自动重连；「恢复已隐藏设备」时重新启用。
- **注意**：传统 `tcpip 5555` 为明文无认证，同局域网任何人都可控制设备；Android 11+ 无线调试配对走 TLS，更安全。设备重启后传统 tcpip 模式会回到 USB，需要重新插 USB 开启（不依赖 root 时无解）；Android 11+ 则靠 mDNS 自动跟随端口。详见 [docs/NETWORK_ADB.md](docs/NETWORK_ADB.md)。

### 批量安装

- 并发数默认 1（最稳）；多台时可用信号量并发，单台失败不会阻塞其他设备。
- **同版本跳过**：设备上已安装的 `versionCode` 与待装版本相同时跳过（勾选「强制重装」或「跳过版本检测」则不跳过）；设备上版本更高时不会自动降级，正常尝试安装并由系统拒绝，失败详情会说明「版本降级」。
- **干跑**：只输出「将安装 / 将跳过」结果并写历史，不实际执行 adb 安装。
- **装完自动启动 App**：安装成功后通过 `am start` 拉起启动 Activity。
- 安装失败时记录原始输出与原因说明（见下方「失败原因」）。

### 自动更新

在「设置 → 自动更新」中开启，也可直接在主界面选项里勾选「监听模式（插上设备自动装）」：

- **监听模式**：每 `WatchIntervalSeconds`（默认 3 秒）轮询 `adb devices`；插入新设备后等待 `AutoWatchDebounceSeconds`（默认 5 秒，等授权 / 系统就绪）仍在线则自动检查并更新。拔掉重插会再次触发；失败不自动重试；手动安装进行中时自动让路。
- **定时窗口**：每隔 `AutoScheduleMinutes`（默认 30 分钟）对全部可见在线设备检查一次更新。
- **灰度发布**：在线设备超过 `AutoCanaryCount` 台时先推 N 台，灰度批无失败才推剩余设备，出现失败立即停止全量；0 表示关闭。
- **更新目标**：仓库中每个包名 `versionCode` 最高的 APK（解析失败的不参与）；同一包名留存的旧版只用于回滚，不会参与自动更新和手动勾选安装。
- **安全口径固定**：同版本跳过、不自动降级、不强制重装；可选「自动更新装完自启」与「自动更新干跑」。
- 逐条结果带 `[自动更新]` 前缀写入日志和 `install-history.csv`，状态栏常驻显示自动更新状态。
- 注意：监听 / 定时需要程序保持运行，关闭窗口后停止。

**版本看板**（底部 Tab）：点「检查版本」对比所有可见在线设备与仓库每包最新版本的 `versionCode`，列出 落后 / 最新 / 未安装 / 未知；「更新落后设备」只对落后项安装（二次确认），完成后自动复查。

### 回滚

勾选旧版 APK → 点「回滚（先卸载）」→ 确认数据丢失警告。Android 默认拒绝降级安装，所以回滚会先卸载再装旧包，**应用数据会丢失**。

### 失败原因

安装失败时，结果的「详情」在 adb 原始输出后追加「原因：……；建议：……」，日志、统计「失败明细」、历史 CSV 同步带出。覆盖常用的 `INSTALL_FAILED_*` / `INSTALL_PARSE_FAILED_*` 错误码（签名不一致、版本降级、存储不足、架构不匹配、系统限制 USB 安装、用户取消、校验超时等）以及未授权 / 离线 / 找不到设备 / 超时 / 连接中断等连接类问题；未收录的错误码会原样标出并给通用建议。

### 历史记录

`install-history.csv` 与归档脚本同格式（时间/结果/设备/包名/版本码/版本名/APK/详情）。手动安装的 成功 / 失败 / 跳过 都会记录；**自动更新每轮巡检产生的「同版本跳过」不写入**（否则长期定时运行会让文件迅速膨胀），成功与失败仍照常记录。adb 多行输出在写入时转义换行，保证一条记录占一个物理行。

底部「历史」页只从文件尾部读取最近 **2000 条**，不把整个 CSV 载入内存；文件更大时 Tab 标题会显示「历史（最近 2000 条）」，更早的记录仍完整保留在文件里，可直接用 Excel 等工具查看。

### 系统托盘与开机自启

默认开启托盘常驻：点窗口「×」或最小化会收进右下角系统托盘，后台监听 / 定时自动更新照常运行；双击托盘图标恢复主界面。

- **托盘右键菜单**：自动更新状态与运行态明细、显示主界面、监听模式开关、立即检查更新、设置、退出
- **真正退出**：用托盘菜单「退出」（或菜单栏「文件 → 退出」/ 关掉设置里的托盘开关）
- **气泡通知**：自动更新完成、出现失败或灰度拦截时提示
- **开机自启**：在设置页勾选后写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`（免管理员），登录后以 `--tray` 静默启动只留托盘图标
- 不需要托盘时，在「设置 → 系统托盘 / 开机自启」里关闭「启用托盘常驻」

### 设置

主界面右上角「设置」可配置：adb / aapt 路径（含检测与恢复自动探测）、APK 目录相关、扫描子目录、目录变动自动刷新、历史 / 仓库文件位置、并发数、默认选项、自动更新全部参数、网络 ADB（重连间隔、转无线端口、无线安装超时、mDNS 自动连接与轮询、局域网扫描开关与探测参数）、系统托盘 / 开机自启（启用托盘、最小化收进托盘、关闭收进托盘、气泡通知、开机自启）。设置保存在 exe 同目录的 `appsettings.json`，保存后立即生效；设置页底部的「当前解析」显示实际使用的 adb / aapt / 仓库文件完整路径。

## 数据与配置

所有运行时文件都位于 exe 同目录（已加入 `.gitignore`）：

| 文件 | 说明 |
|---|---|
| `appsettings.json` | 设置；首次运行自动生成，也可手工编辑 |
| `apk-repository.json` | APK 仓库条目与元数据缓存（路径、来源 Directory/Manual、大小、修改时间、包名、版本） |
| `install-history.csv` | 安装历史，与归档脚本格式兼容；自动更新的「跳过」不写入，历史页只显示最近 2000 条 |
| `network-adb.json` | 已保存的网络设备（host / port / 自动重连开关 / 硬件序列号 / 型号 / 最后在线）；损坏时自动备份为 `.corrupt` 并按空列表启动 |
| `device-labels.json` | 设备别名 / 分组 / 标签（含硬件序列号与型号缓存）；损坏时同样备份 `.corrupt` 并按空列表启动 |
| `error.log` | 未处理异常兜底记录（完整堆栈，512 KB 封顶；正常运行时不会生成或增长） |

`appsettings.json` 主要字段：

| 字段 | 默认 | 说明 |
|---|---|---|
| `AdbPath` | `adb` | adb 路径；留空或 `adb` 走自动探测 |
| `AaptPath` | 空 | aapt 路径；留空自动探测 |
| `ApkDirectories` | `["apks"]` | 扫描的 APK 目录列表 |
| `ScanSubdirectories` | `false` | 是否递归扫描子目录 |
| `AutoRefreshRepository` | `true` | APK 目录变动时自动同步仓库 |
| `RepositoryFile` | `apk-repository.json` | 仓库文件路径（相对 exe 或绝对路径） |
| `HistoryFile` | `install-history.csv` | 历史 CSV 路径 |
| `DeviceLabelFile` | `device-labels.json` | 设备别名 / 分组 / 标签文件（相对 exe 或绝对路径） |
| `Jobs` | `1` | 并发安装数 |
| `WatchIntervalSeconds` | `3` | 监听轮询间隔（秒） |
| `ForceReinstall` / `SkipVersionCheck` / `DryRun` / `LaunchAfterInstall` | `false` | 主界面默认选项 |
| `IgnoredDeviceSerials` | `[]` | 设备列表中隐藏的设备序列号 |
| `AutoWatchEnabled` | `false` | 监听模式开关 |
| `AutoWatchDebounceSeconds` | `5` | 插入设备后的等待秒数 |
| `AutoScheduleEnabled` / `AutoScheduleMinutes` | `false` / `30` | 定时窗口开关与间隔 |
| `AutoCanaryCount` | `0` | 灰度每批台数，0=关闭 |
| `AutoUpdateLaunch` / `AutoUpdateDryRun` | `false` | 自动更新装完自启 / 干跑 |
| `NetworkReconnectIntervalSeconds` | `15` | 网络设备后台重连检查周期（秒） |
| `NetworkTcpipPort` | `5555` | USB 一键转无线默认端口 |
| `NetworkInstallTimeoutSeconds` | `300` | 网络设备安装超时（秒）；USB 仍为 120 秒 |
| `NetworkMdnsAutoConnect` | `true` | N2：后台 mDNS 发现与随机端口自动跟随 |
| `NetworkMdnsPollSeconds` | `30` | N2：mDNS 轮询间隔（秒） |
| `NetworkScanEnabled` | `false` | N3：允许局域网扫描（默认关，手动点才执行） |
| `NetworkScanTimeoutMs` | `300` | N3：单地址 TCP 探测超时（毫秒） |
| `NetworkScanConcurrency` | `64` | N3：探测并发上限 |
| `TrayEnabled` | `true` | 启用托盘常驻（最小化 / 关闭收进托盘，后台继续） |
| `MinimizeToTray` / `CloseToTray` | `true` | 最小化时 / 点关闭按钮时收进托盘 |
| `TrayBalloonEnabled` | `true` | 自动更新完成 / 异常时弹气泡通知 |
| `RunAtStartup` | `false` | 开机自启（HKCU Run，`--tray` 静默启动） |
| `BottomPaneHeight` | `210` | 底部面板高度（拖拽后持久化，范围 120–600） |

## 已知限制

- 仅支持 Windows（WinForms）；网络 ADB 覆盖传统 `tcpip`、Android 11+ 无线调试配对 / mDNS、局域网 /24 扫描，不做跨网段 / 公网 / 远程中继。
- Windows 防火墙或旧版 platform-tools 可能拦/不支持 `adb mdns services`：配对可用手填兜底，端口跟随会失效，需手动改地址或重新配对。
- 网络设备重启后 adbd 回到 USB 模式，需要重新插 USB 开启网络调试。
- 监听 / 定时依赖程序保持运行（常驻托盘即可，可开机自启）；关闭托盘常驻后关窗即退出，后台任务中断。
- 不自动降级、不自动重试；回滚需手动操作并会清除应用数据。
- 同一包名存在多个版本时，安装仅取最新版本。
- 底部「历史」页只展示最近 2000 条记录（文件本身不裁剪）；自动更新的「同版本跳过」不写入历史。
- 部分国产 ROM 需要在开发者选项中额外打开「USB 安装」开关，否则会报 `INSTALL_FAILED_USER_RESTRICTED`。
- 定位为个人 / 小团队维护几十台自用设备，不提供多用户、权限体系或 REST API。

## 工程结构

```
.
├── src/ApkInstaller/           # 主程序（WinForms, .NET 8）
│   ├── Models/                 # 数据模型：DeviceInfo / ApkInfo / InstallResult / VersionCheckRow ...
│   ├── Services/               # 领域服务：AdbClient / ApkParser / ApkRepository / InstallService /
│   │                           #   AutoUpdateService / VersionChecker / RepositoryWatcher / InstallFailureDiagnoser ...
│   └── Views/                  # 窗体与界面辅助：MainForm / SettingsForm / 列表排序与列宽
├── tests/ApkInstaller.Tests/   # 单元测试（xUnit）
├── .github/workflows/          # CI（构建/测试/预发布产物）与 Release（线上发版）
├── docs/                       # 架构设计（ARCHITECTURE.md）、路线图、网络 ADB 设计
├── tools/publish.ps1           # 本地一键发布脚本（编译 → 测试 → 备份配置 → 发布 → 恢复配置）
├── archive/                    # 归档：初版 Bash 脚本及样例历史数据（行为参考）
└── CHANGELOG.md                # 变更记录
```

架构说明见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)，路线图见 [docs/ROADMAP.md](docs/ROADMAP.md)，版本变更见 [CHANGELOG.md](CHANGELOG.md)。

## 开发

前置条件：**.NET 8 SDK**。

```powershell
# 安装 SDK（推荐，需管理员）
winget install Microsoft.DotNet.SDK.8

# 或无管理员权限时安装到用户目录
iwr https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
./dotnet-install.ps1 -Channel 8.0 -Architecture x64 -InstallDir "$env:USERPROFILE\.dotnet"
```

构建、测试与发布：

```powershell
# 一条命令完成：编译 → 测试 → 备份 publish/appsettings.json → 发布 → 恢复配置
powershell -ExecutionPolicy Bypass -File tools/publish.ps1

# 或手动执行
dotnet build ApkInstaller.sln
dotnet test ApkInstaller.sln
dotnet publish src/ApkInstaller/ApkInstaller.csproj -c Release -o publish
```

`tools/publish.ps1` 会先关掉正在运行的 `ApkInstaller.exe`，发布前后备份 / 恢复 `publish/appsettings.json`（用户自己的 APK 目录配置），并在首次发布时补一份配置模板。`csproj` 中 `appsettings.json` 设置了 `CopyToPublishDirectory="Never"`，因此 `dotnet publish` 本身也不会覆盖用户配置。

发布产物是单文件自包含的 `publish/ApkInstaller.exe`，双击即可运行；GitHub Release 里的资产就是这个 exe。

### 线上构建与发版（GitHub Actions）

正式发版**在线上完成**，本地不上传 exe：

| 工作流 | 触发 | 结果 |
|---|---|---|
| [`.github/workflows/ci.yml`](.github/workflows/ci.yml) | push 到 `master` / PR / 手动 | 编译 → 192 项单测 → `dotnet publish`，上传 CI 预发布 exe 与测试结果 |
| [`.github/workflows/release.yml`](.github/workflows/release.yml) | push `v*` 标签，或 Actions 手动填版本号 | 编译测试 → 单文件 exe → `SHA256SUMS.txt` + 配置模板 → `gh release create --generate-notes` 创建 Release |

远端统一走 SSH（本环境 HTTPS 推送会连接重置 / 超时）：

```bash
# 首次配置；仓库当前已按此设置
git remote set-url origin git@github.com:whmzsu/apk-batch-installer.git
ssh -T git@github.com   # 应返回 "Hi whmzsu! You've successfully authenticated..."

git push origin master
git tag v1.6.0 && git push origin v1.6.0   # 触发线上发版
```

若某处仍写成 HTTPS 形式，可用 `git config --global url."git@github.com:".pushInsteadOf "https://github.com/"` 让推送自动改走 SSH（只影响 push，不影响 fetch / 下载）。

也可以在 Actions → Release → Run workflow 里填 `1.6.0`，工作流自动建 `v1.6.0` 标签并发版。版本号经 `-p:Version` 写进 exe 的 ProductVersion；`contents: write` 用仓库自带的 `GITHUB_TOKEN`，无需额外密钥。详见 [.github/workflows/README.md](.github/workflows/README.md)。

## 路线图

| 里程碑 | 内容 | 状态 |
|---|---|---|
| M1 基础可用 | 设备列表、APK 仓库、批量安装、同版本跳过、并发、干跑 / 强制 / 自启、四维统计、历史 CSV、回滚 | ✅ 已实现 |
| M1.1 自动更新 | 插入自动装（监听）、定时窗口、版本落后看板、灰度发布 | ✅ 已实现 |
| 1.2 体验增补 | 目录变动自动刷新仓库、失败原因说明、未授权设备提示 | ✅ 已实现 |
| 1.3 网络 ADB（N1） | 手动添加 IP+端口、USB 一键转无线、后台自动重连、切回 USB、无线标识与去重 | ✅ 已实现 |
| 1.3.1 可靠性修复 | 统一任务忙信号、后台解析 aapt 不卡界面、发布链与 Release、仓库损坏备份、回滚重复卸载 | ✅ 已实现 |
| 1.4 网络 ADB N2 / N3 | Android 11+ 配对 + mDNS 随机端口跟随、局域网 /24 扫描批量发现、GitHub Actions 线上发版 | ✅ 已实现 |
| 1.4.1 可靠性修复 | 自动更新的跳过不写历史、CSV 换行转义、历史页尾部读取（最近 2000 条） | ✅ 已实现 |
| 1.4.2 UI 修复 | 高缩放下「扫描子目录」文字裁切 | ✅ 已实现 |
| 1.5.0 设备标注 | 别名（自动取 adb 型号）/ 分组 / 标签、按分组勾选、硬件序列号跟随 | ✅ 已实现 |
| 1.5.1 UI/UE 修复 | 设备刷新异步化、设置页按钮常驻、空状态引导、状态栏告警拆分、安装进度、任务面板自适应 | ✅ 已实现 |
| 1.6.0 P2 + 托盘 | 菜单栏与快捷键、底栏拖拽折叠、失败明细分列、历史筛选、自动更新运行态、托盘常驻、气泡通知、开机自启、设置页布局修复 | ✅ 已实现 |
| M2 运维增强（剩余） | 批量卸载 / 清数据 / 强停、批量 Shell、设备信息面板、签名校验 | 后续 |
| M3 诊断可视化 | logcat、截图 / 投屏、审计日志（失败诊断已以轻量方式落地） | 后续 |
| M4 规模化与集成 | 托盘常驻 ✅（1.6.0 已实现）、多配置档案、REST API、远程中继 | 可选 |

「个人自用」场景的核心闭环与网络 ADB 三期（N1/N2/N3）均已完成；M2–M4 属于「有需要再做」的增强项，详见 [docs/ROADMAP.md](docs/ROADMAP.md) 与 [docs/NETWORK_ADB.md](docs/NETWORK_ADB.md)。

## 历史

项目初版是一个 Bash 脚本，已归档到 [archive/adb-apk-batch.sh](archive/adb-apk-batch.sh)，作为行为参考：GUI 的安装逻辑与它保持一致（同版本跳过、四维统计、失败跳过等），共用 `install-history.csv` 格式；样例数据见 `archive/install-history.sample.csv`。

## 许可

[MIT](LICENSE)
