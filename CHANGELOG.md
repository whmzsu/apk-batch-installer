# 变更记录

## [Unreleased] — M1 基础可用

### 新增
- 初始化 .NET 8 WinForms 工程骨架（solution / src / tests / docs / tools / archive）
- 数据模型：DeviceInfo / ApkInfo / InstallResult / InstallOptions / InstallSummary
- 服务接口：IAdbClient / IApkParser / IApkSource
- 服务实现：AdbClient / ApkParser / LocalDirectoryApkSource / InstallService / HistoryService / ProcessRunner / AppSettings
- WinForms 主界面：设备列表 / APK 仓库 / 任务控制 / 日志-统计-历史 Tab / 回滚
- 单元测试：统计聚合、CSV 读写
- 归档初版 Bash 脚本与样例历史数据

### 设计
- 补 `IApkSource` 抽象（安装源扩展点），架构文档新增「扩展性边界」一节
- 里程碑：M2 自动更新拆到 1.1，首版仅 M1

## 0.1.0 — 初版脚本（已归档）

- Bash 脚本 `adb-apk-batch.sh`：批量安装、版本检测、并发、统计、历史、监听、回滚、自启
- 详见 `archive/adb-apk-batch.sh`
