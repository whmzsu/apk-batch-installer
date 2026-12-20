namespace ApkInstaller.Services;

/// <summary>
/// 安装失败原因诊断：把 adb install 的原始输出（INSTALL_FAILED_* / INSTALL_PARSE_FAILED_* 错误码、
/// 连接异常、超时等）翻译成「原因 + 建议」的人话说明，追加到失败记录（日志 / 统计失败明细 / 历史 CSV 详情）。
/// </summary>
public static class InstallFailureDiagnoser
{
    private sealed record Rule(string Code, string Meaning, string Suggestion);

    // 具体错误码：按匹配到的子串查表。越具体的放越前。
    private static readonly Rule[] CodeRules =
    {
        new("INSTALL_FAILED_UPDATE_INCOMPATIBLE",
            "签名不一致：设备上已装同名应用，但签名与当前 APK 不同",
            "先卸载旧版再安装（会清数据），或改用同一签名打包的 APK"),
        new("INSTALL_FAILED_SHARED_USER_INCOMPATIBLE",
            "共享用户（sharedUserId）签名不匹配",
            "先卸载旧版，或改用相同 sharedUserId 签名的 APK"),
        new("INSTALL_FAILED_VERSION_DOWNGRADE",
            "版本降级：设备上已安装的版本比要装的 APK 更新",
            "改用更高 versionCode 的 APK；确需降级请先卸载旧版（会清数据）或使用回滚"),
        new("INSTALL_FAILED_INSUFFICIENT_STORAGE",
            "设备存储空间不足",
            "清理设备存储后再安装"),
        new("INSTALL_FAILED_OLDER_SDK",
            "APK 要求的最低 Android 版本高于设备系统版本",
            "确认设备系统版本，换用兼容的 APK"),
        new("INSTALL_FAILED_NO_MATCHING_ABIS",
            "APK 的 CPU 架构与设备不匹配",
            "换用对应架构（如 arm64-v8a / armeabi-v7a）的 APK"),
        new("INSTALL_FAILED_CPU_ABI_INCOMPATIBLE",
            "APK 的 CPU 架构与设备不兼容",
            "换用对应架构的 APK"),
        new("INSTALL_FAILED_INVALID_APK",
            "APK 文件无效（可能损坏或打包不完整）",
            "重新拷贝/重新打包 APK 后重试"),
        new("INSTALL_PARSE_FAILED_NOT_APK",
            "文件不是有效的 APK",
            "检查文件是否下载/拷贝完整"),
        new("INSTALL_PARSE_FAILED_NO_CERTIFICATES",
            "APK 没有签名证书",
            "使用已签名的 APK 后重试"),
        new("INSTALL_PARSE_FAILED_INCONSISTENT_CERTIFICATES",
            "APK 内签名证书不一致",
            "使用统一密钥重新签名打包"),
        new("INSTALL_PARSE_FAILED_MANIFEST_MALFORMED",
            "AndroidManifest 格式错误",
            "检查打包配置后重新打包"),
        new("INSTALL_PARSE_FAILED_UNEXPECTED_EXCEPTION",
            "解析 APK 时出错（文件可能损坏）",
            "重新拷贝/重新打包 APK 后重试"),
        new("INSTALL_FAILED_UID_CHANGED",
            "包名相同但应用 UID 发生变化（常见于旧版卸载不干净）",
            "先卸载旧版再安装（会清数据）"),
        new("INSTALL_FAILED_ALREADY_EXISTS",
            "设备上已存在同名应用（且无法直接覆盖）",
            "先卸载旧版再安装"),
        new("INSTALL_FAILED_CONFLICTING_PROVIDER",
            "ContentProvider 与已装应用冲突",
            "卸载冲突应用后再安装"),
        new("INSTALL_FAILED_DUPLICATE_PERMISSION",
            "自定义权限与已装应用重复（签名不同）",
            "卸载冲突应用，或改用统一签名打包"),
        new("INSTALL_FAILED_USER_RESTRICTED",
            "系统禁止通过 USB 安装（厂商系统限制，如 MIUI/部分定制系统）",
            "在设备上开启「USB 安装 / 允许安装未知应用」并在弹窗中点允许"),
        new("INSTALL_CANCELED_BY_USER",
            "安装被设备端取消（未点允许或被系统拦截）",
            "重新安装并在设备屏幕上点「安装 / 允许」"),
        new("INSTALL_FAILED_ABORTED",
            "安装被中断（可能设备断开或用户取消）",
            "检查 USB 连接后重试"),
        new("INSTALL_FAILED_INTERNAL_ERROR",
            "系统内部错误",
            "重试；仍失败可重启设备后再试"),
        new("INSTALL_FAILED_TEST_ONLY",
            "测试专用包（android:testOnly）不能按普通方式安装",
            "用 adb install -t 安装，或改用非 testOnly 的正式包"),
        new("INSTALL_FAILED_MISSING_SHARED_LIBRARY",
            "缺少应用依赖的共享库",
            "安装对应共享库或换用完整包"),
        new("INSTALL_FAILED_MISSING_FEATURE",
            "设备缺少 APK 声明需要的硬件/系统特性",
            "换用适配该设备的 APK"),
        new("INSTALL_FAILED_CONTAINER_ERROR",
            "安装到外置存储/容器失败",
            "检查存储状态，或改为安装到内部存储"),
        new("INSTALL_FAILED_INVALID_INSTALL_LOCATION",
            "指定的安装位置不可用",
            "检查设备存储状态与安装位置设置"),
        new("INSTALL_FAILED_VERIFICATION_FAILURE",
            "系统安装校验未通过",
            "在设备上关闭安装校验或允许本次安装"),
        new("INSTALL_FAILED_VERIFICATION_TIMEOUT",
            "系统安装校验超时",
            "重试；必要时在设备上关闭安装校验"),
        new("INSTALL_FAILED_DEPRECATED_SDK_VERSION",
            "APK 的目标 SDK 版本已不被系统支持",
            "提高 targetSdkVersion 后重新打包"),
        new("INSTALL_FAILED_SESSION_INVALID",
            "安装会话失效（adb 数据流被中断）",
            "检查 USB 连接后重试"),
        new("INSTALL_FAILED_BLOCKED",
            "安装被系统策略拦截",
            "检查设备管理/安全策略后重试"),
    };

    // 连接/设备层面的异常（通常不含 INSTALL_FAILED_* 错误码）
    private static readonly (string Needle, string Meaning, string Suggestion)[] ConnectionRules =
    {
        ("unauthorized",
            "设备未授权调试",
            "在手机/平板屏幕上点「允许 USB 调试」（建议勾选「始终允许」）后重试"),
        ("device offline",
            "设备离线/连接中断",
            "检查 USB 线/接口，重新插拔设备后重试"),
        ("device is offline",
            "设备离线/连接中断",
            "检查 USB 线/接口，重新插拔设备后重试"),
        ("device not found",
            "找不到该设备（已断开）",
            "检查 USB 连接后重试"),
        ("no devices",
            "没有检测到任何设备",
            "检查 USB 连接与驱动后重试"),
        ("进程超时",
            "安装超时：设备长时间无响应（可能卡顿、休眠或 USB 传输中断）",
            "点亮并解锁设备屏幕，检查 USB 线后重试"),
        ("timed out",
            "安装超时：设备长时间无响应（可能卡顿、休眠或 USB 传输中断）",
            "点亮并解锁设备屏幕，检查 USB 线后重试"),
        ("timeout",
            "安装超时：设备长时间无响应（可能卡顿、休眠或 USB 传输中断）",
            "点亮并解锁设备屏幕，检查 USB 线后重试"),
        ("broken pipe",
            "USB/adb 连接中断",
            "重新插拔设备后重试"),
        ("closed",
            "adb 连接被关闭（设备可能已断开）",
            "重新插拔设备后重试"),
        ("connection reset",
            "adb 连接被重置",
            "重新插拔设备后重试"),
    };

    /// <summary>
    /// 生成「原因：……；建议：……」说明。任何输入都会返回非空说明（未知错误也有兜底）。
    /// </summary>
    public static string Explain(string? rawOutput)
    {
        var raw = (rawOutput ?? string.Empty).Trim();
        if (raw.Length == 0)
            return "原因：adb 未返回任何信息（设备可能已断开，或安装被系统中断）；建议：检查 USB 连接后重试";

        // 先查具体错误码：连接类关键词（如 timeout）可能恰好是错误码的一部分
        // （INSTALL_FAILED_VERIFICATION_TIMEOUT），必须先按错误码命中。
        foreach (var rule in CodeRules)
        {
            if (raw.Contains(rule.Code, StringComparison.OrdinalIgnoreCase))
                return $"原因：{rule.Meaning}；建议：{rule.Suggestion}";
        }

        // 未收录的 INSTALL_FAILED_XXX / INSTALL_PARSE_FAILED_XXX：先把错误码原样标出来
        var code = ExtractCode(raw);
        if (code != null)
            return $"原因：安装失败（错误码 {code}，未收录具体说明）；建议：查看设备屏幕提示或 logcat，必要时重试";

        foreach (var (needle, meaning, suggestion) in ConnectionRules)
        {
            if (raw.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return $"原因：{meaning}；建议：{suggestion}";
        }

        if (raw.Contains("Failure", StringComparison.OrdinalIgnoreCase))
            return "原因：安装失败，adb 未给出明确错误码；建议：查看原始输出与设备屏幕提示（部分系统需在手机上点「允许」）后重试";

        return "原因：安装失败（详见原始输出）；建议：检查设备连接、存储空间与 APK 签名后重试";
    }

    /// <summary>原始输出 + 诊断说明：保留 raw 便于排查，后面追加人话原因。</summary>
    public static string Enrich(string? rawOutput)
    {
        var raw = (rawOutput ?? string.Empty).Trim();
        var explanation = Explain(raw);
        return raw.Length == 0 ? explanation : $"{raw} ｜ {explanation}";
    }

    private static string? ExtractCode(string raw)
    {
        foreach (var prefix in new[] { "INSTALL_FAILED_", "INSTALL_PARSE_FAILED_" })
        {
            var idx = raw.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) continue;
            var end = idx;
            while (end < raw.Length && (char.IsLetterOrDigit(raw[end]) || raw[end] == '_')) end++;
            return raw[idx..end];
        }
        return null;
    }
}
