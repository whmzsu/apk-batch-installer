using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class RepositoryWatcherTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"apk-watch-{Guid.NewGuid():N}");

    public RepositoryWatcherTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* 忽略清理失败 */ }
    }

    [Fact]
    public async Task ApkFileCreated_RaisesChanged()
    {
        using var watcher = new RepositoryWatcher(new[] { _dir }, recursive: false, debounceMs: 120);
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fired = 0;
        watcher.Changed += () =>
        {
            Interlocked.Increment(ref fired);
            tcs.TrySetResult();
        };

        await File.WriteAllTextAsync(Path.Combine(_dir, "app-v1.apk"), "fake");

        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(fired >= 1);
    }

    [Fact]
    public async Task NonApkFile_DoesNotRaiseChanged()
    {
        using var watcher = new RepositoryWatcher(new[] { _dir }, recursive: false, debounceMs: 80);
        var fired = 0;
        watcher.Changed += () => Interlocked.Increment(ref fired);

        await File.WriteAllTextAsync(Path.Combine(_dir, "readme.txt"), "x");
        await Task.Delay(350);

        Assert.Equal(0, fired);
    }

    [Fact]
    public async Task RenameTempToApk_RaisesChanged()
    {
        using var watcher = new RepositoryWatcher(new[] { _dir }, recursive: false, debounceMs: 100);
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.Changed += () => tcs.TrySetResult();

        var tmp = Path.Combine(_dir, "new-release.apk.part");
        await File.WriteAllTextAsync(tmp, "fake");
        await Task.Delay(250);
        Assert.False(tcs.Task.IsCompleted); // 临时扩展名不触发

        File.Move(tmp, Path.Combine(_dir, "new-release.apk"));

        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
