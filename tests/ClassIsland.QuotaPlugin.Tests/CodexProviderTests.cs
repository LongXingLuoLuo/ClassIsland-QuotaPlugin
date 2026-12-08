using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;
using ClassIsland.QuotaPlugin.Services;
using ClassIsland.QuotaPlugin.Services.Providers;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public sealed class CodexProviderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "codex-quota-tests-" + Guid.NewGuid());
    private string Sessions => Path.Combine(_directory, "sessions");
    private PluginSettings Settings => new() { CodexSessionsDirectory = Sessions };
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);

    private async Task<string> WriteSession(string name, params string[] lines)
    {
        var path = Path.Combine(Sessions, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllLinesAsync(path, lines);
        return path;
    }

    private static string Event(int used, int second) =>
        $$$$"""{"timestamp":"2026-12-08T20:49:{{{{second:00}}}}Z","type":"event_msg","payload":{"type":"token_count","rate_limits":{"limit_id":"codex","primary":{"used_percent":{{{{used}}}},"window_minutes":10080,"resets_at":1796888290},"secondary":null,"plan_type":"prolite"}}}""";

    [Fact]
    public async Task SelectsNewestTimestampWithinAndAcrossFilesBeforeUndatedRecords()
    {
        var latest = await WriteSession("2026/12/08/rollout-latest.jsonl", Event(30, 57), Event(10, 55),
            """{"payload":{"rate_limits":null}}""", """{"rate_limits":{"primary":{"used_percent":75}}}""");
        var laterWrite = await WriteSession("rollout-later-write.jsonl", Event(40, 56));
        var undated = await WriteSession("rollout-undated.jsonl", """{"rate_limits":{"primary":{"used_percent":90}}}""");
        File.SetLastWriteTimeUtc(latest, Start.AddMinutes(-2).UtcDateTime);
        File.SetLastWriteTimeUtc(laterWrite, Start.UtcDateTime);
        File.SetLastWriteTimeUtc(undated, Start.AddMinutes(1).UtcDateTime);

        var result = await new CodexQuotaProvider().FetchAsync(Settings, default);
        Assert.Equal(QuotaFetchStatus.Ok, result.Status);
        Assert.Equal("本地日志", result.SourceLabel);
        Assert.Equal(70, result.PrimaryMetric!.RemainingPercent);
        Assert.Equal(DateTimeOffset.Parse("2026-12-08T20:49:57Z"), result.SourceUpdatedAt);
    }

    [Fact]
    public async Task MalformedJsonAndUnpairedSurrogatesDoNotInterruptScan()
    {
        await WriteSession("rollout-damaged.jsonl", Event(10, 55), """{"payload":""",
            """{"timestamp":"2026-12-08T20:49:59Z","rate_limits":{"primary":{"used_percent":95},"plan_type":"\uD800"}}""",
            Event(25, 57),
            """{"timestamp":"\uDC00","rate_limits":{"primary":{"used_percent":90}}}""");

        var result = await new CodexQuotaProvider().FetchAsync(Settings, default);
        Assert.Equal(QuotaFetchStatus.Ok, result.Status);
        Assert.Equal(75, result.PrimaryMetric!.RemainingPercent);
    }

    [Fact]
    public async Task UndatedRecordsFallBackToNewestFilesWriteTime()
    {
        var oldFile = await WriteSession("rollout-older.jsonl", """{"rate_limits":{"primary":{"used_percent":30}}}""");
        var newFile = await WriteSession("rollout-newer.jsonl", """{"rate_limits":{"primary":{"used_percent":40}}}""",
            """{"rate_limits":{"primary":{"used_percent":50}}}""");
        File.SetLastWriteTimeUtc(oldFile, Start.UtcDateTime);
        File.SetLastWriteTimeUtc(newFile, Start.AddMinutes(1).UtcDateTime);

        var result = await new CodexQuotaProvider().FetchAsync(Settings, default);
        Assert.Equal(50, result.PrimaryMetric!.RemainingPercent);
        Assert.Equal(Start.AddMinutes(1), result.SourceUpdatedAt);
    }

    [Fact]
    public async Task ReusesUnchangedFileResultsIncludingEmptyResultsAndEvictsOutsideWindow()
    {
        var reads = new Dictionary<string, int>();
        var provider = new CodexQuotaProvider(null, readSession: (path, _) =>
        {
            reads[path] = reads.GetValueOrDefault(path) + 1;
            return Task.FromResult<QuotaSnapshot?>(null);
        });
        var oldest = await WriteSession("rollout-oldest.jsonl", "{}");
        File.SetLastWriteTimeUtc(oldest, Start.UtcDateTime);
        var other = await WriteSession("rollout-other.jsonl", "{}");
        File.SetLastWriteTimeUtc(other, Start.AddMinutes(1).UtcDateTime);

        await provider.FetchAsync(Settings, default);
        await provider.FetchAsync(Settings, default);
        Assert.Equal(1, reads[oldest]);
        Assert.Equal(1, reads[other]);

        File.SetLastWriteTimeUtc(other, Start.AddMinutes(2).UtcDateTime);
        await provider.FetchAsync(Settings, default);
        Assert.Equal(2, reads[other]);
        await File.AppendAllTextAsync(other, "{}\n");
        File.SetLastWriteTimeUtc(other, Start.AddMinutes(2).UtcDateTime);
        await provider.FetchAsync(Settings, default);
        Assert.Equal(3, reads[other]);

        var added = new List<string>();
        for (var i = 0; i < 24; i++)
        {
            var path = await WriteSession($"rollout-extra-{i}.jsonl", "{}");
            File.SetLastWriteTimeUtc(path, Start.AddMinutes(3).UtcDateTime);
            added.Add(path);
        }
        await provider.FetchAsync(Settings, default);
        Assert.Equal(1, reads[oldest]);
        Assert.All(added, path => Assert.Equal(1, reads[path]));
        File.Delete(added[0]);
        await provider.FetchAsync(Settings, default);
        Assert.Equal(2, reads[oldest]);
        Assert.Equal(3, reads[other]);
    }

    [Fact]
    public async Task ScansOnlyTwentyFiveMostRecentlyWrittenSessions()
    {
        for (var i = 0; i <= 25; i++)
        {
            var path = await WriteSession($"rollout-{i}.jsonl", i == 0 ? Event(10, 57) : "{}");
            File.SetLastWriteTimeUtc(path, Start.AddMinutes(i).UtcDateTime);
        }
        var result = await new CodexQuotaProvider().FetchAsync(Settings, default);
        Assert.Equal(QuotaFetchStatus.Unavailable, result.Status);
        Assert.Equal("会话日志中暂无额度记录", result.ErrorMessage);
    }

    [Fact]
    public async Task ReadsAnOpenSessionWithWriteAccess()
    {
        var path = await WriteSession("rollout-writing.jsonl", Event(10, 57));
        using var writer = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var provider = new CodexQuotaProvider();
        Assert.Equal(90, (await provider.FetchAsync(Settings, default)).PrimaryMetric!.RemainingPercent);

        writer.Seek(0, SeekOrigin.End);
        await writer.WriteAsync(System.Text.Encoding.UTF8.GetBytes(Event(25, 58) + "\n"));
        await writer.FlushAsync();
        Assert.Equal(75, (await provider.FetchAsync(Settings, default)).PrimaryMetric!.RemainingPercent);
    }

    [Fact]
    public async Task MissingLogsFallBackToSanitizedMemoryAndDiskWithEventTimestamp()
    {
        var path = await WriteSession("rollout-cache.jsonl",
            """{"timestamp":"2026-12-08T20:49:57Z","payload":{"rate_limits":{"primary":{"used_percent":25,"window_minutes":300},"plan_type":"private@example.com","credits":{"balance":"Bearer fixture-secret"}}}}""");
        var store = new CodexLocalCacheStore(_directory);
        var now = Start;
        var provider = new CodexQuotaProvider(store, () => now);
        var fresh = await provider.FetchAsync(Settings, default);
        var cacheJson = await File.ReadAllTextAsync(store.CachePath);
        using var cache = JsonDocument.Parse(cacheJson);
        Assert.Equal(new[] { "PlanName", "CreditsSummary", "UpdatedAt", "Groups" }, cache.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(new[] { "Id", "Label", "ShortLabel", "RemainingPercent", "UsedPercent", "WindowMinutes", "ResetsAt", "IsAvailable" },
            cache.RootElement.GetProperty("Groups")[0].EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain("fixture-secret", cacheJson);
        Assert.DoesNotContain("@", cacheJson);

        File.Delete(path);
        now = now.AddMinutes(5);
        var memory = await provider.FetchAsync(Settings, default);
        var disk = await new CodexQuotaProvider(store, () => now).FetchAsync(Settings, default);
        Assert.Equal(QuotaFetchStatus.Ok, fresh.Status);
        Assert.Equal("本地缓存", disk.SourceLabel);
        Assert.All(new[] { memory, disk }, snapshot =>
        {
            Assert.Equal(QuotaFetchStatus.Cached, snapshot.Status);
            Assert.Equal(75, snapshot.PrimaryMetric!.RemainingPercent);
            Assert.Equal(fresh.SourceUpdatedAt, snapshot.SourceUpdatedAt);
            Assert.Equal(now, snapshot.FetchedAt);
            Assert.Equal("未找到 Codex 会话日志", snapshot.ErrorMessage);
        });
        Assert.All(new[] { fresh, memory, disk }, snapshot =>
        {
            Assert.Null(snapshot.PlanName);
            Assert.Null(snapshot.CreditsSummary);
        });
        Assert.Equal(cacheJson, await File.ReadAllTextAsync(store.CachePath));
    }

    [Fact]
    public async Task MissingDirectoryWithoutCacheIsUnavailable()
    {
        var result = await new CodexQuotaProvider().FetchAsync(Settings, default);
        Assert.Equal(QuotaFetchStatus.Unavailable, result.Status);
        Assert.Equal("未找到 Codex 会话日志", result.ErrorMessage);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
