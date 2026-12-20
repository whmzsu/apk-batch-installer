using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class TaskCoordinatorTests
{
    [Fact]
    public void Enter_And_Dispose_TogglesBusy()
    {
        var c = new TaskCoordinator();
        Assert.False(c.IsBusy);
        Assert.Equal(0, c.ActiveCount);

        var scope = c.Enter();
        Assert.True(c.IsBusy);
        Assert.Equal(1, c.ActiveCount);

        scope.Dispose();
        Assert.False(c.IsBusy);
        Assert.Equal(0, c.ActiveCount);
    }

    [Fact]
    public void NestedScopes_RequireAllToLeave()
    {
        var c = new TaskCoordinator();
        var a = c.Enter();
        var b = c.Enter();
        Assert.Equal(2, c.ActiveCount);

        a.Dispose();
        Assert.True(c.IsBusy);
        b.Dispose();
        Assert.False(c.IsBusy);
    }

    [Fact]
    public void DoubleDispose_IsIdempotent()
    {
        var c = new TaskCoordinator();
        var a = c.Enter();
        c.Enter().Dispose();
        a.Dispose();
        a.Dispose();
        Assert.Equal(0, c.ActiveCount);
        Assert.False(c.IsBusy);
    }

    [Fact]
    public void Changed_FiresOnlyOnZeroTransitions()
    {
        var c = new TaskCoordinator();
        var changes = 0;
        c.Changed += () => changes++;

        var a = c.Enter();   // 0 → 1
        var b = c.Enter();   // 1 → 2，不计
        a.Dispose();         // 2 → 1，不计
        b.Dispose();         // 1 → 0
        c.Enter().Dispose(); // 0 → 1 → 0

        Assert.Equal(4, changes);
    }

    [Fact]
    public void Changed_HandlerException_DoesNotBreakCounting()
    {
        var c = new TaskCoordinator();
        c.Changed += () => throw new InvalidOperationException("UI 刷新异常");
        var scope = c.Enter();
        Assert.True(c.IsBusy);
        scope.Dispose();
        Assert.False(c.IsBusy);
    }

    [Fact]
    public async Task ConcurrentEnters_AreCountedCorrectly()
    {
        var c = new TaskCoordinator();
        var scopes = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => c.Enter())));
        Assert.Equal(20, c.ActiveCount);
        Assert.True(c.IsBusy);

        foreach (var s in scopes) s.Dispose();
        Assert.Equal(0, c.ActiveCount);
        Assert.False(c.IsBusy);
    }
}
