using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;
using ClassIsland.QuotaPlugin.Services.Providers;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public class AntigravityQuotaParserTests
{
    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;
    [Theory]
    [InlineData(1)]
    [InlineData(99)]
    public void CacheSelectionAndOrdering(int index)
    {
        var json = """{"activeIndex":INDEX,"accounts":[{},{"cachedQuotaUpdatedAt":1700000000000,"cachedQuota":{"claude":{"remainingFraction":0.1},"gemini-flash":{"remainingFraction":0.5},"gemini-pro":{"remainingFraction":0.8,"remainingFractionResetTime":"2025-01-01T00:00:00Z"}}}]}""".Replace("INDEX", index.ToString());
        var s = AntigravityQuotaParser.ParseOpenCodeAccounts(Json(json));
        Assert.Equal(QuotaFetchStatus.Cached, s.Status); Assert.Equal(new[] { "gemini-pro", "gemini-flash", "claude" }, s.Groups.Select(x => x.Id));
        Assert.Equal("claude", s.PrimaryMetric!.Id); Assert.Equal("gemini-flash", s.SecondaryMetric!.Id);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1700000000000), s.SourceUpdatedAt); Assert.NotNull(s.Groups[0].ResetsAt);
    }
    [Fact]
    public void LocalGroupsByLowest()
    {
        var s = AntigravityQuotaParser.ParseLanguageServer(Json("""{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[{"label":"Gemini 2 Pro","quotaInfo":{"remainingFraction":0.9}},{"label":"Gemini 3 Pro","quotaInfo":{"remainingFraction":0.2,"resetTime":"2025-01-01T00:00:00Z"}},{"label":"Claude Sonnet","quotaInfo":{"remainingFraction":0.5}}]}}}"""));
        Assert.Equal("本地服务", s.SourceLabel); Assert.Equal(20, s.PrimaryMetric!.RemainingPercent); Assert.NotNull(s.PrimaryMetric.ResetsAt); Assert.Equal(2, s.Groups.Count);
    }
    [Fact]
    public void CliGroups()
    {
        var s = AntigravityQuotaParser.ParseAgyCli(Json("""{"groups":{"gemini-flash":{"remainingFraction":0.4}}}"""));
        Assert.Equal("CLI", s.SourceLabel); Assert.Equal("gemini-flash", s.PrimaryMetric!.Id);
    }
    [Fact]
    public void ActiveAccountTakesPrecedenceAndCliResultWrapperWorks()
    {
        var s = AntigravityQuotaParser.ParseOpenCodeAccounts(Json("""{"activeIndex":1,"accounts":[{"cachedQuota":{"claude":{"remainingFraction":0.1}}},{"cachedQuota":{"gemini-pro":{"remainingFraction":0.7}}}]}"""));
        Assert.Equal("gemini-pro", s.PrimaryMetric!.Id);
        var cli = AntigravityQuotaParser.ParseAgyCli(Json("""{"result":"{\"groups\":{\"claude\":{\"remainingFraction\":0.3}}}"}"""));
        Assert.Equal("claude", cli.PrimaryMetric!.Id);
    }
    [Fact]
    public void CloudMergePreservesGeminiConsumptionAndWindowsWithoutRedundantClaude()
    {
        var summary = AntigravityQuotaParser.ParseQuotaSummary(Json("""{"buckets":[{"bucketId":"3p-5h","remainingFraction":1},{"bucketId":"3p-weekly","remainingFraction":1}]}"""), "summary");
        var models = AntigravityQuotaParser.ParseFetchAvailableModels(Json("""{"models":{"gemini-2.5-flash":{"quotaInfo":{"remainingFraction":0.676,"resetTime":"2026-01-01T00:00:00Z"}},"claude":{"quotaInfo":{"remainingFraction":1}}}}"""), "models");
        var merged = AntigravityQuotaParser.MergeCloudSnapshots(summary, models, "复用凭证", "Pro");
        Assert.Equal(new[] { "gemini-flash", "3p-5h", "3p-weekly" }, merged.Groups.Select(m => m.Id));
        Assert.Equal("Gemini Flash", merged.PrimaryMetric!.Label);
        Assert.Equal(67.6, merged.PrimaryMetric.RemainingPercent!.Value, 5);
        Assert.NotNull(merged.PrimaryMetric.ResetsAt);
        Assert.Equal(QuotaFetchStatus.Ok, merged.Status);
        Assert.Equal("复用凭证", merged.SourceLabel);
        Assert.Equal("Pro", merged.PlanName);
    }
    [Fact]
    public void CloudMergeRetainsMoreConstrainedClaude()
    {
        var summary = AntigravityQuotaParser.ParseQuotaSummary(Json("""{"buckets":[{"bucketId":"3p-5h","remainingFraction":1},{"bucketId":"3p-weekly","remainingFraction":1}]}"""), "summary");
        var models = AntigravityQuotaParser.ParseFetchAvailableModels(Json("""{"models":{"claude":{"quotaInfo":{"remainingFraction":0.4}}}}"""), "models");
        var merged = AntigravityQuotaParser.MergeCloudSnapshots(summary, models, "实时", null);
        Assert.Equal("claude", merged.PrimaryMetric!.Id);
        Assert.Equal(40, merged.PrimaryMetric.RemainingPercent);
        Assert.Equal(new[] { "3p-5h", "3p-weekly", "claude" }, merged.Groups.Select(m => m.Id));
    }
    [Fact]
    public void ModelsUseDisplayNameAndCaptureUnclassifiedGemini()
    {
        var models = AntigravityQuotaParser.ParseFetchAvailableModels(Json("""{"models":{"alias-1":{"displayName":"Gemini Pro","quotaInfo":{"remainingFraction":0.6}},"gemini-special":{"quotaInfo":{"remainingFraction":0.3}}}}"""), "实时");
        Assert.Contains(models.Groups, m => m.Id == "gemini-pro" && m.RemainingPercent == 60);
        Assert.Contains(models.Groups, m => m.Id == "gemini" && m.Label == "Gemini" && m.ShortLabel == "Gemini" && m.RemainingPercent == 30);
        Assert.Throws<InvalidOperationException>(() => AntigravityQuotaParser.ParseFetchAvailableModels(Json("""{"models":{"gemini-special":{"quotaInfo":{"remainingFraction":1}}}}"""), "实时"));
    }
    [Fact]
    public void CloudMergeRanksResetOnEqualPercentAndRetainsGemini()
    {
        var summary = AntigravityQuotaParser.ParseQuotaSummary(Json("""{"buckets":[{"bucketId":"3p-5h","remainingFraction":0.5}]}"""), "summary");
        var models = AntigravityQuotaParser.ParseFetchAvailableModels(Json("""{"models":{"gemini-pro":{"quotaInfo":{"remainingFraction":0.5,"resetTime":"2026-01-01T00:00:00Z"}},"gemini-flash":{"quotaInfo":{"remainingFraction":0.5}}}}"""), "models");
        var merged = AntigravityQuotaParser.MergeCloudSnapshots(summary, models, "实时", null);
        Assert.Equal(new[] { "gemini-pro", "gemini-flash", "3p-5h" }, merged.Groups.Select(m => m.Id));
        Assert.Equal("gemini-pro", merged.PrimaryMetric!.Id);
        Assert.Equal("gemini-flash", merged.SecondaryMetric!.Id);
    }
    [Fact]
    public void OfficialGeminiBucketsDeduplicateAndTakePrecedence()
    {
        var summary = AntigravityQuotaParser.ParseQuotaSummary(Json("""
            {"groups":[{"buckets":[
              {"bucketId":"gemini-5h","remainingFraction":0.7},
              {"bucketId":"gemini-weekly","remainingFraction":0.8},
              {"bucketId":"gemini-argon-wtu-weekly","remainingFraction":0.4,"resetTime":"2026-01-01T00:00:00Z"},
              {"bucketId":"3p-5h","remainingFraction":0.9},
              {"bucketId":"3p-weekly","remainingFraction":0.6}
            ]}]}
            """), "官方");
        Assert.True(AntigravityQuotaParser.HasGeminiBucket(summary));
        Assert.Equal(new[] { "gemini-5h", "gemini-weekly", "3p-5h", "3p-weekly" }, summary.Groups.Select(m => m.Id));
        Assert.Equal(40, summary.Groups[1].RemainingPercent);
        Assert.NotNull(summary.Groups[1].ResetsAt);
        var models = AntigravityQuotaParser.ParseFetchAvailableModels(Json("""{"models":{"gemini-flash":{"quotaInfo":{"remainingFraction":0.1}}}}"""), "models");
        var merged = AntigravityQuotaParser.MergeCloudSnapshots(summary, models, "复用凭证", "Pro");
        Assert.Equal(new[] { "gemini-5h", "gemini-weekly", "3p-5h", "3p-weekly" }, merged.Groups.Select(m => m.Id));
        Assert.Equal("gemini-weekly", merged.PrimaryMetric!.Id);
        Assert.Equal("复用凭证", merged.SourceLabel);
        Assert.Equal("Pro", merged.PlanName);
    }
    [Fact]
    public void InvalidData()
    {
        Assert.Throws<InvalidOperationException>(() => AntigravityQuotaParser.ParseOpenCodeAccounts(Json("{}")));
        Assert.Throws<InvalidOperationException>(() => AntigravityQuotaParser.ParseLanguageServer(Json("{}")));
        Assert.Throws<InvalidOperationException>(() => AntigravityQuotaParser.ParseAgyCli(Json("null")));
    }
}
