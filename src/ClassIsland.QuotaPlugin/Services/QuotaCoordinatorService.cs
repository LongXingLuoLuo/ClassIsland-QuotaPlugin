using System.Collections.Concurrent;
using System.ComponentModel;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services;

public sealed class QuotaCoordinatorService : IDisposable
{
    private readonly Dictionary<string, IQuotaProvider> _providers;
    private readonly ConcurrentDictionary<string, QuotaSnapshot> _snapshots = new();
    private readonly Dictionary<string, Task> _inflight = new();
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly PluginSettings _settings;
    private readonly Timer _timer;
    private bool _disposed;
    public event EventHandler<QuotaSnapshot>? SnapshotUpdated;

    public QuotaCoordinatorService(IEnumerable<IQuotaProvider> providers, PluginSettingsService settings)
    {
        _providers = providers.ToDictionary(p => p.ProviderId, StringComparer.OrdinalIgnoreCase);
        _settings = settings.Settings;
        _timer = new Timer(_ => _ = RefreshAllAsync(), null, TimeSpan.Zero, Interval);
        _settings.PropertyChanged += SettingsChanged;
    }
    private TimeSpan Interval => TimeSpan.FromSeconds(Math.Max(30, _settings.RefreshIntervalSeconds));
    private void SettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PluginSettings.RefreshIntervalSeconds)) return;
        lock (_gate) if (!_disposed) _timer.Change(Interval, Interval);
    }
    public QuotaSnapshot? GetSnapshot(string providerId) => _snapshots.TryGetValue(providerId, out var s) ? s : null;
    public Task RefreshProviderAsync(string providerId, bool force = false)
    {
        lock (_gate)
        {
            if (_disposed) return Task.CompletedTask;
            if (!_providers.TryGetValue(providerId, out var provider)) return Task.CompletedTask;
            if (_inflight.TryGetValue(provider.ProviderId, out var existing)) return existing;
            if (!force && _snapshots.TryGetValue(provider.ProviderId, out var last) && DateTimeOffset.UtcNow - last.FetchedAt < Interval)
                return Task.CompletedTask;
            var task = RunAsync(provider);
            _inflight[provider.ProviderId] = task;
            _ = task.ContinueWith(_ => { lock (_gate) _inflight.Remove(provider.ProviderId); }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }
    private async Task RunAsync(IQuotaProvider provider)
    {
        QuotaSnapshot snapshot;
        try { snapshot = await provider.FetchAsync(_settings, _stop.Token).ConfigureAwait(false); }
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
