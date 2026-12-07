using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services;

public sealed class AntigravityLocalCacheStore(string configFolder)
{
    public string CachePath { get; } = Path.Combine(configFolder, "antigravity-local-cache.json");
    public sealed record CachedGroup(string Id, string Label, string ShortLabel, double? RemainingPercent,
        double? UsedPercent, int? WindowMinutes, DateTimeOffset? ResetsAt, bool IsAvailable);
    public sealed record CacheData(string? PlanName, DateTimeOffset UpdatedAt, CachedGroup[] Groups);

    public async Task WriteAsync(QuotaSnapshot snapshot, CancellationToken ct)
    {
        var temporary = CachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var data = new CacheData(snapshot.PlanName, snapshot.FetchedAt, snapshot.Groups.Select(m =>
                new CachedGroup(m.Id, m.Label, m.ShortLabel, m.RemainingPercent, m.UsedPercent,
                    m.WindowDurationMinutes, m.ResetsAt, m.IsAvailable)).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(data), ct);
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
            var data = JsonSerializer.Deserialize<CacheData>(await File.ReadAllTextAsync(CachePath, ct));
            if (data?.Groups is not { Length: > 0 } || data.UpdatedAt == default) return null;
            var groups = data.Groups.Where(m => m is not null && !string.IsNullOrWhiteSpace(m.Id) && m.IsAvailable &&
                    m.RemainingPercent is >= 0 and <= 100)
                .Select(m => new QuotaMetric(m.Id, m.Label, m.ShortLabel, m.RemainingPercent, m.UsedPercent,
                    m.WindowMinutes, m.ResetsAt, m.IsAvailable)).ToArray();
            if (groups.Length == 0) return null;
            var lowest = groups.OrderBy(m => m.RemainingPercent).ToArray();
            return new("antigravity", "Antigravity", "AG", QuotaFetchStatus.Cached, "本地缓存", lowest[0],
                lowest.Skip(1).FirstOrDefault(), groups, data.PlanName, null, DateTimeOffset.UtcNow, data.UpdatedAt, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
