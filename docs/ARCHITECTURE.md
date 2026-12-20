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
适配层      Services/       IAdbClient（adb 进程）/ IApkParser（aapt 进程）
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
- `InstallResult`：serial、apkName、status（Ok/Skip/Fail/Will）、message、timestamp

`InstallStatus` 的四种状态与脚本输出口径一致：Ok=装成功，Skip=同版本跳过，Fail=失败，Will=干跑预览。

## 关键坑（实现时必须处理）

1. Android 默认拒绝降级安装，回滚要先卸载再装旧包（会丢数据，需警告）。
2. 覆盖安装要求签名一致，换签名会失败——M2 加入签名校验。
3. `aapt` 输出末尾 `compileSdkVersionCodename='9'` 会让包名正则贪婪匹配成 "9"，必须锚定 `^package: name='...'` 解析。
4. 设备重启 / 刷机后 ADB 授权失效，需重新在设备上点"允许"，UI 要识别 unauthorized 状态并提示。
