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
    public void InvalidQuotaDoesNotBecomeSuccess() => Assert.Throws<InvalidOperationException>(() => AntigravityQuotaParser.ParseAgyCli(Json("{}")));
}
