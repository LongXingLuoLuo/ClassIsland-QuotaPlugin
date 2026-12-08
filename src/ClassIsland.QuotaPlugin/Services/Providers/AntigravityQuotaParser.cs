using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services.Providers;

public static class AntigravityQuotaParser
{
    private static JsonElement Get(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;
    private static string? Text(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;
    public static QuotaSnapshot ParseQuotaSummary(JsonElement root, string sourceLabel, string? planName = null)
    {
        var response = Get(root, "response");
        var metrics = new List<QuotaMetric>();
        void ReadBuckets(JsonElement buckets)
        {
            if (buckets.ValueKind != JsonValueKind.Array) return;
            foreach (var bucket in buckets.EnumerateArray())
            {
                var id = Text(Get(bucket, "bucketId"));
                if (string.IsNullOrWhiteSpace(id)) continue;
                var fraction = Get(bucket, "remainingFraction");
                if (fraction.ValueKind != JsonValueKind.Number) fraction = Get(Get(bucket, "remaining"), "remainingFraction");
                if (fraction.ValueKind != JsonValueKind.Number || !fraction.TryGetDouble(out var number) || !double.IsFinite(number)) continue;
                var window = Text(Get(bucket, "window")) ?? "";
                var key = (id + " " + window).ToLowerInvariant();
                var weekly = key.Contains("weekly") || key.Contains("7d") || key.Contains("week");
                var five = key.Contains("5h") || key.Contains("five_hour");
                var minutes = weekly ? 10080 : five ? 300 : (int?)null;
                var gemini = key.Contains("gemini");
                var thirdParty = key.Contains("3p") || key.Contains("claude");
                var normalized = gemini && five ? "gemini-5h" : gemini && weekly ? "gemini-weekly" : thirdParty && five ? "3p-5h" : thirdParty && weekly ? "3p-weekly" : id;
                var label = normalized switch
                {
                    "gemini-5h" => "Gemini 5h", "gemini-weekly" => "Gemini 周",
                    "3p-5h" => "Claude/3P 5h", "3p-weekly" => "Claude/3P 周",
                    _ => Text(Get(bucket, "displayName")) ?? System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('-', ' ').Replace('_', ' '))
                };
                var shortLabel = normalized switch { "gemini-5h" => "G·5h", "gemini-weekly" => "G·7d", "3p-5h" => "3P·5h", "3p-weekly" => "3P·7d", _ => label };
                var remaining = Math.Clamp(number * 100, 0, 100);
                metrics.Add(new(normalized, label, shortLabel, remaining, 100 - remaining, minutes, ParseTime(Get(bucket, "resetTime")), true));
            }
        }
        void ReadSummary(JsonElement summary)
        {
            ReadBuckets(Get(summary, "buckets"));
            var groups = Get(summary, "groups");
            if (groups.ValueKind == JsonValueKind.Array)
                foreach (var group in groups.EnumerateArray()) ReadBuckets(Get(group, "buckets"));
        }
        ReadSummary(response);
        if (metrics.Count == 0) ReadSummary(root);
        if (metrics.Count == 0) throw new InvalidOperationException();
        var deduplicated = metrics.GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(m => m.RemainingPercent).ThenByDescending(m => m.ResetsAt is not null).First());
        var ordered = deduplicated.OrderBy(m => m.Id switch { "gemini-5h" => 0, "gemini-weekly" => 1, "3p-5h" => 2, "3p-weekly" => 3, _ => 4 }).ThenBy(m => m.Label, StringComparer.OrdinalIgnoreCase).ToArray();
        var lowest = ordered.OrderBy(m => m.RemainingPercent).ToArray();
        return new("antigravity", "Antigravity", "AG", QuotaFetchStatus.Ok, sourceLabel, lowest[0], lowest.Skip(1).FirstOrDefault(), Array.AsReadOnly(ordered), planName, null, DateTimeOffset.UtcNow, null, null);
    }
    public static QuotaSnapshot ParseLanguageServer(JsonElement root)
    {
        var status = Get(root, "userStatus");
        var configs = Get(Get(status, "cascadeModelConfigData"), "clientModelConfigs");
        var groups = ParseGroups(configs);
        return Build(groups, QuotaFetchStatus.Ok, "本地服务", null) with
        {
            PlanName = Text(Get(Get(status, "userTier"), "name")) ?? Text(Get(Get(Get(status, "planStatus"), "planInfo"), "planName"))
        };
    }

    public static QuotaSnapshot ParseAgyCli(JsonElement root)
    {
        var result = Get(root, "result");
        if (result.ValueKind == JsonValueKind.String)
        {
            using var nested = JsonDocument.Parse(result.GetString()!);
            return ParseAgyCli(nested.RootElement);
        }
        if (result.ValueKind == JsonValueKind.Object) return ParseAgyCli(result);
        if (Get(root, "userStatus").ValueKind == JsonValueKind.Object)
            return ParseLanguageServer(root) with { SourceLabel = "CLI" };
        try { return ParseQuotaSummary(root, "CLI", Text(Get(root, "planName"))); }
        catch (InvalidOperationException) { }
        foreach (var key in new[] { "groups", "models", "quota" })
        {
            var child = Get(root, key);
            if (child.ValueKind == JsonValueKind.Object && Get(child, "buckets").ValueKind == JsonValueKind.Array)
                return ParseQuotaSummary(child, "CLI", Text(Get(root, "planName")));
            var groups = ParseGroups(child);
            if (groups.Count > 0) return Build(groups, QuotaFetchStatus.Ok, "CLI", null) with { PlanName = Text(Get(root, "planName")) };
        }
        return Build(ParseGroups(root), QuotaFetchStatus.Ok, "CLI", null);
    }

    private static List<QuotaMetric> ParseGroups(JsonElement obj)
    {
        var result = new List<QuotaMetric>();
        void Add(string name, JsonElement value)
        {
            name = Text(Get(value, "label")) ?? Text(Get(value, "displayName")) ?? Text(Get(value, "name")) ?? Text(Get(value, "model")) ?? Text(Get(Get(value, "modelOrAlias"), "model")) ?? name;
            var quota = Get(value, "quotaInfo");
            if (quota.ValueKind != JsonValueKind.Object) quota = value;
            var reset = Get(quota, "resetTime");
            if (reset.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) reset = Get(quota, "remainingFractionResetTime");
            var metric = Metric(Family(name), Get(quota, "remainingFraction"), reset);
            if (metric is not null) result.Add(metric);
        }
        if (obj.ValueKind == JsonValueKind.Object)
            foreach (var item in obj.EnumerateObject()) Add(item.Name, item.Value);
        else if (obj.ValueKind == JsonValueKind.Array)
            foreach (var item in obj.EnumerateArray()) Add(Text(Get(item, "id")) ?? "other", item);
        return result;
    }
    private static QuotaMetric? Metric(string id, JsonElement fraction, JsonElement reset)
    {
        if (fraction.ValueKind != JsonValueKind.Number || !fraction.TryGetDouble(out var n) || !double.IsFinite(n)) return null;
        var remaining = Math.Clamp(n * 100, 0, 100);
        var (label, shortLabel) = id switch
        {
            "gemini-pro" => ("Gemini Pro", "Pro"), "gemini-flash" => ("Gemini Flash", "Flash"), "gemini" => ("Gemini", "Gemini"), "claude" => ("Claude", "Claude"),
            _ => (System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('-', ' ').Replace('_', ' ')), System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('-', ' ').Replace('_', ' ')))
        };
        return new(id, label, shortLabel, remaining, 100 - remaining, null, ParseTime(reset), true);
    }
    private static string Family(string name)
    {
        if (name.Contains("claude", StringComparison.OrdinalIgnoreCase)) return "claude";
        if (name.Contains("gemini", StringComparison.OrdinalIgnoreCase) && name.Contains("flash", StringComparison.OrdinalIgnoreCase)) return "gemini-flash";
        if (name.Contains("gemini", StringComparison.OrdinalIgnoreCase) && name.Contains("pro", StringComparison.OrdinalIgnoreCase)) return "gemini-pro";
        if (name.Contains("gemini", StringComparison.OrdinalIgnoreCase) || name.Contains("orchestrator", StringComparison.OrdinalIgnoreCase)) return "gemini";
        return string.IsNullOrWhiteSpace(name) ? "other" : name.ToLowerInvariant().Replace(' ', '-');
    }
    private static DateTimeOffset? ParseTime(JsonElement e)
    {
        try
        {
            if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var n)) return Math.Abs(n) >= 100000000000 ? DateTimeOffset.FromUnixTimeMilliseconds(n) : DateTimeOffset.FromUnixTimeSeconds(n);
            if (e.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(e.GetString(), out var d)) return d;
        }
        catch (ArgumentOutOfRangeException) { }
        catch (OverflowException) { }
        return null;
    }
    private static QuotaSnapshot Build(List<QuotaMetric> groups, QuotaFetchStatus status, string source, DateTimeOffset? updated)
    {
        if (groups.Count == 0) throw new InvalidOperationException();
        var ordered = groups.GroupBy(g => g.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(m => m.RemainingPercent).ThenByDescending(m => m.ResetsAt is not null).First()).OrderBy(g => g.Id switch { "gemini-pro" => 0, "gemini-flash" => 1, "gemini" => 2, "claude" => 3, _ => 4 }).ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase).ToArray();
        var lowest = ordered.OrderBy(g => g.RemainingPercent).ToArray();
        return new("antigravity", "Antigravity", "AG", status, source, lowest[0], lowest.Skip(1).FirstOrDefault(), Array.AsReadOnly(ordered), null, null, DateTimeOffset.UtcNow, updated, null);
    }
}
