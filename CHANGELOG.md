# 变更记录

## [Unreleased] — M1 基础可用（开发中）

### 新增
- 初始化 .NET 8 WinForms 工程骨架（solution / src / tests / docs / tools / archive）
- 数据模型：DeviceInfo / ApkInfo / InstallResult
- 服务接口：IAdbClient / IApkParser
- 归档初版 Bash 脚本与样例历史数据

## 0.1.0 — 初版脚本（已归档）

- Bash 脚本 `adb-apk-batch.sh`：批量安装、版本检测、并发、统计、历史、监听、回滚、自启
- 详见 `archive/adb-apk-batch.sh`
