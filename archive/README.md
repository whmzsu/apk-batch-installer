# 归档：初版 Bash 脚本

本目录保存项目初版实现，作为 GUI 版本的行为参考，不参与构建。

## adb-apk-batch.sh

初版 USB ADB 批量安装脚本，已在真实功能上验证过（用模拟 adb 测试）。GUI 版本移植时以它的行为为准：

- 设备状态识别：在线 / 离线 / 未授权
- 版本检测：用 aapt 读 APK 的 versionCode，与设备比对，相同则跳过
- 四种结果状态：OK / SKIP / FAIL / WILL（干跑）
- 四维统计：总计 / 按设备 / 按 APK / 失败明细
- 并发控制、失败跳过、安装历史 CSV
- 监听模式（轮询 adb devices）
- 回滚（先卸载再装）、装完自启

脚本里的关键解析坑（包名正则锚定）已记录在 `docs/ARCHITECTURE.md`。

## install-history.sample.csv

历史 CSV 的样例数据（来自初版测试），供 GUI 版本实现历史读取时参考字段格式：

```
时间,结果,设备,包名,版本码,版本名,APK,详情
```
