using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services;

public interface IQuotaProvider
{
    string ProviderId { get; }
    string DisplayName { get; }
    string ShortTag { get; }
    Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct);
}
