using ClassIsland.QuotaPlugin.Models;
using ClassIsland.QuotaPlugin.Services;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public class QuotaCoreTests
{
    [Fact]
    public void MetricDisplayCountdownAndHealth()
    {
        var now = DateTimeOffset.Parse("2025-01-01T00:00:00Z");
        var metric = new QuotaMetric("x", "x", "x", 15, 120, null, now.AddMinutes(134), true);
        Assert.Equal(100, metric.GetDisplayPercent(PercentDisplayMode.Used));
        Assert.Equal("2h14m", metric.FormatCountdown(now));
        Assert.Equal("45m", (metric with { ResetsAt = now.AddMinutes(45) }).FormatCountdown(now));
        Assert.Equal("3d4h", (metric with { ResetsAt = now.AddDays(3).AddHours(4) }).FormatCountdown(now));
        Assert.Equal(QuotaHealthLevel.Critical, metric.GetHealthLevel(40, 20));
        Assert.Equal(QuotaHealthLevel.Warning, (metric with { RemainingPercent = 40 }).GetHealthLevel(40, 20));
        Assert.Equal(QuotaHealthLevel.Normal, (metric with { RemainingPercent = 41 }).GetHealthLevel(40, 20));
        Assert.Equal(QuotaHealthLevel.Unknown, (metric with { IsAvailable = false }).GetHealthLevel(40, 20));
    }
    [Fact]
    public async Task CoordinatorDeduplicatesAndNotifies()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        using var settings = new PluginSettingsService(dir);
        var provider = new FakeProvider();
        using var coordinator = new QuotaCoordinatorService(new[] { provider }, settings);
        var count = 0;
        coordinator.SnapshotUpdated += (_, _) => Interlocked.Increment(ref count);
        var tasks = Enumerable.Range(0, 10).Select(_ => coordinator.RefreshProviderAsync("test", true)).ToArray();
        provider.Complete.TrySetResult();
        await Task.WhenAll(tasks);
        Assert.Equal(1, provider.Calls); Assert.Equal(1, count); Assert.NotNull(coordinator.GetSnapshot("test"));
    }
    private sealed class FakeProvider : IQuotaProvider
    {
        public int Calls;
        public TaskCompletionSource Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string ProviderId => "test"; public string DisplayName => "test"; public string ShortTag => "T";
        public async Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Complete.Task.WaitAsync(ct);
            return new("test", "test", "T", QuotaFetchStatus.Ok, "", null, null, Array.Empty<QuotaMetric>(), null, null, DateTimeOffset.UtcNow, null, null);
        }
    }
}
