using System.Text.RegularExpressions;
using ApkInstaller.Models;

namespace ApkInstaller.Services;

/// <summary>
/// aapt dump badging 解析。移植脚本 read_apk_meta。
/// 注意包名必须锚定 ^package: name=，否则会被末尾 compileSdkVersionCodename='9' 误导成 "9"。
/// </summary>
public sealed class ApkParser : IApkParser
{
    private readonly string _aaptExe;
    private readonly int _timeoutMs;

    public ApkParser(string aaptExe, int timeoutMs = 60_000)
    {
        _aaptExe = aaptExe;
        _timeoutMs = timeoutMs;
    }

    public ApkInfo Parse(string apkPath)
    {
        var info = new ApkInfo { Path = apkPath };
        if (string.IsNullOrWhiteSpace(_aaptExe) || !File.Exists(_aaptExe))
            return info;

        try
        {
            var (_, output) = ProcessRunner.RunAsync(_aaptExe,
                $"dump badging {ProcessRunner.Quote(apkPath)}", default, _timeoutMs)
                .GetAwaiter().GetResult();

            var first = output.Split('\n')[0] ?? "";

            var pm = Regex.Match(first, @"^package:\s+name='([^']+)'");
            if (pm.Success) info.PackageName = pm.Groups[1].Value;

            var cm = Regex.Match(first, @"versionCode='(\d+)'");
            if (cm.Success && long.TryParse(cm.Groups[1].Value, out var code)) info.VersionCode = code;

            var vm = Regex.Match(first, @"versionName='([^']*)'");
            if (vm.Success) info.VersionName = vm.Groups[1].Value;

            var lm = Regex.Match(output, @"launchable-activity:\s+name='([^']+)'");
            if (lm.Success) info.LaunchActivity = lm.Groups[1].Value;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"解析 APK 失败 {apkPath}: {ex.Message}");
        }
        return info;
    }
}
