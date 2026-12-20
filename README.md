# APK 批量安装器

Windows 原生 GUI 工具，通过 USB ADB 批量安装 APK 到多台安卓设备（手机 / 盒子 / 掌机）。

适用于自己玩的设备：不 root、不装设备端 App、不依赖网络 ADB，插上 USB 即可批量装。

## 功能状态

| 里程碑 | 内容 | 状态 |
|---|---|---|
| M1 基础可用 | 设备列表、APK 仓库、批量安装、同版本跳过、并发、干跑/强制/自启、四维统计、历史 CSV、回滚 | ✅ 已实现 |
| M2 自动更新 | 插入自动装、定时窗口、版本落后看板、灰度发布 | 1.1 计划 |
| M3 运维增强 | 批量卸载/清数据/强停、批量 Shell、设备信息、分组标签、签名校验 | 后续 |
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

1. 把要装的 APK 放进 `apks/` 目录（或点"浏览"选目录）；也可以**直接从资源管理器把 .apk 拖进「APK 仓库」列表**——只记录路径、不移动文件，拖进来的路径保存在 `appsettings.json` 的 `ExtraApkPaths`，重启后仍在。右键列表可移除选中项或清空额外添加。勾选「扫描子目录」可递归扫描目录及拖入文件夹里的所有 .apk。
2. 插上 USB 设备（需开启 USB 调试并在设备上点"允许"），点"刷新设备"。
3. 勾选目标设备和要装的 APK，设置并发数（默认 1 最稳）。
4. 需要时勾选选项：强制重装 / 跳过版本检测 / 干跑预览 / 装完自启。
5. 点"开始安装"，底部"日志"实时输出每台结果，"统计"页给四维汇总，"历史"页可追溯。
6. 回滚：勾选旧版 APK → 点"回滚（先卸载）"→ 确认数据丢失警告。

行为与归档脚本一致：同版本自动跳过、个别失败不影响其他设备、CSV 历史格式兼容。

## 依赖

- `adb.exe`：本机 `platform-tools`
- `aapt.exe`：Android SDK build-tools

程序会先自动探测常见安装位置（common_tools / Android SDK）。如果换机器后探测不到，点主界面右上角「设置」填写真实路径即可；留空表示恢复自动探测。设置页还会显示"当前解析"的实际路径，并可用「检测」按钮验证 adb/aapt 是否可执行。

设置保存在 exe 同目录的 `appsettings.json`，也可以直接编辑该文件。

## 历史

项目的初版是一个 Bash 脚本，已归档到 `archive/adb-apk-batch.sh`，作为行为参考：GUI 的安装逻辑与它保持一致（同版本跳过、四维统计、失败跳过等）。样例历史数据在 `archive/install-history.sample.csv`。
