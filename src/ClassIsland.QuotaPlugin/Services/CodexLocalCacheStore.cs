using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services;

public sealed class CodexLocalCacheStore(string configFolder)
{
    private static readonly HashSet<string> PlanNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "unknown", "free", "go", "plus", "pro", "prolite", "pro_lite", "team", "business",
        "enterprise", "edu", "enterprise_cbp_usage_based", "education"
    };
    private static readonly Regex CachedMetricId = new(
        @"\A(?:primary|secondary|codex-(?:primary|secondary)|metric-[0-9]{1,9}(?:-(?:primary|secondary))?)\z");

    public string CachePath { get; } = Path.Combine(configFolder, "codex-local-cache.json");

    private sealed record CachedGroup(string Id, string Label, string ShortLabel, double? RemainingPercent,
        double? UsedPercent, int? WindowMinutes, DateTimeOffset? ResetsAt, bool IsAvailable);
    private sealed record CacheData(string? PlanName, string? CreditsSummary, DateTimeOffset UpdatedAt, CachedGroup[] Groups);

    internal static QuotaSnapshot Sanitize(QuotaSnapshot snapshot)
    {
        var aliases = new Dictionary<string, int>(StringComparer.Ordinal);
        QuotaMetric SanitizeMetric(QuotaMetric metric)
        {
            var label = Providers.CodexQuotaParser.WindowLabel(metric.WindowDurationMinutes);
            return new(CacheMetricId(metric.Id, aliases), label, label, SafePercent(metric.RemainingPercent),
                SafePercent(metric.UsedPercent), metric.WindowDurationMinutes, metric.ResetsAt, metric.IsAvailable);
        }

        var groups = snapshot.Groups.Select(SanitizeMetric).ToArray();
        return snapshot with
        {
            ProviderId = "codex",
            DisplayName = "Codex",
            ShortTag = "CX",
            SourceLabel = snapshot.SourceLabel is "接口" or "CLI" ? snapshot.SourceLabel : "",
            PrimaryMetric = snapshot.PrimaryMetric is { } primary ? SanitizeMetric(primary) : null,
            SecondaryMetric = snapshot.SecondaryMetric is { } secondary ? SanitizeMetric(secondary) : null,
            Groups = Array.AsReadOnly(groups),
            PlanName = SafePlan(snapshot.PlanName),
            CreditsSummary = SafeCredits(snapshot.CreditsSummary),
            ErrorMessage = null
        };
    }

    public async Task WriteAsync(QuotaSnapshot snapshot, CancellationToken ct)
    {
        var temporary = CachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var safe = Sanitize(snapshot);
            var data = new CacheData(safe.PlanName, safe.CreditsSummary, safe.FetchedAt,
                safe.Groups.Select(m => new CachedGroup(m.Id, m.Label, m.ShortLabel, m.RemainingPercent,
                    m.UsedPercent, m.WindowDurationMinutes, m.ResetsAt, m.IsAvailable)).ToArray());
            Directory.CreateDirectory(configFolder);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(data), ct).ConfigureAwait(false);
            File.Move(temporary, CachePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public async Task<QuotaSnapshot?> ReadAsync(CancellationToken ct)
    {
        try
        {
            var data = JsonSerializer.Deserialize<CacheData>(await File.ReadAllTextAsync(CachePath, ct).ConfigureAwait(false));
            if (data?.Groups is not { Length: > 0 } || data.UpdatedAt == default) return null;
            var groups = data.Groups.Where(m => m is not null)
                .Select((m, i) =>
                {
                    var id = m.Id is not null && CachedMetricId.IsMatch(m.Id) ? m.Id : $"metric-{i}";
                    var label = Providers.CodexQuotaParser.WindowLabel(m.WindowMinutes);
                    return new QuotaMetric(id, label, label, SafePercent(m.RemainingPercent),
                        SafePercent(m.UsedPercent), m.WindowMinutes, m.ResetsAt, m.IsAvailable);
                })
                .ToArray();
            var available = groups.Where(m => m.IsAvailable && m.RemainingPercent.HasValue).ToArray();
            if (available.Length == 0) return null;
            var main = available.Where(m => m.Id is "primary" or "secondary").ToArray();
            if (main.Length == 0)
            {
                var firstId = available[0].Id;
                var separator = firstId.LastIndexOf('-');
                main = separator >= 0 && firstId[(separator + 1)..] is "primary" or "secondary"
                    ? available.Where(m => m.Id == firstId[..separator] + "-primary" || m.Id == firstId[..separator] + "-secondary").ToArray()
                    : available;
            }
            var ordered = main.OrderBy(m => m.WindowDurationMinutes ?? int.MaxValue).ToArray();
            return new("codex", "Codex", "CX", QuotaFetchStatus.Cached, "本地缓存", ordered[0], ordered.Skip(1).FirstOrDefault(),
                groups, SafePlan(data.PlanName), SafeCredits(data.CreditsSummary), DateTimeOffset.UtcNow, data.UpdatedAt, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static string CacheMetricId(string id, Dictionary<string, int> aliases)
    {
        if (id is "primary" or "secondary" or "codex-primary" or "codex-secondary") return id;
        var separator = id.LastIndexOf('-');
        var hasWindowSuffix = separator >= 0 && id[(separator + 1)..] is "primary" or "secondary";
        var key = hasWindowSuffix ? id[..separator] : id;
        if (!aliases.TryGetValue(key, out var index)) aliases.Add(key, index = aliases.Count);
        return hasWindowSuffix ? $"metric-{index}{id[separator..]}" : $"metric-{index}";
    }

    private static string? SafePlan(string? value) => value is not null && PlanNames.Contains(value) ? value : null;

    private static string? SafeCredits(string? value) =>
        value == "无限" || (value is { Length: <= 32 } &&
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) && double.IsFinite(amount))
            ? value : null;

    private static double? SafePercent(double? value) => value is >= 0 and <= 100 ? value : null;
}
