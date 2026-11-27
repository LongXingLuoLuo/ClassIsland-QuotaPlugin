using System.Text;
using System.Text.Json;
using ClassIsland.QuotaPlugin.Services;
using ClassIsland.QuotaPlugin.Services.Providers;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public class AntigravityCloudTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;
    [Fact]
    public void SummaryBucketsAreSortedAndRanked()
    {
        var root = Json("""{"groups":[{"buckets":[{"bucketId":"3p-weekly","remainingFraction":0.4},{"bucketId":"gemini-weekly","remaining":{"remainingFraction":0.2}},{"bucketId":"3p-5h","remainingFraction":0.1},{"bucketId":"gemini-5h","remainingFraction":0.9}]}]}""");
        var snapshot = AntigravityQuotaParser.ParseQuotaSummary(root, "复用凭证", "Pro");
        Assert.Equal(new[] { "gemini-5h", "gemini-weekly", "3p-5h", "3p-weekly" }, snapshot.Groups.Select(m => m.Id));
        Assert.Equal(new[] { "Gemini 5h", "Gemini 周", "Claude/3P 5h", "Claude/3P 周" }, snapshot.Groups.Select(m => m.Label));
        Assert.Equal(new[] { "G·5h", "G·7d", "3P·5h", "3P·7d" }, snapshot.Groups.Select(m => m.ShortLabel));
        Assert.Equal(300, snapshot.Groups[0].WindowDurationMinutes);
        Assert.Equal(10080, snapshot.Groups[1].WindowDurationMinutes);
        Assert.Equal("3p-5h", snapshot.PrimaryMetric!.Id);
        Assert.Equal("gemini-weekly", snapshot.SecondaryMetric!.Id);
        Assert.Equal("Pro", snapshot.PlanName);
    }
    [Fact]
    public void TopLevelBucketsWork()
    {
        var s = AntigravityQuotaParser.ParseQuotaSummary(Json("""{"buckets":[{"bucketId":"gemini","window":"weekly","remainingFraction":0.6}]}"""), "独立登录");
        Assert.Equal("gemini-weekly", s.PrimaryMetric!.Id);
    }
    [Fact]
    public void ModelsAggregateAndRejectFake()
    {
        var s = AntigravityQuotaParser.ParseFetchAvailableModels(Json("""{"models":{"gemini-2-pro":{"quotaInfo":{"remainingFraction":0.9}},"gemini-3-pro":{"quotaInfo":{"remainingFraction":0.3}},"claude-sonnet":{"quotaInfo":{"remainingFraction":0.7}}}}"""), "独立登录");
        Assert.Equal(2, s.Groups.Count);
        Assert.Equal(30, s.PrimaryMetric!.RemainingPercent);
        Assert.Throws<InvalidOperationException>(() => AntigravityQuotaParser.ParseFetchAvailableModels(Json("""{"models":{"gemini-pro":{"quotaInfo":{"remainingFraction":1.0}}}}"""), "x"));
    }
    [Theory]
    [InlineData("""{"cloudaicompanionProject":"abc","paidTier":{"name":"paid"},"currentTier":{"name":"free"}}""", "abc", "paid")]
    [InlineData("""{"cloudaicompanionProject":{"id":"xyz"},"currentTier":{"name":"free"}}""", "xyz", "free")]
    public void LoadAssist(string json, string project, string plan)
    {
        var value = AntigravityQuotaParser.ParseLoadCodeAssist(Json(json));
        Assert.Equal(project, value.ProjectId); Assert.Equal(plan, value.PlanName);
    }
    [Fact]
    public void DpapiRoundTripOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        var plain = Encoding.UTF8.GetBytes("example nonsecret test data");
        var cipher = DpapiProtector.Protect(plain);
        Assert.False(plain.SequenceEqual(cipher));
        Assert.Equal(plain, DpapiProtector.Unprotect(cipher));
    }
    [Theory]
    [InlineData("abcd@example.com", "ab***@example.com")]
    [InlineData("a@example.com", "***@example.com")]
    [InlineData("invalid", null)]
    public void EmailIsMasked(string email, string? expected) => Assert.Equal(expected, AntigravityOAuthService.MaskEmail(email));
}
