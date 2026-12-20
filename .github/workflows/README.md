# GitHub Actions 工作流

发版全部在线上完成，本地不需要上传 exe。

| 工作流 | 触发 | 做什么 |
|---|---|---|
| `ci.yml` | push 到 `master`、PR、手动 | 还原 → Release 编译 → `dotnet test` → `dotnet publish`，把 `ApkInstaller.exe` 上传为 CI 预发布产物（保留 14 天），测试结果 `.trx` 同步上传 |
| `release.yml` | push `v*` 标签，或 Actions 页面手动运行并填版本号 | 还原 → 编译 → 测试 → 用 `-p:Version=<版本>` 发布单文件 exe → 生成 `SHA256SUMS.txt` → 附一份干净配置模板 → `gh release create` 创建 Release 并上传资产（`--generate-notes` 自动汇总变更） |

## 发版步骤

```bash
# 1. 提交并推送代码
git push origin master

# 2. 打标签触发线上发版
git tag v1.6.0
git push origin v1.6.0

# 3. 到仓库 Actions / Releases 页面查看结果
```

也可以不推标签：在 Actions → Release → Run workflow 里填 `1.6.0`，工作流会自动以 `v1.6.0` 建标签并发版。

## 说明

- CI / Release 都跑在 `windows-latest`（WinForms + `win-x64` 单文件自包含发布需要 Windows）。
- `release.yml` 需要 `contents: write` 权限才能创建 Release；使用 GitHub 自动提供的 `GITHUB_TOKEN`，无需额外配置密钥。
- 版本号只从标签名 / 手动输入解析（形如 `1.4.0`），通过 `-p:Version` 覆盖 csproj 的 `<Version>`，保证 exe 的 ProductVersion 与 Release 一致。
- `csproj` 里 `appsettings.json` 是 `CopyToPublishDirectory="Never"`，所以线上发布绝不会带上本地用户配置；工作流另外附一份仓库里的模板文件。
- 本地 `tools/publish.ps1` 仍然可用，用于离线开发时快速出包；正式发版优先走 `release.yml`。
