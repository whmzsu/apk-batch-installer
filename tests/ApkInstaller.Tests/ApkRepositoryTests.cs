using ApkInstaller.Models;
using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class ApkRepositoryTests : IDisposable
{
    private readonly string _root;
    private readonly string _repoFile;

    public ApkRepositoryTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"apk-repo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        _repoFile = Path.Combine(_root, "apk-repository.json");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* 清理失败忽略 */ }
    }

    private string Touch(string relative, string content = "x")
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return Path.GetFullPath(path);
    }

    private sealed class FakeParser : IApkParser
    {
        public int Calls { get; private set; }
        public long VersionCode { get; set; } = 1;

        public ApkInfo Parse(string apkPath)
        {
            Calls++;
            var name = Path.GetFileNameWithoutExtension(apkPath);
            return new ApkInfo
            {
                Path = apkPath,
                PackageName = "com.test." + name,
                VersionCode = VersionCode,
                VersionName = "1." + VersionCode,
                LaunchActivity = ".Main",
            };
        }
    }

    [Fact]
    public void Load_CorruptFile_BacksUpBeforeStartingEmpty()
    {
        const string broken = "{ this is not json";
        File.WriteAllText(_repoFile, broken);
        var repo = new ApkRepository(_repoFile);

        var result = repo.Load(new FakeParser());

        Assert.Equal(0, result.Count);
        Assert.False(result.Changed);
        Assert.Equal(0, repo.Count);
        Assert.NotNull(repo.LoadWarning);
        Assert.Contains("已按空仓库启动", repo.LoadWarning);
        Assert.Equal(broken, File.ReadAllText(_repoFile + ".corrupt"));
        // 不主动覆盖原文件，用户仍可从 .corrupt 里找回手动添加的条目
        Assert.Equal(broken, File.ReadAllText(_repoFile));
    }

    [Fact]
    public void TryAdd_Manual_Persists_And_Load_UsesMetadataCache()
    {
        var a = Touch("ext/a.apk", "content-a");
        Touch("ext/b.apk", "content-b");
        var parser = new FakeParser { VersionCode = 5 };

        var repo = new ApkRepository(_repoFile);
        var entry = repo.TryAdd(a, ApkSourceKind.Manual, parser);
        Assert.NotNull(entry);
        Assert.Null(repo.TryAdd(a, ApkSourceKind.Manual, parser)); // 重复添加忽略
        Assert.NotNull(repo.TryAdd(Path.Combine(_root, "ext", "b.apk"), ApkSourceKind.Manual, parser));
        Assert.Null(repo.TryAdd(Path.Combine(_root, "ext", "missing.apk"), ApkSourceKind.Manual, parser));
        Assert.Null(repo.TryAdd(Path.Combine(_root, "ext", "not-apk.txt"), ApkSourceKind.Manual, parser));
        Assert.Equal(2, repo.Count);
        Assert.Equal(2, parser.Calls);

        repo.Save();
        Assert.True(File.Exists(_repoFile));

        var parser2 = new FakeParser();
        var loaded = new ApkRepository(_repoFile);
        var result = loaded.Load(parser2);
        Assert.Equal(2, result.Count);
        Assert.Equal(0, result.Pruned);
        Assert.Equal(0, result.Refreshed);
        Assert.False(result.Changed);
        Assert.Equal(0, parser2.Calls); // 文件未变化：命中缓存，不重复调用 aapt

        var loadedA = Assert.Single(loaded.Entries, e => e.Path == a);
        Assert.Equal(ApkSourceKind.Manual, loadedA.Source);
        Assert.Equal("com.test.a", loadedA.PackageName);
        Assert.Equal(5, loadedA.VersionCode);
        Assert.Equal("1.5", loadedA.VersionName);
        Assert.Equal(new FileInfo(a).Length, loadedA.SizeBytes);
    }

    [Fact]
    public void SyncDirectory_ManagesDirectoryEntries_KeepsManualEntries()
    {
        var apksDir = Path.Combine(_root, "apks");
        var top = Touch("apks/a.apk", "a");
        var sub = Touch("apks/sub/b.apk", "b");
        var manual = Touch("other/m.apk", "m");
        var parser = new FakeParser();

        var repo = new ApkRepository(_repoFile);
        Assert.NotNull(repo.TryAdd(manual, ApkSourceKind.Manual, parser));

        // 非递归：只导入顶层，manual 保留
        var r1 = repo.SyncDirectory(apksDir, recursive: false, parser);
        Assert.Equal(1, r1.Added);
        Assert.Equal(0, r1.Removed);
        Assert.Equal(2, repo.Count);
        Assert.Contains(repo.Entries, e => e.Path == top && e.Source == ApkSourceKind.Directory);
        Assert.DoesNotContain(repo.Entries, e => e.Path == sub);
        Assert.Contains(repo.Entries, e => e.Path == manual && e.Source == ApkSourceKind.Manual);

        // 递归：补上子目录
        var r2 = repo.SyncDirectory(apksDir, recursive: true, parser);
        Assert.Equal(1, r2.Added);
        Assert.Equal(0, r2.Removed);
        Assert.Equal(3, repo.Count);
        Assert.Contains(repo.Entries, e => e.Path == sub && e.Source == ApkSourceKind.Directory);
        Assert.Equal(3, parser.Calls); // 已有条目缓存命中，只有新文件解析

        // 删除目录内文件后同步：只移除该目录来源条目
        File.Delete(top);
        var r3 = repo.SyncDirectory(apksDir, recursive: true, parser);
        Assert.Equal(0, r3.Added);
        Assert.Equal(1, r3.Removed);
        Assert.DoesNotContain(repo.Entries, e => e.Path == top);
        Assert.Contains(repo.Entries, e => e.Path == sub);
        Assert.Contains(repo.Entries, e => e.Path == manual);

        // 切换选定目录：旧目录来源条目移除，manual 保留
        var newDir = Path.Combine(_root, "apks2");
        var other = Touch("apks2/c.apk", "c");
        var r4 = repo.SyncDirectory(newDir, recursive: false, parser);
        Assert.Equal(1, r4.Added);
        Assert.Equal(1, r4.Removed);
        Assert.Equal(2, repo.Count);
        Assert.Contains(repo.Entries, e => e.Path == other && e.Source == ApkSourceKind.Directory);
        Assert.DoesNotContain(repo.Entries, e => e.Path == sub);
        Assert.Contains(repo.Entries, e => e.Path == manual);
    }

    [Fact]
    public void SyncDirectories_CombinesMultipleDirectories_AndRemovesDroppedDirectoryEntries()
    {
        var dirA = Path.Combine(_root, "dirA");
        var dirB = Path.Combine(_root, "dirB");
        var a = Touch("dirA/a.apk");
        var b = Touch("dirB/b.apk");
        var manual = Touch("other/m.apk");
        var parser = new FakeParser();

        var repo = new ApkRepository(_repoFile);
        Assert.NotNull(repo.TryAdd(manual, ApkSourceKind.Manual, parser));

        var r1 = repo.SyncDirectories(new[] { dirA, dirB }, recursive: false, parser);
        Assert.Equal(2, r1.Added);
        Assert.Equal(0, r1.Removed);
        Assert.Equal(3, repo.Count);
        Assert.Contains(repo.Entries, e => e.Path == a && e.Source == ApkSourceKind.Directory);
        Assert.Contains(repo.Entries, e => e.Path == b && e.Source == ApkSourceKind.Directory);
        Assert.Contains(repo.Entries, e => e.Path == manual && e.Source == ApkSourceKind.Manual);

        // 从目录列表移除 dirB 后同步：只清理 dirB 条目，dirA 与手动条目保留
        var r2 = repo.SyncDirectories(new[] { dirA }, recursive: false, parser);
        Assert.Equal(0, r2.Added);
        Assert.Equal(1, r2.Removed);
        Assert.Equal(2, repo.Count);
        Assert.Contains(repo.Entries, e => e.Path == a);
        Assert.DoesNotContain(repo.Entries, e => e.Path == b);
        Assert.Contains(repo.Entries, e => e.Path == manual);
    }

    [Fact]
    public void Load_PrunesMissing_And_RefreshesChangedFile()
    {
        var apk = Touch("x/a.apk", "v1");
        var gone = Touch("x/gone.apk", "g");
        var parser = new FakeParser { VersionCode = 1 };
        var repo = new ApkRepository(_repoFile);
        Assert.NotNull(repo.TryAdd(apk, ApkSourceKind.Manual, parser));
        Assert.NotNull(repo.TryAdd(gone, ApkSourceKind.Manual, parser));
        repo.Save();

        File.Delete(gone);
        File.WriteAllText(apk, "version-2-longer");
        File.SetLastWriteTimeUtc(apk, DateTime.UtcNow.AddMinutes(1));
        var parser2 = new FakeParser { VersionCode = 2 };

        var loaded = new ApkRepository(_repoFile);
        var result = loaded.Load(parser2);
        Assert.Equal(1, result.Count);
        Assert.Equal(1, result.Pruned);
        Assert.Equal(1, result.Refreshed);
        Assert.True(result.Changed);
        Assert.Equal(1, parser2.Calls);

        var entry = Assert.Single(loaded.Entries);
        Assert.Equal(apk, entry.Path);
        Assert.Equal(2, entry.VersionCode);
        Assert.Equal(new FileInfo(apk).Length, entry.SizeBytes);
    }

    [Fact]
    public void Refresh_RemovesMissing_And_UpdatesChanged()
    {
        var a = Touch("x/a.apk", "v1");
        var b = Touch("x/b.apk", "v1");
        var parser = new FakeParser { VersionCode = 1 };
        var repo = new ApkRepository(_repoFile);
        Assert.NotNull(repo.TryAdd(a, ApkSourceKind.Manual, parser));
        Assert.NotNull(repo.TryAdd(b, ApkSourceKind.Manual, parser));

        File.Delete(b);
        File.WriteAllText(a, "v2-content-longer");
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(1));
        parser.VersionCode = 2;
        var beforeCalls = parser.Calls;

        var result = repo.Refresh(parser);
        Assert.Equal(1, result.Updated);
        Assert.Equal(1, result.Removed);
        Assert.True(result.Changed);
        Assert.Equal(beforeCalls + 1, parser.Calls);
        var entry = Assert.Single(repo.Entries);
        Assert.Equal(2, entry.VersionCode);
    }

    [Fact]
    public void Remove_DropsAnySource_WithoutDeletingFiles()
    {
        var dir = Path.Combine(_root, "apks");
        var dirApk = Touch("apks/a.apk");
        var manualApk = Touch("manual/m.apk");
        var parser = new FakeParser();
        var repo = new ApkRepository(_repoFile);
        repo.SyncDirectory(dir, recursive: false, parser);
        Assert.NotNull(repo.TryAdd(manualApk, ApkSourceKind.Manual, parser));
        Assert.Equal(2, repo.Count);

        var removed = repo.Remove(new[] { dirApk, manualApk });
        Assert.Equal(2, removed);
        Assert.Equal(0, repo.Count);
        Assert.True(File.Exists(dirApk));
        Assert.True(File.Exists(manualApk));
    }

    [Fact]
    public void ImportManual_MigratesExistingApks_AndSkipsMissingOrDuplicates()
    {
        var a = Touch("legacy/a.apk");
        var missing = Path.Combine(_root, "legacy", "missing.apk");
        var parser = new FakeParser();
        var repo = new ApkRepository(_repoFile);

        var added = repo.ImportManual(new[] { a, a, missing, "", " " }, parser);
        Assert.Equal(1, added);
        var entry = Assert.Single(repo.Entries);
        Assert.Equal(a, entry.Path);
        Assert.Equal(ApkSourceKind.Manual, entry.Source);
    }
}
