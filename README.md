# APK 批量安装器

Windows 原生 GUI 工具，通过 USB ADB 批量安装 APK 到多台安卓设备（手机 / 盒子 / 掌机）。

适用于自己玩的设备：不 root、不装设备端 App、不依赖网络 ADB，插上 USB 即可批量装。

## 功能状态

| 里程碑 | 内容 | 状态 |
|---|---|---|
| M1 基础可用 | 设备列表、APK 仓库、批量安装、同版本跳过、并发、干跑/强制/自启、四维统计、历史 CSV、回滚 | ✅ 已实现 |
| M1.1 自动更新 | 插入自动装（监听）、定时窗口、版本落后看板、灰度发布 | ✅ 已实现 |
| M2 运维增强 | 批量卸载/清数据/强停、批量 Shell、设备信息、分组标签、签名校验 | 后续 |
| M4 诊断可视化 | 失败诊断、logcat、投屏、审计日志 | 后续 |
| M5 规模化集成 | 托盘常驻、多配置、REST API、远程中继 | 可选 |

详见 [docs/ROADMAP.md](docs/ROADMAP.md)。

## 工程结构

```
.
├── src/ApkInstaller/           # 主程序（WinForms）
│   ├── Models/                 # 数据模型：DeviceInfo / ApkInfo / InstallResult
│   ├── Services/               # 领域服务：AdbClient / ApkParser / 安装调度 / 历史
│   └── Views/                  # 窗体：MainForm / SettingsForm
├── tests/ApkInstaller.Tests/   # 单元测试（xUnit）
├── docs/                       # 设计文档
├── tools/                      # 构建/发布辅助脚本
├── archive/                    # 归档：初版 Bash 脚本及样例数据（参考用）
├── apks/                       # 运行时：把要装的 APK 放这里（gitignore）
├── apk-repository.json         # 运行时：APK 仓库条目与元数据缓存（gitignore）
└── install-history.csv         # 运行时：安装历史（gitignore）
```

架构说明见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

## 开发

前置条件：**.NET 8 SDK**。

- 推荐用 `winget install Microsoft.DotNet.SDK.8`（需管理员权限）。
- 若无管理员权限，用官方脚本装到用户目录（免提权）：
  ```bash
  # PowerShell
  iwr https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
  ./dotnet-install.ps1 -Channel 8.0 -Architecture x64 -InstallDir "$env:USERPROFILE\.dotnet"
  ```
  之后用 `$env:USERPROFILE\.dotnet\dotnet.exe` 代替 `dotnet`。

构建与测试：

```bash
dotnet build ApkInstaller.sln
dotnet test ApkInstaller.sln
```

发布单文件 exe（双击即用，无需装运行时）：

```bash
dotnet publish src/ApkInstaller -c Release -o publish
```

## M1 使用说明

1. **APK 仓库**由 exe 同目录的 `apk-repository.json` 维护，目录扫描和拖拽添加的条目一视同仁（首次启动会自动从当前 APK 目录导入一次，旧版 `ExtraApkPaths` 自动迁移过来）：
   - **APK 目录**：顶部多行文本框，**一行一个目录**，可直接手填，也可点「添加目录...」追加文件夹（不覆盖已有目录）；旧版单目录配置 `ApkDirectory` 会自动迁移为 `ApkDirectories`。
   - **扫描目录**：按**全部已配置目录**同步目录来源条目（新增 / 更新 / 移除），某个目录从列表移除后只清理该目录的条目，手动添加的 APK 不受影响；勾选「扫描子目录」可递归。
   - **拖拽添加**：从资源管理器把 `.apk` 文件或文件夹拖进「APK 仓库」，只记录路径不移动文件，增量写入仓库文件。
   - **右键菜单**：「从仓库移除条目（保留文件）」或「删除条目并删除文件（永久，二次确认）」，两类条目都可操作；「刷新仓库」只校验文件存在并刷新变化过的元数据，不重新枚举目录。
   - **目录变动自动刷新**（`AutoRefreshRepository`，默认开，可在设置页关闭）：往已配置的 APK 目录拷入 / 替换 / 删除 `.apk` 后，约 1.5 秒防抖后自动同步仓库（新增 / 更新 / 移除），不用再点「刷新仓库」；安装进行中触发的变动会等安装结束后自动同步。
   - 仓库文件缓存包名/版本/大小，仅在文件大小或修改时间变化时才重新调用 aapt 解析。
2. 插上 USB 设备（需开启 USB 调试并在设备上点"允许"），点"刷新设备"。设备列表里橙色「未授权·点允许」行表示还没在设备屏幕上点「允许 USB 调试」，鼠标悬停有说明，状态栏与日志也会提示；授权后（监听模式 / 刷新设备）会自动识别，无需重插。
3. 勾选目标设备和要装的 APK，设置并发数（默认 1 最稳）。
4. 需要时勾选选项：强制重装 / 跳过版本检测 / 干跑预览 / 装完自启。
5. 点"开始安装"，底部"日志"实时输出每台结果，"统计"页给四维汇总，"历史"页可追溯。
6. 回滚：勾选旧版 APK → 点"回滚（先卸载）"→ 确认数据丢失警告。

行为与归档脚本一致：同版本自动跳过、个别失败不影响其他设备、CSV 历史格式兼容。

**失败原因说明**：安装失败时，日志 / 统计「失败明细」/ 历史 CSV 的详情会保留 adb 原始输出，并追加「原因：……；建议：……」的人话说明（例如 `INSTALL_FAILED_UPDATE_INCOMPATIBLE` → 签名不一致，先卸载旧版或换同签名包；`INSTALL_FAILED_VERSION_DOWNGRADE` → 设备上版本更高；`INSTALL_FAILED_INSUFFICIENT_STORAGE` → 存储空间不足；设备离线/未授权/超时等连接问题也会归类）。

## M1.1 自动更新使用说明

在「设置」→「自动更新」区块开启：

- **监听模式**（`AutoWatchEnabled`）：轮询 `adb devices`（间隔 `WatchIntervalSeconds`，默认 3 秒）；插入新设备后等待 `AutoWatchDebounceSeconds`（默认 5 秒，等授权/系统就绪）仍在线则自动检查并更新。拔掉重插会再次触发；失败不会自动重试；手动安装任务进行中会自动让路。
- **定时窗口**（`AutoScheduleEnabled`）：每隔 `AutoScheduleMinutes`（默认 30 分钟）对所有在线设备检查一次更新。
- **灰度发布**（`AutoCanaryCount`）：超过 N 台时先推 N 台，灰度批全部无失败才推剩余设备，有失败立即停止全量推送；0=关闭。
- **自动更新目标**：APK 仓库里每个包名**版本最高**的那个 APK；解析失败的 APK 不参与；已隐藏的设备自动跳过。
- 行为固定为安全口径：同版本跳过、不自动降级/回滚、不强制重装；可选「自动更新装完启动 App」与「干跑（只记录不真装）」。
- 自动更新的逐条结果写入日志（带 `[自动更新]` 前缀）和 `install-history.csv`，状态栏实时显示当前自动更新状态。

**版本看板**（底部 Tab）：点「检查版本」对比所有可见在线设备与仓库每包最新版本的 `versionCode`，列出 落后 / 最新 / 未安装 / 未知；「更新落后设备」只对标记为落后的设备 × APK 执行安装（会二次确认），完成后自动重新检查。

## 依赖

- `adb.exe`：本机 `platform-tools`
- `aapt.exe`：Android SDK build-tools

程序会先自动探测常见安装位置（common_tools / Android SDK）。如果换机器后探测不到，点主界面右上角「设置」填写真实路径即可；留空表示恢复自动探测。设置页还会显示"当前解析"的实际路径（含仓库文件位置），并可用「检测」按钮验证 adb/aapt 是否可执行。

设置保存在 exe 同目录的 `appsettings.json`，APK 仓库条目保存在同目录的 `apk-repository.json`，也可以直接编辑这些文件。

## 历史

项目的初版是一个 Bash 脚本，已归档到 `archive/adb-apk-batch.sh`，作为行为参考：GUI 的安装逻辑与它保持一致（同版本跳过、四维统计、失败跳过等）。样例历史数据在 `archive/install-history.sample.csv`。
