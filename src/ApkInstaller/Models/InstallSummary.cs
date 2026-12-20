namespace ApkInstaller.Models;

/// <summary>
/// 一次批量安装的汇总统计，对应脚本的四维统计。
/// </summary>
public sealed class InstallSummary
{
    public int Total { get; set; }
    public int Ok { get; set; }
    public int Skip { get; set; }
    public int Fail { get; set; }
    public int Will { get; set; }

    /// <summary>key = serial，value = (成功, 跳过, 失败, 将装)。</summary>
    public Dictionary<string, Counts> ByDevice { get; } = new();

    /// <summary>key = apk 文件名，value = (成功, 跳过, 失败, 将装)。</summary>
    public Dictionary<string, Counts> ByApk { get; } = new();

    public List<InstallResult> Failures { get; } = new();

    public bool VersionCheckEnabled { get; set; } = true;

    public void Add(InstallResult r)
    {
        Total++;
        switch (r.Status)
        {
            case InstallStatus.Ok: Ok++; break;
            case InstallStatus.Skip: Skip++; break;
            case InstallStatus.Fail: Fail++; Failures.Add(r); break;
            case InstallStatus.Will: Will++; break;
        }

        Bump(ByDevice, r.Serial, r.Status);
        Bump(ByApk, r.ApkName, r.Status);
    }

    private static void Bump(Dictionary<string, Counts> map, string key, InstallStatus status)
    {
        if (!map.TryGetValue(key, out var c)) c = new Counts();
        switch (status)
        {
            case InstallStatus.Ok: c.Ok++; break;
            case InstallStatus.Skip: c.Skip++; break;
            case InstallStatus.Fail: c.Fail++; break;
            case InstallStatus.Will: c.Will++; break;
        }
        map[key] = c;
    }
}

/// <summary>成功/跳过/失败/将装 计数。</summary>
public sealed class Counts
{
    public int Ok;
    public int Skip;
    public int Fail;
    public int Will;
}
