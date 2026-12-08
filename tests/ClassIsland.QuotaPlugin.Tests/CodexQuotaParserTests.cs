using System.Text.Json;
using ClassIsland.QuotaPlugin.Services.Providers;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public sealed class CodexQuotaParserTests
{
    [Fact]
    public void ReadsActualTokenCountEventWithWeeklyPrimaryAndNullSecondary()
    {
        var snapshot = Parse("""
            {"timestamp":"2026-12-08T20:49:57.464Z","type":"event_msg","payload":{"type":"token_count","rate_limits":{"limit_id":"codex","primary":{"used_percent":10.0,"window_minutes":10080,"resets_at":1796888290},"secondary":null,"credits":{"has_credits":false,"unlimited":false,"balance":"0"},"plan_type":"prolite"}}}
            """)!;
        Assert.Equal("prolite", snapshot.PlanName);
        Assert.Equal("0", snapshot.CreditsSummary);
        Assert.Equal(DateTimeOffset.Parse("2026-12-08T20:49:57.464Z"), snapshot.SourceUpdatedAt);
        var window = Assert.Single(snapshot.Groups);
        Assert.Equal("primary", window.Id);
        Assert.Equal(90, window.RemainingPercent);
        Assert.Equal(10, window.UsedPercent);
        Assert.Equal(10080, window.WindowDurationMinutes);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796888290), window.ResetsAt);
        Assert.Null(snapshot.SecondaryMetric);
    }

    [Fact]
    public void ReadsTopLevelWindowsAndIsoResetWithNullNestedLimits()
    {
        var snapshot = Parse("""
            {"payload":{"rate_limits":null},"rate_limits":{"primary":{"used_percent":25,"window_minutes":300,"resets_at":"2026-12-09T01:00:00Z"},"secondary":{"used_percent":60,"window_minutes":10080},"credits":{"unlimited":true}}}
            """)!;
        Assert.Equal("无限", snapshot.CreditsSummary);
        Assert.Equal(75, snapshot.PrimaryMetric!.RemainingPercent);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T01:00:00Z"), snapshot.PrimaryMetric.ResetsAt);
        Assert.Equal(40, snapshot.SecondaryMetric!.RemainingPercent);
        Assert.Equal(2, snapshot.Groups.Count);
    }

    [Fact]
    public void AcceptsSecondaryAsOnlyValidWindow()
    {
        var snapshot = Parse("""{"rate_limits":{"primary":{"used_percent":"invalid"},"secondary":{"used_percent":15}}}""")!;
        Assert.Equal("secondary", Assert.Single(snapshot.Groups).Id);
        Assert.Equal(85, snapshot.PrimaryMetric!.RemainingPercent);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"payload":{"rate_limits":null}}""")]
    [InlineData("""{"rate_limits":{"primary":{"used_percent":"bad"},"secondary":null}}""")]
    public void IgnoresEventsWithoutUsableLimits(string json) => Assert.Null(Parse(json));

    private static ClassIsland.QuotaPlugin.Models.QuotaSnapshot? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return CodexQuotaParser.ParseSessionEvent(doc.RootElement);
    }
}
