using System.Text.Json;
using ClassIsland.QuotaPlugin.Services.Providers;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public class CodexQuotaParserTests
{
    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;
    [Fact]
    public void DeduplicatesMain()
    {
        var s = CodexQuotaParser.ParseAppServer(Json("""{"result":{"rateLimits":{"limitId":"codex","primary":{"usedPercent":25,"windowDurationMins":300}},"rateLimitsByLimitId":{"CODEX":{"primary":{"usedPercent":25,"windowDurationMins":300}}}}}"""));
        Assert.Single(s.Groups); Assert.Null(s.SecondaryMetric); Assert.Equal(75, s.PrimaryMetric!.RemainingPercent);
    }
    [Theory]
    [InlineData(300,10080)]
    [InlineData(10080,300)]
    public void SortsMainWindowsAndPreservesOther(int first, int second)
    {
        var json = """{"result":{"rateLimits":{"limitId":"codex","primary":{"usedPercent":25,"windowDurationMins":FIRST},"secondary":{"usedPercent":55,"windowDurationMins":SECOND}},"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":25,"windowDurationMins":300}},"other":{"primary":{"usedPercent":10,"windowDurationMins":30}}}}}""".Replace("FIRST", first.ToString()).Replace("SECOND", second.ToString());
        var s = CodexQuotaParser.ParseAppServer(Json(json));
        Assert.Equal(3, s.Groups.Count); Assert.Equal(300, s.PrimaryMetric!.WindowDurationMinutes); Assert.Equal(10080, s.SecondaryMetric!.WindowDurationMinutes);
        Assert.Contains(s.Groups, m => m.Id == "other-primary");
    }
    [Theory]
    [InlineData("""{"unlimited":true}""", "无限")]
    [InlineData("""{"balance":12.5}""", "12.5")]
    [InlineData("""{"balance":"24"}""", "24")]
    public void Credits(string credits, string expected)
    {
        var s = CodexQuotaParser.ParseAppServer(Json("""{"result":{"rateLimits":{"primary":{"usedPercent":20},"credits":CREDITS}}}""".Replace("CREDITS", credits)));
        Assert.Equal(expected, s.CreditsSummary);
    }
    [Fact]
    public void WebUsage()
    {
        var s = CodexQuotaParser.ParseWeb(Json("""{"plan_type":"plus","rate_limit":{"primary_window":{"used_percent":25,"limit_window_seconds":18000,"reset_at":1700000000},"secondary_window":null}}"""));
        Assert.Equal("plus", s.PlanName); Assert.Equal(300, s.PrimaryMetric!.WindowDurationMinutes); Assert.Equal(75, s.PrimaryMetric.RemainingPercent);
    }
    [Fact]
    public void FallbackAndInvalid()
    {
        var s = CodexQuotaParser.ParseAppServer(Json("""{"result":{"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":10}}}}}"""));
        Assert.Single(s.Groups);
        Assert.Throws<InvalidOperationException>(() => CodexQuotaParser.ParseAppServer(Json("{}")));
        Assert.Throws<InvalidOperationException>(() => CodexQuotaParser.ParseWeb(Json("null")));
    }
}
