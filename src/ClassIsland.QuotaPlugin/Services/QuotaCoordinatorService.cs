using System.Collections.Concurrent;
using System.ComponentModel;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services;

public sealed class QuotaCoordinatorService : IDisposable
{
    private readonly Dictionary<string, IQuotaProvider> _providers;
    private readonly ConcurrentDictionary<string, QuotaSnapshot> _snapshots = new();
    private readonly Dictionary<string, Task> _inflight = new();
    private readonly Dictionary<string, DateTimeOffset> _lastAttempts = new();
    private readonly Func<DateTimeOffset> _now;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly PluginSettings _settings;
    private readonly Timer _timer;
    private bool _disposed;
    public event EventHandler<QuotaSnapshot>? SnapshotUpdated;

    public QuotaCoordinatorService(IEnumerable<IQuotaProvider> providers, PluginSettingsService settings, Func<DateTimeOffset>? now = null)
    {
        _providers = providers.ToDictionary(p => p.ProviderId, StringComparer.OrdinalIgnoreCase);
        _settings = settings.Settings;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _timer = new Timer(_ => _ = RefreshAllAsync(), null, TimeSpan.Zero, Interval);
        _settings.PropertyChanged += SettingsChanged;
    }
    private TimeSpan Interval => TimeSpan.FromSeconds(Math.Min(60, Math.Max(30, _settings.RefreshIntervalSeconds)));
    private void SettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsRefreshIntervalSetting(e.PropertyName)) return;
        lock (_gate) if (!_disposed) _timer.Change(Interval, Interval);
    }

    internal static bool IsRefreshIntervalSetting(string? propertyName) =>
        string.IsNullOrEmpty(propertyName) || propertyName is
            nameof(PluginSettings.RefreshIntervalSeconds) or
            nameof(PluginSettings.AntigravityLocalServiceIntervalSeconds) or
            nameof(PluginSettings.AntigravityCliIntervalSeconds);
    public QuotaSnapshot? GetSnapshot(string providerId) => _snapshots.TryGetValue(providerId, out var s) ? s : null;
    public Task RefreshProviderAsync(string providerId, bool force = false)
    {
        lock (_gate)
        {
            if (_disposed) return Task.CompletedTask;
            if (!_providers.TryGetValue(providerId, out var provider)) return Task.CompletedTask;
            if (_inflight.TryGetValue(provider.ProviderId, out var existing)) return existing;
            var last = GetSnapshot(provider.ProviderId);
            if (!force && _lastAttempts.TryGetValue(provider.ProviderId, out var attempted) && _now() - attempted < provider.GetRefreshInterval(_settings, last))
                return Task.CompletedTask;
            _lastAttempts[provider.ProviderId] = _now();
            var task = RunAsync(provider, force);
            _inflight[provider.ProviderId] = task;
            _ = task.ContinueWith(_ => { lock (_gate) _inflight.Remove(provider.ProviderId); }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }
    private async Task RunAsync(IQuotaProvider provider, bool force)
    {
        QuotaSnapshot snapshot;
        try { snapshot = await provider.FetchAsync(_settings, force, _stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
        catch { snapshot = new(provider.ProviderId, provider.DisplayName, provider.ShortTag, QuotaFetchStatus.Error, "", null, null, Array.Empty<QuotaMetric>(), null, null, DateTimeOffset.UtcNow, null, "获取额度失败"); }
        if (_stop.IsCancellationRequested) return;
        _snapshots[provider.ProviderId] = snapshot;
        try { SnapshotUpdated?.Invoke(this, snapshot); } catch { /* Subscriber failures must not stop polling. */ }
    }
    public Task RefreshAllAsync(bool force = false) => Task.WhenAll(_providers.Keys.Select(id => RefreshProviderAsync(id, force)));
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _settings.PropertyChanged -= SettingsChanged;
            _timer.Dispose();
            _stop.Cancel();
        }
    }
}
