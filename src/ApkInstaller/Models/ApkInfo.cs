namespace ApkInstaller.Models;

/// <summary>
/// 一个 APK 的元数据，由 aapt dump badging 解析得到。
/// 对应脚本 read_apk_meta 的输出。
/// </summary>
public sealed class ApkInfo
{
    /// <summary>APK 文件的完整路径。</summary>
    public required string Path { get; init; }

    /// <summary>APK 文件名。</summary>
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>APK 文件字节数（文件不存在时为 0）。</summary>
    public long SizeBytes
    {
        get
        {
            try { return new System.IO.FileInfo(Path).Length; }
            catch { return 0; }
        }
    }

    /// <summary>人类可读的文件大小，如 1.2 MB。</summary>
    public string SizeText
    {
        get
        {
            var bytes = SizeBytes;
            if (bytes <= 0) return "-";
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            if (bytes < 1024L * 1024 * 1024) return $"{bytes / 1024.0 / 1024:F1} MB";
            return $"{bytes / 1024.0 / 1024 / 1024:F2} GB";
        }
    }

    /// <summary>包名，如 com.example.app。</summary>
    public string? PackageName { get; set; }

    /// <summary>版本码，Android 判定版本高低的依据。</summary>
    public long? VersionCode { get; set; }

    /// <summary>版本名，展示用。</summary>
    public string? VersionName { get; set; }

    /// <summary>可启动 Activity，装完自启用。</summary>
    public string? LaunchActivity { get; set; }

    /// <summary>元数据是否解析成功；失败时不参与版本对比。</summary>
    public bool IsParsed => !string.IsNullOrEmpty(PackageName) && VersionCode.HasValue;
}
