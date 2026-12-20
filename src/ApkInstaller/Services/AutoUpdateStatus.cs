namespace ApkInstaller.Services;

/// <summary>
/// 自动更新运行态快照（P2）：给状态栏 / 托盘菜单展示「上次完成 / 下次预计 / 本轮结果」。
/// 纯数据 + 纯格式化，方便在无 UI 的测试里校验。
/// </summary>
public sealed record AutoUpdateStatus(
    bool WatchEnabled,
    bool ScheduleEnabled,
    DateTime? LastRunAt,
    AutoUpdateRunResult? LastResult,
    DateTime? NextScheduleAt,
    bool Pushing)
{
    public bool Enabled => WatchEnabled || ScheduleEnabled;

    public string ModeText => (WatchEnabled, ScheduleEnabled) switch
    {
        (true, true) => "监听插入设备 + 定时窗口",
        (true, false) => "监听插入设备",
        (false, true) => "定时窗口",
        _ => "未启用",
    };

    /// <summary>状态栏用的一行短语。</summary>
    public string ShortText(DateTime now)
    {
        if (!Enabled) return "自动更新: 未启用";
        if (Pushing) return "自动更新: 正在推送…";
        var parts = new List<string>();
        if (LastRunAt.HasValue && LastResult != null)
            parts.Add($"上次 {LastRunAt:HH:mm} 成功{LastResult.Ok}/跳过{LastResult.Skip}/失败{LastResult.Fail}");
        else
            parts.Add("尚未完成过一轮");
        if (NextScheduleAt.HasValue)
            parts.Add($"下次 {NextScheduleAt:HH:mm}");
        return "自动更新: " + string.Join(" · ", parts);
    }

    /// <summary>托盘菜单 / ToolTip 用的完整多行说明。</summary>
    public string DetailText(DateTime now)
    {
        var lines = new List<string> { "模式: " + ModeText };
        if (Pushing) lines.Add("当前: 正在推送…");
        lines.Add(LastResult == null
            ? "本轮结果: 尚未完成过一轮"
            : $"本轮结果: 成功 {LastResult.Ok} / 跳过 {LastResult.Skip} / 失败 {LastResult.Fail}" +
              $"（{LastResult.Devices} 台 × {LastResult.Apks} 个 APK，{LastResult.Reason}）" +
              (LastResult.StoppedAtCanary ? "，灰度拦截" : ""));
        lines.Add(LastRunAt.HasValue
            ? $"上次完成: {LastRunAt:yyyy-MM-dd HH:mm:ss}"
            : "上次完成: 无");
        if (NextScheduleAt.HasValue)
        {
            var minutes = Math.Max(0, (int)Math.Round((NextScheduleAt.Value - now).TotalMinutes));
            lines.Add($"下次预计: {NextScheduleAt:yyyy-MM-dd HH:mm:ss}（约 {minutes} 分钟后）");
        }
        else
        {
            lines.Add("下次预计: 无定时窗口");
        }
        return string.Join(Environment.NewLine, lines);
    }
}
