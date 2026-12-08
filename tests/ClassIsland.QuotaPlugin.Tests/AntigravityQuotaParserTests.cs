using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;
using ClassIsland.QuotaPlugin.Services.Providers;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public class AntigravityQuotaParserTests
{
    private static JsonElement Json(string s) { using var doc = JsonDocument.Parse(s); return doc.RootElement.Clone(); }
    [Theory]
    [InlineData("\"userTier\":{\"name\":\"Pro\"}")]
    [InlineData("\"planStatus\":{\"planInfo\":{\"planName\":\"Pro\"}}")]
    public void LocalGroupsNewModelsAndExtractsPlan(string plan)
    {
        var names = new[] { "Gemini 4 Neon (High)", "Gemini 4 Carbon (Medium)", "Gemini 4 Hydrogen (Low)", "Orchestrator (Neon)", "Claude Opus 5.5", "Claude Sonnet 5.5", "Gemini Pro", "Gemini Flash" };
        var configs = names.Select((name, i) => new { label = name, quotaInfo = new { remainingFraction = i < 4 ? .4 : .6, resetTime = i == 3 ? "2026-12-08T00:00:00Z" : null } });
        var json = "{\"userStatus\":{" + plan + ",\"cascadeModelConfigData\":{\"clientModelConfigs\":" + JsonSerializer.Serialize(configs) + "}}}";
        var snapshot = AntigravityQuotaParser.ParseLanguageServer(Json(json));
        Assert.Equal("Pro", snapshot.PlanName);
        Assert.Equal("本地服务", snapshot.SourceLabel);
        Assert.Equal(new[] { "gemini-pro", "gemini-flash", "gemini", "claude" }, snapshot.Groups.Select(m => m.Id));
        Assert.Equal(40, snapshot.PrimaryMetric!.RemainingPercent);
        Assert.NotNull(snapshot.PrimaryMetric.ResetsAt);
    }
    [Theory]
    [InlineData("{\"buckets\":[{\"bucketId\":\"gemini-5h\",\"remainingFraction\":0.4}]}", "gemini-5h")]
    [InlineData("{\"groups\":[{\"buckets\":[{\"bucketId\":\"3p-weekly\",\"remainingFraction\":0.4}]}]}", "3p-weekly")]
    [InlineData("{\"groups\":{\"gemini-flash\":{\"remainingFraction\":0.4}}}", "gemini-flash")]
    [InlineData("{\"models\":[{\"name\":\"Gemini 4 Neon\",\"quotaInfo\":{\"remainingFraction\":0.4}}]}", "gemini")]
    [InlineData("{\"quota\":{\"claude\":{\"remainingFraction\":0.4}}}", "claude")]
    [InlineData("{\"userStatus\":{\"cascadeModelConfigData\":{\"clientModelConfigs\":[{\"label\":\"Claude\",\"quotaInfo\":{\"remainingFraction\":0.4}}]}}}", "claude")]
    [InlineData("{\"result\":\"{\\\"groups\\\":{\\\"claude\\\":{\\\"remainingFraction\\\":0.4}}}\"}", "claude")]
    public void CliStructures(string json, string id)
    {
        var snapshot = AntigravityQuotaParser.ParseAgyCli(Json(json));
        Assert.Equal("CLI", snapshot.SourceLabel);
        Assert.Equal(id, snapshot.PrimaryMetric!.Id);
        Assert.Equal(40, snapshot.PrimaryMetric.RemainingPercent);
    }
    [Fact]
    public void WrappedQuotaSummaryPreservesWindowsAndResetTimes()
    {
        var snapshot = AntigravityQuotaParser.ParseQuotaSummary(Json("""
            {
              "response": {
                "groups": [
                  {
                    "displayName": "Gemini Models",
                    "buckets": [
                      { "bucketId": "gemini-weekly", "displayName": "Weekly Limit Remaining", "window": "weekly", "remainingFraction": 0.9517137, "resetTime": "2026-12-13T04:44:50Z" },
                      { "bucketId": "gemini-5h", "displayName": "Five Hour Limit Remaining", "window": "5h", "remainingFraction": 0.9520529, "resetTime": "2026-12-07T07:11:32Z" }
                    ]
                  },
                  {
                    "displayName": "Claude and GPT models",
                    "buckets": [
                      { "bucketId": "3p-weekly", "window": "weekly", "remainingFraction": 1 },
                      { "bucketId": "3p-5h", "window": "5h", "remainingFraction": 1 }
                    ]
                  }
                ]
              }
            }
            """), "本地服务");

        Assert.Equal("本地服务", snapshot.SourceLabel);
        Assert.Equal(new[] { "gemini-5h", "gemini-weekly", "3p-5h", "3p-weekly" }, snapshot.Groups.Select(m => m.Id));
        var fiveHour = Assert.Single(snapshot.Groups, m => m.Id == "gemini-5h");
        var weekly = Assert.Single(snapshot.Groups, m => m.Id == "gemini-weekly");
        Assert.Equal(300, fiveHour.WindowDurationMinutes);
        Assert.Equal(10080, weekly.WindowDurationMinutes);
        Assert.Equal(95.20529, fiveHour.RemainingPercent!.Value, 6);
        Assert.Equal(95.17137, weekly.RemainingPercent!.Value, 6);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 7, 11, 32, TimeSpan.Zero), fiveHour.ResetsAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 13, 4, 44, 50, TimeSpan.Zero), weekly.ResetsAt);
        Assert.Equal(300, Assert.Single(snapshot.Groups, m => m.Id == "3p-5h").WindowDurationMinutes);
        Assert.Equal(10080, Assert.Single(snapshot.Groups, m => m.Id == "3p-weekly").WindowDurationMinutes);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"buckets":[],"groups":[]}""")]
    [InlineData("""{"buckets":[{"bucketId":"invalid"}]}""")]
    public void ResponseWithoutUsableBucketsFallsBackToRoot(string response)
    {
        var json = """{"buckets":[{"bucketId":"gemini-5h","remainingFraction":0.4}],"response":RESPONSE}"""
            .Replace("RESPONSE", response);
        var snapshot = AntigravityQuotaParser.ParseQuotaSummary(Json(json), "本地服务");
        Assert.Equal("gemini-5h", Assert.Single(snapshot.Groups).Id);
    }

    [Fact]
    public void InvalidQuotaDoesNotBecomeSuccess() => Assert.Throws<InvalidOperationException>(() => AntigravityQuotaParser.ParseAgyCli(Json("{}")));
}
