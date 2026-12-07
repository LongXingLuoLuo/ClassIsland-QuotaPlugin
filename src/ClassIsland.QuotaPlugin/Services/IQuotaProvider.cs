using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services;

public interface IQuotaProvider
{
    string ProviderId { get; }
    string DisplayName { get; }
    string ShortTag { get; }
    TimeSpan GetRefreshInterval(PluginSettings settings, QuotaSnapshot? lastSnapshot) => TimeSpan.FromSeconds(Math.Max(30, settings.RefreshIntervalSeconds));
    Task<QuotaSnapshot> FetchAsync(PluginSettings settings, bool force, CancellationToken ct) => FetchAsync(settings, ct);
    Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct);
}
