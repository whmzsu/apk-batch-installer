namespace ApkInstaller.Services;

/// <summary>Android 11+ 无线调试配对结果。</summary>
public sealed record NetworkPairResult(bool Success, string Message, string? Endpoint = null);

/// <summary>一次 mDNS 发现/连接的结果。</summary>
public sealed record NetworkMdnsResult(
    bool Success,
    string Message,
    IReadOnlyList<string> Connected,
    int Rotated);

/// <summary>局域网 TCP 探测结果（只探测端口，未执行 adb connect）。</summary>
public sealed record NetworkScanResult(
    bool Success,
    string Message,
    IReadOnlyList<string> Endpoints,
    int ProbedCount,
    int OpenCount);

/// <summary>把探测到的地址连接并保存为目标的结果。</summary>
public sealed record NetworkScanAddResult(
    bool Success,
    string Message,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Failed);
