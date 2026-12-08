using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;

[assembly: InternalsVisibleTo("ClassIsland.QuotaPlugin.Tests")]

namespace ClassIsland.QuotaPlugin.Services.Providers;

public sealed class CodexQuotaProvider : IQuotaProvider
{
    private const string LogsMissing = "未找到 Codex 会话日志";
    private const string QuotaMissing = "会话日志中暂无额度记录";
    private readonly CodexLocalCacheStore? _cache;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<string, CancellationToken, Task<QuotaSnapshot?>> _readSession;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, ParsedSession> _parsedSessions = new(StringComparer.Ordinal);
    private QuotaSnapshot? _last;

    private sealed record ParsedSession(DateTime LastWriteTimeUtc, long Length, QuotaSnapshot? Record);

    public CodexQuotaProvider() : this(null) { }

    public CodexQuotaProvider(CodexLocalCacheStore? cache, Func<DateTimeOffset>? now = null,
        Func<string, CancellationToken, Task<QuotaSnapshot?>>? readSession = null)
    {
        _cache = cache;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _readSession = readSession ?? ReadSessionAsync;
    }

    public string ProviderId => "codex";
    public string DisplayName => "Codex";
    public string ShortTag => "CX";

    public Task<QuotaSnapshot> FetchAsync(PluginSettings settings, bool force, CancellationToken ct) =>
        FetchAsync(settings, ct);

    public async Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (snapshot, diagnostic) = await FindQuotaAsync(settings.CodexSessionsDirectory, ct).ConfigureAwait(false);
            var now = _now();
            if (snapshot is not null)
            {
                _last = snapshot with { Status = QuotaFetchStatus.Ok, FetchedAt = now };
                if (_cache is not null) await _cache.WriteAsync(_last, ct).ConfigureAwait(false);
                return _last;
            }

            if (_last is not null)
                return _last with
                {
                    Status = QuotaFetchStatus.Cached, FetchedAt = now,
                    SourceUpdatedAt = _last.SourceUpdatedAt ?? _last.FetchedAt, ErrorMessage = diagnostic
                };
            if (_cache is not null && await _cache.ReadAsync(ct).ConfigureAwait(false) is { } cached)
                return cached with { FetchedAt = now, ErrorMessage = diagnostic };
            return new(ProviderId, DisplayName, ShortTag, QuotaFetchStatus.Unavailable, "", null, null,
                [], null, null, now, null, diagnostic);
        }
        finally { _gate.Release(); }
    }

    private async Task<(QuotaSnapshot? Snapshot, string Diagnostic)> FindQuotaAsync(string configuredDirectory, CancellationToken ct)
    {
        var directory = string.IsNullOrWhiteSpace(configuredDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "sessions")
            : configuredDirectory;
        FileInfo[] files;
        try
        {
            directory = Path.GetFullPath(directory);
            if (OperatingSystem.IsWindows() &&
                (directory.StartsWith(@"\\", StringComparison.Ordinal) ||
                 new DriveInfo(Path.GetPathRoot(directory)!).DriveType == DriveType.Network))
                return NoSessions("Codex 会话日志目录须位于本机");
            if (!Directory.Exists(directory)) return NoSessions(LogsMissing);
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
            };
            files = new DirectoryInfo(directory).EnumerateFiles("*.jsonl", options)
                .OrderByDescending(file => file.LastWriteTimeUtc).Take(25).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return NoSessions("无法读取 Codex 会话日志目录");
        }

        if (files.Length == 0) return NoSessions(LogsMissing);
        var currentPaths = files.Select(file => file.FullName).ToHashSet(StringComparer.Ordinal);
        foreach (var path in _parsedSessions.Keys.Where(path => !currentPaths.Contains(path)).ToArray())
            _parsedSessions.Remove(path);

        QuotaSnapshot? latest = null;
        DateTimeOffset? latestFileTime = null;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var path = file.FullName;
                // Windows directory enumeration can report stale metadata while a session is open for writing.
                file.Refresh();
                var writeTime = file.LastWriteTimeUtc;
                var length = file.Length;
                if (!_parsedSessions.TryGetValue(path, out var parsed) ||
                    parsed.LastWriteTimeUtc != writeTime || parsed.Length != length)
                {
                    _parsedSessions.Remove(path);
                    var record = await _readSession(path, ct).ConfigureAwait(false);
                    parsed = new(writeTime, length, record is null ? null : CodexLocalCacheStore.Sanitize(record));
                    _parsedSessions[path] = parsed;
                }

                var candidate = parsed.Record;
                if (candidate is null) continue;
                // The files are already sorted by write time, which breaks ties and ranks undated records.
                if (latest is not null && (candidate.SourceUpdatedAt is not { } eventTime ||
                    (latest.SourceUpdatedAt is { } latestTime && eventTime <= latestTime))) continue;
                latest = candidate;
                latestFileTime = writeTime;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return (latest is null ? null : latest with { SourceUpdatedAt = latest.SourceUpdatedAt ?? latestFileTime }, QuotaMissing);
    }

    private (QuotaSnapshot? Snapshot, string Diagnostic) NoSessions(string diagnostic)
    {
        _parsedSessions.Clear();
        return (null, diagnostic);
    }

    private static async Task<QuotaSnapshot?> ReadSessionAsync(string path, CancellationToken ct)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream);
        QuotaSnapshot? last = null;
        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var document = JsonDocument.Parse(line);
                var record = CodexQuotaParser.ParseSessionEvent(document.RootElement);
                if (record is not null && (last?.SourceUpdatedAt is not { } lastTime ||
                    (record.SourceUpdatedAt is { } eventTime && eventTime >= lastTime)))
                    last = record;
            }
            // Partial JSON and malformed values (including invalid Unicode) affect only this line.
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
        return last;
    }
}

public static class CodexQuotaParser
{
    public static QuotaSnapshot? ParseSessionEvent(JsonElement root)
    {
        var timestamp = ReadTime(Get(root, "timestamp"));
        return ParseLimits(Get(Get(root, "payload"), "rate_limits"), timestamp)
            ?? ParseLimits(Get(root, "rate_limits"), timestamp);
    }

    private static QuotaSnapshot? ParseLimits(JsonElement limits, DateTimeOffset? timestamp)
    {
        var primary = ReadWindow(Get(limits, "primary"), "primary");
        var secondary = ReadWindow(Get(limits, "secondary"), "secondary");
        if (primary is null && secondary is null) return null;
        var groups = new[] { primary, secondary }.OfType<QuotaMetric>()
            .OrderBy(metric => metric.WindowDurationMinutes ?? int.MaxValue).ToArray();
        return new("codex", "Codex", "CX", QuotaFetchStatus.Ok, "本地日志", groups[0], groups.ElementAtOrDefault(1),
            Array.AsReadOnly(groups), Text(Get(limits, "plan_type")), Credits(Get(limits, "credits")),
            DateTimeOffset.UtcNow, timestamp, null);
    }

    private static QuotaMetric? ReadWindow(JsonElement window, string id)
    {
        var used = Get(window, "used_percent");
        if (used.ValueKind != JsonValueKind.Number || !used.TryGetDouble(out var value) || !double.IsFinite(value))
            return null;
        var duration = Get(window, "window_minutes");
        int? minutes = duration.ValueKind == JsonValueKind.Number && duration.TryGetInt32(out var n) && n > 0 ? n : null;
        var label = WindowLabel(minutes);
        return new(id, label, label, Math.Clamp(100 - value, 0, 100), Math.Clamp(value, 0, 100),
            minutes, ReadTime(Get(window, "resets_at")), true);
    }

    internal static string WindowLabel(int? minutes) => minutes switch
    {
        null => "额度",
        300 => "5h",
        10080 => "7d",
        >= 1440 when minutes % 1440 == 0 => $"{minutes / 1440}d",
        >= 60 when minutes % 60 == 0 => $"{minutes / 60}h",
        _ => $"{minutes}m"
    };

    private static DateTimeOffset? ReadTime(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var epoch))
        {
            try { return DateTimeOffset.FromUnixTimeSeconds(epoch); }
            catch (ArgumentOutOfRangeException) { }
        }
        if (value.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            return date;
        return null;
    }

    private static JsonElement Get(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement element) => element.ValueKind == JsonValueKind.String ? element.GetString() : null;
    private static string? Credits(JsonElement value)
    {
        if (Get(value, "unlimited").ValueKind == JsonValueKind.True) return "无限";
        var balance = Get(value, "balance");
        return balance.ValueKind == JsonValueKind.Number ? balance.GetRawText() : Text(balance);
    }
}
