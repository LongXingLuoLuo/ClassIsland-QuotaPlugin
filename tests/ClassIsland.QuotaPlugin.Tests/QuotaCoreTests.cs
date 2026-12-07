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
    [Fact]
    public async Task CoordinatorUsesProviderIntervalAndForwardsManualForce()
    {
        var directory = Path.Combine(Path.GetTempPath(), "quota-coordinator-" + Guid.NewGuid());
        try
        {
            using var settings = new PluginSettingsService(directory);
            var now = DateTimeOffset.UtcNow;
            var provider = new ScheduledProvider();
            using var coordinator = new QuotaCoordinatorService(new[] { provider }, settings, () => now);
            await coordinator.RefreshProviderAsync("scheduled");
            var initial = provider.Calls;
            now = now.AddSeconds(120);
            await coordinator.RefreshProviderAsync("scheduled");
            Assert.Equal(initial, provider.Calls);
            now = now.AddSeconds(60);
            await coordinator.RefreshProviderAsync("scheduled");
            Assert.Equal(initial + 1, provider.Calls);
            Assert.False(provider.Forced);
            await coordinator.RefreshProviderAsync("scheduled", true);
            Assert.Equal(initial + 2, provider.Calls);
            Assert.True(provider.Forced);
            settings.Settings.AntigravityLocalServiceIntervalSeconds = 60;
            now = now.AddSeconds(60);
            await coordinator.RefreshProviderAsync("scheduled");
            Assert.Equal(initial + 3, provider.Calls);
            Assert.False(provider.Forced);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
    private sealed class ScheduledProvider : IQuotaProvider
    {
        public int Calls;
        public bool Forced;
        public string ProviderId => "scheduled";
        public string DisplayName => "scheduled";
        public string ShortTag => "S";
        public TimeSpan GetRefreshInterval(PluginSettings settings, QuotaSnapshot? lastSnapshot) => TimeSpan.FromSeconds(settings.AntigravityLocalServiceIntervalSeconds);
        public Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct) => FetchAsync(settings, false, ct);
        public Task<QuotaSnapshot> FetchAsync(PluginSettings settings, bool force, CancellationToken ct)
        {
            Calls++; Forced = force;
            return Task.FromResult(new QuotaSnapshot(ProviderId, DisplayName, ShortTag, QuotaFetchStatus.Ok,
                "", null, null, Array.Empty<QuotaMetric>(), null, null, DateTimeOffset.UtcNow, null, null));
        }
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
