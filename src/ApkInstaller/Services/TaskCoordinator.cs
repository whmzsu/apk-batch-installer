namespace ApkInstaller.Services;

/// <summary>
/// 统一「任务忙」信号。
/// <para>
/// 手动安装、自动更新推送等会占用 adb 的任务进入一个 scope；网络设备后台重连、
/// 网络设备管理对话框与主界面按钮都读取 <see cref="IsBusy"/> 决定让路或禁用，
/// 避免三套后台循环互相抢设备。使用计数而非 bool，支持任务嵌套与并发进入。
/// </para>
/// 线程安全：进入/退出用 Interlocked，可在 UI 线程与后台线程同时调用。
/// </summary>
public sealed class TaskCoordinator
{
    private int _active;

    /// <summary>当前是否有任务正在占用设备链路。</summary>
    public bool IsBusy => Volatile.Read(ref _active) > 0;

    /// <summary>当前进入 scope 的任务数（测试与诊断用）。</summary>
    public int ActiveCount => Volatile.Read(ref _active);

    /// <summary>忙状态在 0 ↔ 非 0 之间切换时触发（可能在后台线程）。</summary>
    public event Action? Changed;

    /// <summary>标记一个任务开始；返回的 IDisposable 释放时自动退出（重复释放安全）。</summary>
    public IDisposable Enter()
    {
        var was = Interlocked.Increment(ref _active);
        if (was == 1) RaiseChanged();
        return new Scope(this);
    }

    private void Leave()
    {
        var now = Interlocked.Decrement(ref _active);
        if (now == 0) RaiseChanged();
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch { /* 界面刷新异常不影响后台任务 */ }
    }

    private sealed class Scope : IDisposable
    {
        private TaskCoordinator? _owner;

        public Scope(TaskCoordinator owner) => _owner = owner;

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            owner?.Leave();
        }
    }
}
