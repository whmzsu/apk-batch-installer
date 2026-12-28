# 变更记录

## [未发布] — 体验审视修复

- **设备勾选状态刷新后保留**：`刷新设备`（F5 / 按钮）重建列表时按序列号还原此前勾选，用户手动取消勾选的设备不再被重新全勾上；新出现的设备默认不勾，离线设备始终不勾，避免误装。新增 `DeviceSelection` 纯数据规则 + 5 项单测
- **专属应用图标**：生成「多台设备 + 向下安装箭头」主题 `app.ico`，作为 exe 图标与托盘图标（单文件发布同样生效，取不到时回退系统默认图标）
- **三栏宽度可左右拖动**：原 `TableLayoutPanel` 固定 28/32/40 百分比改为两层垂直 `SplitContainer`（设备 | APK | 任务控制），拖动分隔条即时调整宽度并同步重算列宽自适应；`DeviceColumnPercent` / `ApkColumnPercent` 持久化到 `appsettings.json`，窗口缩放按比例保持，两侧最小尺寸随 DPI 缩放

## [1.6.0] — P2 打磨 + 系统托盘 / 开机自启

兑现 1.5.1 暂缓的 P2 打磨项，并把原 M4 的托盘常驻 / 开机自启提前落地；服务层仍不依赖 UI。

### 界面与交互
- **菜单栏与快捷键**：新增 文件 / 选择 / 设备 / 仓库 / 视图 / 帮助 菜单，把右键里的批量操作全部暴露出来（全选、全不选、反选、按分组勾选、隐藏设备、删除条目、恢复隐藏等），按焦点列表（设备 / APK）统一由 `ProcessCmdKey` 派发；`Ctrl+A` / `Ctrl+Shift+A` / `Ctrl+I` / `F5` / `Ctrl+O` / `Ctrl+R` / `F6` / `F1`；文本框获得焦点时 `Ctrl+A` 仍是选中文本，不抢键
- **底部面板可拖拽 / 折叠**：原固定 `Height=270` 改为 `SplitContainer`，分隔条可上下拖，折叠后主区全屏；高度持久化到 `BottomPaneHeight`（默认 210，限制 120–600）；`视图` 菜单与 `F6` 可切换
- **ToolTip 与语义澄清**：近义按钮（扫描目录 / 刷新仓库 / 刷新设备）加说明；目录输入框离开时保存不再静默，状态栏给出反馈
- **设置页布局修复**：原 3 列布局被右侧说明列（最长 354px）撑宽，中间输入列仅 144px，14 个复选框被裁成 136px 宽。改为 2 列：复选框 / 分组标题跨列，标签列 160px，输入框与按钮同一嵌套行，对话框高度按工作区钳制、可最大化；逐控件检查裁切数为 0
- **失败明细与历史可读性**：统计页「失败明细」由整段拼进「名称」列改为 序列号 / APK / 原因 分列显示；新增 `HistoryRowFilter` 给历史页加关键字过滤，输入即筛、Tab 标题显示匹配数
- **自动更新运行态**：新增 `AutoUpdateStatus` 快照（模式、上次完成时间、本轮结果、下次预计、是否推送中），状态栏显示「上次 12:30 成功18/跳过2/失败0 · 下次 13:00」，托盘菜单 / ToolTip 显示完整明细

### 系统托盘与开机自启
- **托盘常驻**：`NotifyIcon` + 右键菜单（自动更新状态、显示主界面、监听模式开关、立即检查更新、设置、退出）；最小化 / 点关闭收进托盘（可分别关闭），后台自动更新不中断；双击托盘恢复；`--tray` 启动时直接驻留托盘不弹主窗
- **气泡通知**：自动更新完成 / 有失败 / 灰度拦截时弹气泡（可在设置关闭）
- **开机自启**：新增 `StartupManager`，写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`（免管理员），命令 `"<exe路径>" --tray`，含路径引号与参数解析工具；设置页可开关
- **运行期健壮性**：`Program` 挂 `ThreadException` / `UnhandledException` / `UnobservedTaskException`，把完整堆栈写到 exe 同目录 `error.log`（512 KB 封顶）并在主界面日志区留红字，不再弹出原始「继续 / 退出」对话框

### 测试
- 新增 `StartupManagerTests`、`AutoUpdateStatusTests`、`HistoryRowFilterTests`，并补 `AppSettings` 托盘字段持久化与边界测试
- 全量 176 → **192 项通过**；最小 WinForms 工程复核设置页 / 主界面无裁切

### 文档
- README / ROADMAP / ARCHITECTURE / 工作流说明同步（顺带修掉工作流说明里残留的 1.5.0 示例）；版本号 1.5.1 → 1.6.0

## [1.5.1] — 用户旅程与 UI/UE 修复（P0 + P1）

按「整体用户旅程」审视结果，只修影响使用与反馈的六处，P2 打磨项与功能增强均未纳入。改动全部在 UI 层，服务层与数据格式不变。

### P0
- **设备刷新不再冻结界面**：`MainForm.RefreshDevices` 原在 UI 线程对 `ListDevicesAsync` / `DeduplicateTransportsAsync` 使用 `GetAwaiter().GetResult()`，后者还会对每台在线 USB 设备串行跑 `adb shell getprop ro.serialno`（12 秒超时）。改为 `async void` + `await`，硬件号探测按 4 并发限流并批量回填缓存；新增 `_refreshingDevices` 防重入，刷新期间禁用「刷新设备」
- **设置页按钮常驻**：`SettingsForm` 的「确定 / 取消」原在 `AutoScroll` 表格的最后一行（内容约 1138 逻辑像素、客户区约 880），鼠标必须滚到底才能保存。改为独立 `Dock=Bottom` 按钮条；`OnLoad` 按 `Screen.WorkingArea` 钳制窗体尺寸，并开启最大化

### P1
- **空状态引导**：设备列表与 APK 列表为 0 行时显示引导文字（检查 USB 调试 / 添加目录或拖入 APK）；空状态覆盖层同样绑定拖放事件，首次入库不会「拖不进去」
- **状态栏拆分**：`UpdateAutoStatus` 精简为自动更新状态 / 仓库自动刷新 / 无线计数；未授权与「找不到 adb / aapt」改为独立告警标签，后者可点击直接打开设置，不再被长句截断
- **安装进度反馈**：状态栏新增「进度 N/Total」与连续进度条，逐条结果递增；开始时显示「正在安装：X 台 × Y 个」，取消时显示「正在取消…」并禁用取消按钮，结束 / 取消 / 出错均复位
- **任务面板自适应布局**：`SetupTaskPanel` 由硬编码 `Left/Top/Width` 改为 `TableLayoutPanel`（`AutoSize` + `Dock=Top`，外层 `AutoScroll`），三个按钮按 32/20/48 加权分列、说明文字自动换行；窄窗口与高缩放下不再裁切

### 验证
- 编译 0 警告 0 错误，全量 **176/176 通过**（UI 层改动，无新增单测）
- 最小 WinForms 工程实测三种窗口尺寸（980×620 / 1180×760 / 1400×900）：`clippedButtons=0`；设置页「确定」无需滚动即可见且窗体不超出工作区；空状态提示、状态栏各标签与进度条可见性符合预期

### 文档
- README / ROADMAP / 工作流说明同步；版本号 1.5.0 → 1.5.1

## [1.5.0] — 设备别名 / 分组 / 标签（M2 首项）

几十台设备靠 adb 序列号认不出谁是谁，本次加入本机标注，并把 adb 型号读取补齐。

### 新增
- **标注数据**：`Models/DeviceLabel`（Serial / HwSerial / Model / Alias / Group / Tags）与 `Services/DeviceLabelStore`，持久化到 `device-labels.json`（原子写 + 损坏 `.corrupt` 备份，与 `network-adb.json` 同风格）；`AppSettings.DeviceLabelFile` 可改路径
- **别名自动取型号**：`adb shell getprop ro.product.model` / `ro.build.version.release` 原本只给网络设备读元数据，USB 设备的「型号 / Android」两列一直空白。新增 `MainForm.EnrichDevicePropsAsync` 后台限流并发（4）补读，回 UI 线程增量刷新行、不重置勾选；别名留空即自动显示型号，也可点「用型号填充」改成自定义名字
- **端口/通道跟随**：标注以 adb serial 为主键，另存硬件序列号；`Resolve` 先按 serial 再按硬件号，Android 11+ 无线调试端口轮换或 USB↔无线切换后仍能认出同一台设备并自动迁移主键
- **界面**：设备列表改为「序列号 / 状态 / 别名·型号 / 分组·标签 / Android」5 列，悬停提示给出别名、型号、分组、标签、硬件序列号与序列号
- **对话框**：`Views/DeviceLabelForm` —— 单台设别名、分组、标签；勾选多台时批量覆盖分组与标签（各自别名保留）；「用型号填充」「清除选中设备标注」；分组下拉可选已有或填新分组
- **按分组勾选**：设备列表右键新增「按分组勾选」动态子菜单，只勾选该组在线设备，便于按分组批量安装 / 灰度；另有「编辑别名 / 分组 / 标签...」入口，任务忙时拒绝打开
- 标注变化时只重绘设备行的相关列（`Changed` 事件 → `RefreshDeviceLabelColumns`），不重建列表、不动勾选状态

### 测试
- 新增 `DeviceLabelStoreTests` 15 项：DisplayName 回退、分组标签文本、Normalize/ParseTags、持久化往返、损坏备份、无效条目、大小写不敏感查找、硬件号兜底、端口迁移、整体替换/删除、Groups/Tags 排序去重、Changed、Clone
- 另用最小 WinForms 工程验证对话框布局：5 列总宽 784 = 客户区宽度，全部按钮/标签无裁切，带设备进入时别名框自动启用
- 全量 161 → **176 项通过**

### 文档
- README / ROADMAP / ARCHITECTURE / 工作流说明同步；版本号 1.4.2 → 1.5.0

## [1.4.2] — 修复高缩放下「扫描子目录」文字被裁

### 修复
- APK 面板底部操作行把 `_chkRecursive` 放在 `AutoSize` 列里并设 `Dock=Fill`，两者会互相按最小宽度收敛：列宽只够显示勾选框 +「扫描子」，后面的「目录」被裁掉（实测列宽 112px，控件 104px，而完整显示需 126px）
- 改为 `AutoSize=true` + `Anchor=Left`（不拉伸、垂直居中），第一列用 `PreferredSize.Width + Margin + 4` 固定为 138px，余下宽度仍全给「扫描目录」按钮；列宽随字体/文本自动计算，不写死估算常数
- 最小复现验证：修复前 `checkWidth=104 < preferred=126`（裁切），修复后 `checkWidth=126 = preferred=126`（完整）

- 版本号 1.4.1 → 1.4.2

## [1.4.1] — 历史 CSV 长期运行可靠性修复

长期挂着定时窗口巡检时，`install-history.csv` 会无上限增长（每条「同版本跳过」都写一行，30 台 × 5 包 × 30 分钟一轮 ≈ 7200 行/天），而历史页用 `ReadAll()` 一次全量载入，文件一大就会卡死界面；同时 adb 多行错误输出会让一条 CSV 记录跨多个物理行，读回来错乱。本版修掉这两处，不新增功能。

### 修复
- **自动更新的「跳过」不写历史**：`InstallService` 增加可选参数 `recordSkipHistory`（默认 `true`），`AutoUpdateService` 传 `false`；成功与失败仍照常记录，手动安装的跳过记录不受影响。这是 CSV 写入量的主要来源
- **CSV 换行转义**：`HistoryService.Quote` 把 `\r\n` / `\r` / `\n` 转成字面 `\n`，保证「一条记录 = 物理一行」；解析时还原成空格，表格单元格保持单行可读。列格式与归档脚本仍兼容
- **历史页只加载尾部**：新增 `HistoryService.ReadRecent`（默认 2000 条），从文件尾部按 8KB 块倒扫、不把整个文件读进内存，返回 `HistoryPage(Rows, Truncated)` 标记是否还有更早记录；`MainForm.LoadHistory` 改用它，Tab 标题在截断时显示「历史（最近 2000 条）」。更早的记录完整保留在 CSV 里，可用 Excel 等工具查看
- 倒扫解码时去掉 UTF-8 BOM 并丢弃文件中的不完整首行，避免表头被误判为数据行 / 中文半个字乱码

### 测试
- `HistoryServiceTests` 新增 5 项（换行转义与物理行数、尾部读取顺序与截断、无截断、空文件、中文长文本倒扫完整性）
- `InstallServiceTests` 新增 2 项（`recordSkipHistory` 开/关）、`AutoUpdateServiceTests` 新增 2 项（自动更新不写跳过、失败仍写历史）
- 全量 152 → **161 项通过**

### 取舍
- 未做按月分文件：会改变 `HistoryFile` 配置语义并割裂已有历史连续性；尾部读取 + 源头减量已解决卡顿，收益更大而风险更低

- 版本号 1.4.0 → 1.4.1

## [1.4.0] — 网络 ADB N2（Android 11+ 配对 + mDNS）与 N3（局域网扫描）+ 线上发版

### 新增：N2 Android 11+ 无线调试配对与 mDNS 端口跟随
- `INetworkAdbClient` 新增 `PairAsync`（`adb pair`）与 `ListMdnsServicesAsync`（`adb mdns services`）；`AdbClient` 实现并带 12s / 8s 超时，mDNS 不可用（旧版 adb / Windows 防火墙）时降级为空列表
- `AdbOutputParser` 新增纯函数 `ParsePair` / `ParseMdnsServices`：按 token 特征兼容不同 platform-tools 的列顺序，识别 `_adb-tls-connect._tcp` / `_adb-tls-pairing._tcp`，去重并忽略其它 mDNS 广播
- 新增 `Models/MdnsService`（服务类型 / 实例名 / 地址 / 端口）与 `Services/NetworkAdbResults.cs`（配对、mDNS、扫描结果记录）
- `NetworkAdbService` 新增 `DiscoverMdnsAsync` / `PairAsync` / `ConnectMdnsAsync` / `ConnectMdnsServiceAsync`；配对成功后按实例名 + 同 IP 匹配 connect 服务（配对端口 ≠ 连接端口），`adb connect` 并保存为 `Source=Pair`；mDNS 不可用时给「手动添加」兜底指引
- **端口轮换自动跟随**：后台 reconcile 按独立 `NetworkMdnsPollSeconds`（默认 30 秒）轮询 mDNS，同 IP 的 `Pair`/`Mdns` 目标端口变化时改写端口、清理旧端口 adb 条目并落盘；新发现的连接服务自动添加为 `Source=Mdns` 目标。在线目标不动，避免误切正在使用的链路
- **N3 局域网扫描批量发现**：新增 `Services/LanScanner`（枚举本机活动网卡 /24、纯函数展开待探测地址、小并发 TCP 探测、可注入 probe、进度回报）；`NetworkAdbService` 新增 `ProbeLanAsync`（只探测不改状态）与 `AddScannedTargetsAsync`（逐台 `adb connect` 并保存 `Source=Scan`）
- 所有新操作走 `_gate` 与统一任务忙信号，安装/自动更新进行中拒绝；扫描默认关闭，须在设置里显式开启且手动点击才执行
- `NetworkAdbForm` 重排为三个选项卡：「手动添加 / USB 初始化」「Android 11+ 配对 / mDNS」（服务列表 + 连接选中 / 一键连接全部 + 手填配对地址/6 位码）「局域网扫描 (N3)」（端口、开始扫描、全选、连接并添加勾选），保留原有已保存设备列表与忙时拦截
- 设置新增 `NetworkMdnsAutoConnect`(true) / `NetworkMdnsPollSeconds`(30) / `NetworkScanEnabled`(false) / `NetworkScanTimeoutMs`(300) / `NetworkScanConcurrency`(64)，`Normalize` 钳制，设置页增加对应区块

### 新增：GitHub Actions 线上发版
- `.github/workflows/ci.yml`：push/PR/手动触发 → 还原 → Release 编译 → 152 项单测 → `dotnet publish` → 上传 CI 预发布 exe 与测试结果
- `.github/workflows/release.yml`：push `v*` 标签或手动填版本号 → 编译测试 → `-p:Version` 发布单文件 exe → 生成 `SHA256SUMS.txt`、附配置模板 → `gh release create --generate-notes` 线上建 Release 并上传资产（`contents: write` + `GITHUB_TOKEN`）
- `.github/workflows/README.md` 说明触发方式与发版步骤；本地 `tools/publish.ps1` 保留作离线开发用

### 测试
- `NetworkAdbTests` 新增 30 项：pair / mDNS 输出解析、配对成功与失败路径、无效输入、mDNS 不可用手填兜底、忙碌拒绝、一键连接全部、后台 mDNS 自动添加与端口轮换落盘、轮询间隔、mDNS 关闭、`LanScanner` 网段展开与注入式探测、扫描开关/忙碌/结果、批量添加与错误行、N2/N3 设置默认值与钳制；测试 122 → 152 项全部通过

### 文档
- README / ROADMAP / `docs/NETWORK_ADB.md` / `docs/ARCHITECTURE.md` 同步 N2 / N3 与线上发版流程

- 版本号 1.3.1 → 1.4.0

## [1.3.1] — 可靠性与交付链修复（项目审视后的三件事 + P1/P2 欠账）

### 修复
- **统一「任务忙」信号**（新增 `Services/TaskCoordinator`）：手动安装 / 自动更新推送进入 scope 登记忙，`NetworkAdbContext.IsBusy` 改为读它；`AutoUpdateService` 新增 `isNetworkBusy` 检查，`NetworkAdbService` 新增 `IsOperating`，两套后台循环双向互斥（此前自动更新推送时网络重连仍会 connect/disconnect）
- **安装期间禁止切断网络设备**：`SetBusy` / `UpdateBusyControls` 统一按 `_manualBusy / _repoBusy / _taskBusy` 计算控件可用性，新增禁用「网络设备...」「刷新仓库」与 APK 拖拽；`NetworkAdbForm` 的添加 / 批量添加 / 转无线 / 重连 / 断开 / 切回 USB / 移除在忙时弹窗拦截；`NetworkAdbService` 的 `DisconnectTargetAsync` / `RemoveTargetAsync` / `SwitchToUsbAsync` 也在服务层加防御
- **aapt 解析移出 UI 线程**：`LoadRepository` / `ScanDirectories` / `RefreshRepository` / `SyncRepositoryFromWatcher` / `AddDroppedApks` 改为 `async` + `Task.Run`（结果回 UI 线程刷新），解析期间用 `_repoBusy` 守卫并禁用会改动仓库的操作，期间到达的目录变动排队到解析结束后补做；`BuildAutoContext` 改读 `RefreshApkView` 算好的 `_autoApks` 快照，避免后台线程与文件同步并发读可变列表
- **自动更新不再重复跑 aapt**：`InstallService` 新增可选 `preParsedApks`，`AutoUpdateService.RunTargetsAsync` 直接复用 `ctx.Apks`（仓库缓存里已解析好的每包最新 APK）
- **回滚重复卸载**：卸载从「设备 × APK」内层循环提到 `RunAsync` 的设备维度（每台只卸载一次，且在所有安装任务启动前完成）；干跑不再真的卸载
- **`ApkRepository.Load` 损坏容错**：与 `network-adb.json` 对称，反序列化失败时先备份为 `.corrupt` 并按空仓库启动，不立即覆盖原文件；`LoadWarning` 在界面日志提示
- **移除硬编码本机路径**：`AppSettings.ResolveTool` 改为按 `ANDROID_HOME` / `ANDROID_SDK_ROOT` 环境变量 + 默认 SDK 位置探测 adb / aapt（与 README 描述一致），不再含作者机器绝对路径
- **后台服务 Dispose 等待 loop 退出**后再释放 gate / CTS，避免后台仍使用已释放资源
- **发布链**：`csproj` 的 `appsettings.json` 增加 `CopyToPublishDirectory="Never"`（publish 不再覆盖用户配置）；新增 `tools/publish.ps1` 一键完成「编译 → 测试 → 关闭占用进程 → 备份用户配置 → 发布 → 恢复配置」，首次发布自动补模板；建立 GitHub Release 资产，README 的快速开始链接可用
- 版本号 1.3.0 → 1.3.1

### 测试
- 新增 `TaskCoordinatorTests`（6 项：进入/退出、嵌套、重复释放、Changed 只在 0↔非 0 触发、处理器异常不破坏计数、并发计数）、`InstallServiceTests` 3 项（回滚每台只卸载一次、干跑不卸载、预解析不重复调 parser）、`ApkRepositoryTests` 1 项（损坏文件备份）、`AutoUpdateServiceTests` 2 项（网络操作忙让路且不消耗 pending、coordinator 推送期间忙）、`NetworkAdbTests` 4 项（忙时拒绝断开/切回 USB/移除、IsOperating）；测试 106 → 122 项全部通过

## [1.3.0] — 网络 ADB（N1）

### 新增
- **网络 ADB 服务**（`Services/NetworkAdbService` + `NetworkAdbContext` + `NetworkAdbStore` + `Models/NetworkAdbTarget`）：已保存网络设备存放在 exe 同目录 `network-adb.json`（原子写入，损坏自动备份 `.corrupt` 并按空列表启动）；后台每 `NetworkReconnectIntervalSeconds`（默认 15 秒）reconcile 已保存设备：不在线且已启用 → `adb connect`，失败按 5/10/20/40/60 秒退避，连续失败 3 次提示可能已重启；`offline` 残留先 `adb disconnect`；`unauthorized` 不重试；安装/卸载进行中让路；已隐藏或停用不重连；连接成功记录 `LastSeenUtc / HwSerial / Model`
- **网络设备管理对话框**（`Views/NetworkAdbForm`，主界面设备面板新增「网络设备...」按钮，设备右键菜单也可打开）：
  - **手动添加（IP + 端口）**：「添加设备」按钮立即保存并尝试连接；「批量添加」支持多行粘贴（每行 `ip:port`，不带端口用左侧端口，`#` 注释），逐行校验并汇总错误
  - **USB 一键转无线**：选择在线 USB 设备与端口 → 确认安全提示 → 读取 Wi‑Fi IP / 硬件序列号 → `adb tcpip` → `adb connect`（重试 3 次）→ 保存并提示可拔线
  - 已保存设备列表：勾选启用/停用自动重连、立即重连、断开（停用重连）、切回 USB 模式（`adb usb` 并停用重连）、移除（断开并删除记录）；显示地址、名称/型号、状态（在线/连接中/等待重试/未授权/已停用）、最后在线；悬停显示硬件序列号/型号/失败原因/下次重试时间
- **`AdbClient` 网络能力**（新增 `INetworkAdbClient`）：`ConnectAsync` / `DisconnectAsync` / `TcpipAsync` / `UsbAsync` / `GetWifiIpAsync` / `GetHardwareSerialAsync`；新增 `AdbOutputParser` 纯函数解析 adb 输出（connect 失败时返回码也可能为 0，按文本判定；Wi‑Fi IP 优先 wlan/eth 并回退 `ip route get`、`getprop dhcp.wlan0.ipaddress`）
- **主界面整合**：设备列表无线设备状态显示「在线·无线 / 离线·无线」、ToolTip 显示管理提示、型号从目标记录补齐；状态栏显示「无线设备: N 在线/M 已保存」；自动更新/监听/定时/灰度对无线设备直接生效；隐藏无线设备时停用自动重连、恢复隐藏时重新启用；同一设备同时 USB+无线在线时按硬件序列号折叠为一行（优先 USB）；网络设备安装超时单独默认 300 秒（`AdbClient` 按 serial 自动选择，USB 仍 120 秒）
- **设置**：新增 `NetworkReconnectIntervalSeconds`（15）、`NetworkTcpipPort`（5555）、`NetworkInstallTimeoutSeconds`（300）并在设置页增加「网络 ADB」区块；`Normalize` 做范围钳制
- 版本号 1.2.0 → 1.3.0

### 测试
- 新增 `NetworkAdbTests`（43 项）：地址解析/网络序列号识别、adb 输出解析（connect / tcpip / usb / Wi‑Fi IP / route src）、`NetworkAdbStore` 持久化/重复合并/损坏备份、`NetworkAdbService` 连接与元数据记录、退避 5/10/20/40/60 与成功重置、offline 残留清理、忙碌让路、停用不重连、未授权不重试、立即重连、断开/恢复隐藏、移除、切回 USB、USB 一键转无线成功/无 IP/tcpip 失败/连接重试 3 次/忙碌、设置默认值与钳制；测试 63 → 106 项全部通过

## [1.2.0] — M1.1 使用体验增补

### 新增
- **APK 目录变动自动刷新仓库**（`Services/RepositoryWatcher` + `AppSettings.AutoRefreshRepository`，默认开）：对已配置的 APK 目录（按「扫描子目录」递归）挂 `FileSystemWatcher`，`.apk` 新增/修改/删除/重命名事件经 1.5 秒防抖后，按当前目录做一次 `SyncDirectories` 增量同步并刷新界面与仓库文件；非 APK 文件变动忽略；删除子目录等整体变动也会同步；安装进行中触发的变动延后到安装结束再同步；设置页「默认选项」新增开关
- **安装失败原因记录**（`Services/InstallFailureDiagnoser`）：失败结果的 Message 在 adb 原始输出后追加「原因：……；建议：……」，覆盖 `INSTALL_FAILED_*` / `INSTALL_PARSE_FAILED_*` 常用错误码（签名不一致、版本降级、存储不足、架构不匹配、系统限制 USB 安装、用户取消、校验超时等）以及设备离线/未授权/找不到/超时/连接中断等连接类问题；未收录错误码保留原码提示；日志、统计「失败明细」、历史 CSV「详情」同步带出
- **未授权设备提示**：设备列表状态列显示「在线 / 未授权·点允许 / 离线」，未授权行橙色高亮 + 鼠标悬停说明（提示在手机/平板上点「允许 USB 调试」并勾选「始终允许」），每台只写一次日志，刷新完成状态栏与常驻状态栏提示未授权台数；`AutoUpdateService` 新增 `DeviceStateChanged` 事件，监听/定时轮询时自动把未授权/离线设备及其后续状态变化同步到设备列表（授权后自动变为在线并进入防抖更新，无需手动刷新）
- 设备列表列宽调整为 序列号 140 / 状态 140 / 型号 75 / Android 55（比例自适应）
- 版本号 1.1.0 → 1.2.0

### 测试
- 新增 `RepositoryWatcherTests`（新增 .apk 触发、非 APK 忽略、临时文件重命名为 .apk 触发）、`InstallFailureDiagnoserTests`（14 项映射/兜底/保留原文）、`InstallServiceTests` 失败消息含原因建议、`AutoUpdateServiceTests` 未授权状态只通知一次且状态变化再通知、`AppSettingsTests` 自动刷新默认值与持久化；测试 43 → 63 项全部通过

## [1.1.0] — M1.1 自动更新

### 新增
- 自动更新引擎 `Services/AutoUpdateService`（+ `AutoUpdateContext` / `AutoUpdateRunResult`）：后台轮询 `adb devices`，支持监听模式与定时窗口，复用 `InstallService`（同版本跳过、写历史、失败不阻塞）
  - 监听模式：新在线设备先经防抖等待（默认 5 秒等授权/就绪）再更新；设备掉线清理状态、重插再次触发；失败不自动重试；已隐藏设备（`IgnoredDeviceSerials`）跳过；手动安装任务进行中自动让路（不消耗待办，下轮补上）
  - 定时窗口：启用后完整等待一个间隔（默认 30 分钟），到点对全部可见在线设备检查更新
  - 灰度发布：设备数超过 `AutoCanaryCount` 时先推 N 台，灰度批无失败才继续剩余设备，有失败立即停止全量推送
  - 事件回传：日志（Info/Ok/Warn/Error）、逐条安装结果、新设备发现（界面增量加设备行）、轮次完成（刷新历史与状态栏）
- 自动更新目标选择 `ApkSelection.LatestPerPackage`：仓库中每个包只取 `versionCode` 最高的 APK，排除解析失败条目，同版本按修改时间/路径稳定排序
- 版本落后看板：「版本看板」Tab + `VersionChecker`（默认 4 并发）对比在线设备与仓库最新版本，状态分 落后 / 最新 / 未安装 / 未知；支持「检查版本」与「更新落后设备」（仅对落后项安装，二次确认，完成后自动复查）
- 设置页新增「自动更新」区块：监听开关、轮询秒数、插入后等待秒数、定时开关与分钟数、灰度每批台数、自动更新装完自启、自动更新干跑；`AppSettings` 新增 `AutoWatchEnabled / AutoWatchDebounceSeconds / AutoScheduleEnabled / AutoScheduleMinutes / AutoCanaryCount / AutoUpdateLaunch / AutoUpdateDryRun`，`Normalize` 做范围钳制（`WatchIntervalSeconds` 复用为监听轮询间隔）
- 主界面状态栏常驻显示自动更新状态（监听/定时/灰度/干跑），设置保存后自动更新循环立即按新配置重启
- 公共 `ListApkSource`（原 MainForm 私有类移入 `Services/IApkSource.cs`），版本看板与自动更新共用
- 版本号升至 1.1.0

### 测试
- 新增 `ApkSelectionTests`（每包最新、排除解析失败、包名忽略大小写）、`VersionCheckerTests`（落后/最新/未安装/未知/离线跳过）、`AutoUpdateServiceTests`（防抖、重插拔、忽略设备、手动互斥、定时周期、灰度拦截/放行、同版本跳过、空仓库）、`AppSettingsTests` 自动更新字段持久化与钳制；测试 27 → 43 项全部通过

## [Unreleased] — M1 基础可用

### 新增
- 初始化 .NET 8 WinForms 工程骨架（solution / src / tests / docs / tools / archive）
- APK 目录支持多个：配置改为 `ApkDirectories` 列表（旧版单 `ApkDirectory` 读取时自动迁移，保存时不再写出旧字段）；顶部目录栏改为多行文本框（一行一个目录，可直接手填/增删行）并新增「添加目录...」按钮追加文件夹；「扫描目录」按全部配置目录同步，`ApkRepository.SyncDirectories` 合并去重扫描，目录来源条目仅在某目录被移出列表（或文件被删）时清理，手动条目保留
- APK 仓库独立文件持久化（`Models/ApkRepositoryEntry` + `Services/ApkRepository`）：条目统一存入 exe 同目录 `apk-repository.json`（路径、来源 Directory/Manual、大小/修改时间与包名/版本缓存），文件未变化时命中缓存不再调用 aapt；首次启动自动从当前 APK 目录导入一次，旧版 `appsettings.json` 的 `ExtraApkPaths` 自动迁移；启动/保存设置只加载仓库文件，不再全量扫描
- 「扫描目录」只同步当前选定目录的目录来源条目（新增/更新/移除），手动添加条目不受影响；顶部「重新扫描」改为「刷新仓库」：仅校验失效文件并刷新变化元数据，不重新枚举目录、不恢复已移除条目
- 拖拽添加/移除仓库条目改为增量更新列表并写仓库文件，不再触发全量扫描；右键菜单统一为「从仓库移除条目（保留文件）」和「删除条目并删除文件（永久，二次确认）」，目录来源与手动添加条目一视同仁；ListView 右键先选中光标下条目
- APK 列表右键菜单新增「全选 / 全不选 / 反选」批量设置勾选状态；高亮（鼠标选中行）与勾选（复选框）删除分开：「删除高亮条目（保留文件）」「删除高亮条目并删除文件（永久）」只作用于高亮行，「删除勾选条目（保留文件）」「删除勾选条目并删除文件（永久）」只作用于勾选条目，两者互不回退；按当前有无条目/勾选/高亮分别启停；批量移除条目（>1）时二次确认
- 设备列表右键菜单（对齐 APK 列表）：全选（在线设备）/ 全不选 / 反选 / 删除高亮设备 / 删除勾选设备 / 恢复已隐藏设备；「删除」仅把序列号写入 `appsettings.json` 的 `IgnoredDeviceSerials` 并在本机列表隐藏（不卸载、不断开设备），刷新设备后仍不显示，状态栏提示隐藏数量，可一键恢复
- 数据模型：DeviceInfo / ApkInfo / InstallResult / InstallOptions / InstallSummary
- 服务接口：IAdbClient / IApkParser / IApkSource
- 服务实现：AdbClient / ApkParser / LocalDirectoryApkSource / InstallService / HistoryService / ProcessRunner / AppSettings
- WinForms 主界面：设备列表 / APK 仓库 / 任务控制 / 日志-统计-历史 Tab / 回滚
- 设置对话框「设置」：集中管理 adb/aapt 路径、历史文件、默认并发数与默认选项；支持浏览选文件、恢复自动探测、检测工具可用性；保存后写回 exe 同目录 appsettings.json 并立即生效
- APK 仓库支持鼠标拖拽：从资源管理器拖入 .apk 文件或文件夹，只记录路径不移动文件；路径写入 `appsettings.json` 的 `ExtraApkPaths`，重启后保留；右键菜单可移除选中项或清空额外添加。安装按勾选 APK 的 Path 走，拖入的包与目录扫描的包行为一致
- 「扫描子目录」勾选框：APK 仓库按钮行可切换递归扫描，影响目录扫描和拖入文件夹；状态存 `ScanSubdirectories`，设置页同步提供默认值；扫描源 `LocalDirectoryApkSource` 增加 `recursive` 参数
- APK 列表新增「大小」列：`ApkInfo.SizeBytes/SizeText` 从文件系统读取并格式化为 B/KB/MB/GB（文件不存在显示 `-`），不依赖 aapt
- APK 列表新增「绝对路径」列：显示每个 APK 的完整路径，支持点击列头按路径排序，纳入列宽比例自适应
- 「绝对路径」列排序修正：不再整串比较路径（分隔符与字符混排会把不同目录打散），改为先按所在目录排序、同一目录内再按文件名排序
- APK 列表 5 列支持点击列头排序：升序/降序切换，表头显示 ▲/▼；versionCode 与大小按数值排序，其余按字符串忽略大小写；重新扫描后保持当前排序
- 修复设置页点「确定」后 APK 目录被重置：浏览/手填目录时只改 `_apkDir` 未写回 `_settings.ApkDirectory`，设置页克隆旧配置再保存导致覆盖；现在切换目录即写回并保存，打开设置页前再同步一次
- 单元测试：统计聚合、CSV 读写、配置保存与克隆
- 归档初版 Bash 脚本与样例历史数据

### 修复
- 设置页保存/APK 仓库增删触发不必要的全量扫描与元数据重解析：改为仓库驱动，只在目录扫描时同步目录条目、只解析新增/变化文件
- 高 DPI 缩放支持：`SetHighDpiMode` 调用顺序错误（原在 `EnableVisualStyles` 之后，被运行时忽略），改为前置并升级到 `PerMonitorV2`
- 窗体设 `AutoScaleMode = Dpi`，控件布局/列宽随缩放自适应
- 移除硬编码字号（微软雅黑 9F / Consolas 9F），改为继承系统字体，避免高缩放下文字偏小
- 新增 `app.manifest` 声明 DPI 感知与 supportedOS（DPI 部分由代码 API 接管，避免 WFAC010 警告）
- 150% 缩放（DPI=144）实测验证：进程感知模式为 `PER_MONITOR_AWARE_V2`
- 布局错乱：弃用嵌套 `SplitContainer`（`SplitterDistance` 在窗体未定尺寸时设置失效），改 `TableLayoutPanel` 三列（260/300/百分比），实测三栏无重叠无溢出
- adb/aapt 找不到：GUI 进程不继承 Git Bash PATH 且 `~/bin/adb` 是 shell 脚本无法直接执行；`AppSettings` 增加真实 exe 自动探测（common_tools/SDK 常见位置），状态栏显示实际 adb
- 启动卡死：构造函数同步调用 adb 触发 sync-over-async + SynchronizationContext 死锁（窗口无法创建）；`ProcessRunner`/`AdbClient` 全链路加 `ConfigureAwait(false)`，实测窗口正常显示
- 控件重叠：顶部栏绝对定位使标签被输入框盖住、面板 `Padding+Dock=Top` 标题使标题与内容表头/“任务控制”与“选项”重叠；顶部栏改 TableLayoutPanel（AutoSize+百分比列），面板标题改独立行（标题行/内容行/按钮行分离）。实例化真实 MainForm 反射校验各控件坐标无重叠
- 列宽自适应：设备/APK 列表列宽改为按面板可用宽度等比分配（新增 `ListViewColumnSizer`），撑满面板无横向滚动条；用户拖动列分隔线后记住新比例，窗口缩放时保持。三栏布局从固定宽度改百分比（28/32/40），使窗口缩放时各栏同比伸缩
- 顶部目录栏输入框与「浏览...」「重新扫描」按钮高低不齐：统一改为 `Dock=Fill` + 相同左右边距，去掉绝对 Width/Height，DPI 缩放下仍对齐
- 设置页「当前解析」长路径显示不全：`Label` 在 `AutoSize=false` 下超长文本被裁且行高不足；改为只读多行 `TextBox`（自动换行 + 垂直滚动），行高从 64 加到 110，窗体高度同步加大
- 设置页三个显示问题：①「恢复自动探测」原先把输入框清空，现在改为把探测到的实际路径直接填进去；②「检测」也会把当前解析出的路径回填到输入框，方便确认后保存；③ 标签列 AutoSize 测量不准导致「adb.exe 路径:」被裁成「adb.exe 路」，改固定列宽；④「当前解析」用 `\n` 导致 aapt/历史连在一行，改 `Environment.NewLine`

### 设计
- 补 `IApkSource` 抽象（安装源扩展点），架构文档新增「扩展性边界」一节
- 里程碑：M2 自动更新拆到 1.1，首版仅 M1

## 0.1.0 — 初版脚本（已归档）

- Bash 脚本 `adb-apk-batch.sh`：批量安装、版本检测、并发、统计、历史、监听、回滚、自启
- 详见 `archive/adb-apk-batch.sh`
