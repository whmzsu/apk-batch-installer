using ApkInstaller.Services;
using Xunit;

namespace ApkInstaller.Tests;

public class InstallFailureDiagnoserTests
{
    [Theory]
    [InlineData("Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE]", "签名不一致", "卸载")]
    [InlineData("Failure [INSTALL_FAILED_VERSION_DOWNGRADE]", "版本降级", "versionCode")]
    [InlineData("Failure [INSTALL_FAILED_INSUFFICIENT_STORAGE]", "存储空间不足", "清理")]
    [InlineData("Failure [INSTALL_FAILED_USER_RESTRICTED]", "USB 安装", "允许")]
    [InlineData("Failure [INSTALL_FAILED_NO_MATCHING_ABIS]", "架构", "arm64-v8a")]
    [InlineData("Failure [INSTALL_CANCELED_BY_USER]", "取消", "允许")]
    [InlineData("Failure [INSTALL_FAILED_VERIFICATION_TIMEOUT]", "安装校验超时", "重试")]
    [InlineData("Failure [INSTALL_PARSE_FAILED_NOT_APK]", "不是有效的 APK", "完整")]
    [InlineData("adb: device unauthorized.", "未授权", "允许 USB 调试")]
    [InlineData("error: device offline", "离线", "USB")]
    [InlineData("进程超时（120s）：adb.exe install", "超时", "重试")]
    public void Explain_MapsKnownFailures(string raw, string expectMeaning, string expectSuggestion)
    {
        var text = InstallFailureDiagnoser.Explain(raw);

        Assert.StartsWith("原因：", text);
        Assert.Contains("建议：", text);
        Assert.Contains(expectMeaning, text);
        Assert.Contains(expectSuggestion, text);
    }

    [Fact]
    public void Explain_UnknownErrorCode_KeepsCodeAndSaysNotCatalogued()
    {
        var text = InstallFailureDiagnoser.Explain("Failure [INSTALL_FAILED_SOMETHING_NEW]");

        Assert.Contains("INSTALL_FAILED_SOMETHING_NEW", text);
        Assert.Contains("未收录", text);
        Assert.Contains("建议：", text);
    }

    [Fact]
    public void Explain_EmptyOutput_StillGivesReasonAndSuggestion()
    {
        var text = InstallFailureDiagnoser.Explain("");

        Assert.Contains("adb 未返回任何信息", text);
        Assert.Contains("建议：", text);
    }

    [Fact]
    public void Enrich_KeepsRawOutput_AndAppendsReason()
    {
        const string raw = "Failure [INSTALL_FAILED_INSUFFICIENT_STORAGE]";

        var enriched = InstallFailureDiagnoser.Enrich(raw);

        Assert.StartsWith(raw, enriched);
        Assert.Contains("原因：", enriched);
        Assert.Contains("存储空间不足", enriched);
    }
}
