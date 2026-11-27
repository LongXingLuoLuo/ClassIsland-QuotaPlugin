namespace ClassIsland.QuotaPlugin.Models;

public sealed record QuotaMetric(
    string Id, string Label, string ShortLabel, double? RemainingPercent,
    double? UsedPercent, int? WindowDurationMinutes, DateTimeOffset? ResetsAt, bool IsAvailable)
{
    public double? GetDisplayPercent(PercentDisplayMode mode)
    {
        var value = mode == PercentDisplayMode.Remaining ? RemainingPercent : UsedPercent;
        return value is { } v && double.IsFinite(v) ? Math.Clamp(v, 0, 100) : null;
    }

    public string? FormatCountdown(DateTimeOffset? now = null)
    {
        if (ResetsAt is not { } reset) return null;
        var minutes = Math.Max(0, (long)Math.Ceiling((reset - (now ?? DateTimeOffset.UtcNow)).TotalMinutes));
        if (minutes >= 1440) return $"{minutes / 1440}d{minutes % 1440 / 60}h";
        if (minutes >= 60) return $"{minutes / 60}h{minutes % 60}m";
        return $"{minutes}m";
    }

    public QuotaHealthLevel GetHealthLevel(double warningThresholdPercent, double criticalThresholdPercent)
    {
        var remaining = GetDisplayPercent(PercentDisplayMode.Remaining);
        if (!IsAvailable || remaining is null) return QuotaHealthLevel.Unknown;
        if (remaining <= criticalThresholdPercent) return QuotaHealthLevel.Critical;
        return remaining <= warningThresholdPercent ? QuotaHealthLevel.Warning : QuotaHealthLevel.Normal;
    }
}
