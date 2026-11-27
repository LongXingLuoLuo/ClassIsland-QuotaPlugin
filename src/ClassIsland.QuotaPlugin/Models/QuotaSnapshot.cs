namespace ClassIsland.QuotaPlugin.Models;

public sealed record QuotaSnapshot(
    string ProviderId, string DisplayName, string ShortTag, QuotaFetchStatus Status,
    string SourceLabel, QuotaMetric? PrimaryMetric, QuotaMetric? SecondaryMetric,
    IReadOnlyList<QuotaMetric> Groups, string? PlanName, string? CreditsSummary,
    DateTimeOffset FetchedAt, DateTimeOffset? SourceUpdatedAt, string? ErrorMessage);
