using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClassIsland.QuotaPlugin.Models;

[assembly: InternalsVisibleTo("ClassIsland.QuotaPlugin.Tests")]

namespace ClassIsland.QuotaPlugin.Services.Providers;

public sealed class CodexQuotaProvider : IQuotaProvider
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10) };
    private const string SafeMcpKey = """(?:"(?<name>[A-Za-z0-9_-]+)"|'(?<name>[A-Za-z0-9_-]+)'|(?<name>[A-Za-z0-9_-]+))""";
    private const string TomlKey = """(?:[A-Za-z0-9_-]+|"(?:[^"\\]|\\.)*"|'[^']*')""";
    private const string DottedKey = @"(?:\s*\.\s*" + TomlKey + ")";
    private static readonly Regex McpTableHeader = new(
        @"^\s*\[\s*mcp_servers\s*\.\s*" + SafeMcpKey + DottedKey + @"*\s*\]\s*$");
    private static readonly Regex McpParentTable = new(@"^\s*\[\s*mcp_servers\s*\]\s*$");
    private static readonly Regex McpDottedAssignment = new(@"^\s*" + SafeMcpKey + DottedKey + @"+\s*=");
    private const string Unavailable = "Codex 额度不可用";
    private readonly CodexLocalCacheStore? _cache;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<PluginSettings, CancellationToken, Task<QuotaSnapshot>> _web;
    private readonly Func<PluginSettings, CancellationToken, Task<QuotaSnapshot>> _cli;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset? _webRetryAt;
    private QuotaSnapshot? _last;

    public CodexQuotaProvider() : this(null) { }

    public CodexQuotaProvider(CodexLocalCacheStore? cache = null, Func<DateTimeOffset>? now = null,
        Func<PluginSettings, CancellationToken, Task<QuotaSnapshot>>? web = null,
        Func<PluginSettings, CancellationToken, Task<QuotaSnapshot>>? cli = null)
    {
        _cache = cache;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _web = web ?? FetchWebAsync;
        _cli = cli ?? FetchCliAsync;
    }

    public string ProviderId => "codex";
    public string DisplayName => "Codex";
    public string ShortTag => "CX";

    public Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct) => FetchAsync(settings, false, ct);

    public async Task<QuotaSnapshot> FetchAsync(PluginSettings settings, bool force, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var webFailure = "disabled";
            if (settings.EnableCodexWebFallback)
            {
                if (force || _webRetryAt is null || _webRetryAt <= _now())
                {
                    var (web, failure) = await AttemptAsync(_web, settings, true, ct).ConfigureAwait(false);
                    if (web is not null)
                    {
                        _webRetryAt = null;
                        return await RememberAsync(web, ct).ConfigureAwait(false);
                    }
                    webFailure = failure ?? "failed";
                }
                else webFailure = "backoff_429";
            }

            var (cli, cliFailure) = await AttemptAsync(_cli, settings, false, ct).ConfigureAwait(false);
            if (cli is not null) return await RememberAsync(cli, ct).ConfigureAwait(false);
            var diagnostic = $"{Unavailable} (web={webFailure}, cli={cliFailure})";

            var now = _now();
            if (_last is not null)
                return _last with { Status = QuotaFetchStatus.Cached, SourceUpdatedAt = _last.FetchedAt, FetchedAt = now, ErrorMessage = diagnostic };
            if (_cache is not null && await _cache.ReadAsync(ct).ConfigureAwait(false) is { } cached)
                return cached with { FetchedAt = now, ErrorMessage = diagnostic };
            return new(ProviderId, DisplayName, ShortTag, QuotaFetchStatus.Unavailable, "", null, null,
                Array.Empty<QuotaMetric>(), null, null, now, null, diagnostic);
        }
        finally { _gate.Release(); }
    }

    private async Task<(QuotaSnapshot? Snapshot, string? Failure)> AttemptAsync(
        Func<PluginSettings, CancellationToken, Task<QuotaSnapshot>> fetch, PluginSettings settings, bool web, CancellationToken ct)
    {
        try { return (await fetch(settings, ct).ConfigureAwait(false), null); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HttpRequestException e) when (web && e.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var now = _now();
            var retryAfter = (e as WebRateLimitedException)?.RetryAfter;
            var delay = retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - now : TimeSpan.FromSeconds(300));
            _webRetryAt = now.AddSeconds(Math.Clamp(delay.TotalSeconds, 0, 1800));
            return (null, "http_429");
        }
        catch (HttpRequestException e) when (web && e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return (null, $"http_{(int)e.StatusCode.Value}");
        }
        catch (Exception e) when (web && e is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, "auth_file_missing");
        }
        catch (FileNotFoundException) when (!web) { return (null, "executable_missing"); }
        catch (Exception e) when (!web && e is OperationCanceledException or TimeoutException)
        {
            return (null, "timeout");
        }
        catch { return (null, "failed"); }
    }

    private async Task<QuotaSnapshot> RememberAsync(QuotaSnapshot snapshot, CancellationToken ct)
    {
        _last = CodexLocalCacheStore.Sanitize(snapshot) with
        {
            Status = QuotaFetchStatus.Ok, FetchedAt = _now(), SourceUpdatedAt = null, ErrorMessage = null
        };
        if (_cache is not null) await _cache.WriteAsync(_last, ct).ConfigureAwait(false);
        return _last;
    }

    internal sealed class WebRateLimitedException(RetryConditionHeaderValue? retryAfter)
        : HttpRequestException(null, null, HttpStatusCode.TooManyRequests)
    {
        public RetryConditionHeaderValue? RetryAfter { get; } = retryAfter;
    }

    internal static string? FindExecutable(string configured, IEnumerable<string>? candidateDirectories = null)
    {
        if (File.Exists(configured)) return configured;
        var dirs = (candidateDirectories ?? DefaultExecutableDirectories()).ToArray();
        foreach (var name in OperatingSystem.IsWindows() ? new[] { "codex.exe", "codex.cmd", "codex.bat" } : new[] { "codex" })
        foreach (var dir in dirs)
        {
            try { var path = Path.Combine(dir.Trim('"'), name); if (File.Exists(path)) return path; }
            catch (ArgumentException) { }
        }
        return null;
    }

    private static IEnumerable<string> DefaultExecutableDirectories()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            yield return dir;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData)) yield return Path.Combine(appData, "npm");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, ".npm-global", "bin");
    }

    internal static string[] BuildMcpDisableArguments(IEnumerable<string> configLines)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var arguments = new List<string>();
        var multilineQuote = '\0';
        var bracketDepth = 0;
        var inParentTable = false;
        foreach (var line in configLines)
        {
            var continuedValue = multilineQuote != '\0' || bracketDepth > 0;
            var comment = FindTomlComment(line, ref multilineQuote, ref bracketDepth);
            if (continuedValue) continue;
            var statement = line[..comment].TrimStart();
            Match match;
            if (statement.StartsWith('['))
            {
                inParentTable = McpParentTable.IsMatch(statement);
                match = McpTableHeader.Match(statement);
            }
            else
            {
                if (!inParentTable) continue;
                match = McpDottedAssignment.Match(statement);
            }

            if (!match.Success) continue;
            var name = match.Groups["name"].Value;
            if (!names.Add(name)) continue;
            arguments.Add("-c");
            arguments.Add($"mcp_servers.{name}.enabled=false");
        }
        return arguments.ToArray();
    }

    private static int FindTomlComment(string line, ref char multilineQuote, ref int bracketDepth)
    {
        var quote = multilineQuote;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (quote == '"' && ch == '\\')
            {
                i++;
                continue;
            }
            if (quote == '\0')
            {
                if (ch == '#') return i;
                if (ch == '[') bracketDepth++;
                if (ch == ']') bracketDepth--;
            }
            if (ch is not ('"' or '\'') || (quote != '\0' && ch != quote)) continue;

            var triple = i + 2 < line.Length && line[i + 1] == ch && line[i + 2] == ch;
            if (multilineQuote != '\0')
            {
                if (!triple) continue;
                i += 2;
                while (i + 1 < line.Length && line[i + 1] == ch) i++;
                quote = multilineQuote = '\0';
            }
            else if (quote == '\0' && triple)
            {
                quote = multilineQuote = ch;
                i += 2;
            }
            else
            {
                quote = quote == '\0' ? ch : '\0';
            }
        }
        return line.Length;
    }

    private static string[] ReadMcpDisableArguments()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "config.toml");
        try { return BuildMcpDisableArguments(File.ReadLines(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static ProcessStartInfo CreateCliStartInfo(string executable, IReadOnlyList<string> mcpArguments)
    {
        var isBatch = OperatingSystem.IsWindows() && (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase));
        var psi = new ProcessStartInfo
        {
            FileName = isBatch ? Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe" : executable,
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        if (isBatch)
        {
            if (executable.Contains('"') || executable.IndexOfAny(new[] { '\r', '\n', '&', '|', '<', '>', '%', '!' }) >= 0) throw new InvalidOperationException();
            var overrides = string.Concat(mcpArguments.Chunk(2).Select(pair => $" -c \"{pair[1]}\""));
            psi.Arguments = $"/d /v:off /s /c \"\"{executable}\" app-server{overrides}\"";
        }
        else
        {
            psi.ArgumentList.Add("app-server");
            foreach (var argument in mcpArguments) psi.ArgumentList.Add(argument);
        }
        return psi;
    }

    private static async Task<QuotaSnapshot> FetchCliAsync(PluginSettings settings, CancellationToken ct)
    {
        var executable = FindExecutable(settings.CodexExecutablePath) ?? throw new FileNotFoundException();
        var psi = CreateCliStartInfo(executable, ReadMcpDisableArguments());
        using var process = Process.Start(psi) ?? throw new InvalidOperationException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            _ = DrainErrorAsync(process.StandardError, timeout.Token);
            await process.StandardInput.WriteLineAsync("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"classisland-quota-monitor","version":"0.1.0"}}}""".AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            using var initialized = await ReadResponseAsync(process, 1, timeout.Token);
            await process.StandardInput.WriteLineAsync("""{"method":"initialized"}""".AsMemory(), timeout.Token);
            await process.StandardInput.WriteLineAsync("""{"id":2,"method":"account/rateLimits/read"}""".AsMemory(), timeout.Token);
            await process.StandardInput.FlushAsync(timeout.Token);
            using var response = await ReadResponseAsync(process, 2, timeout.Token);
            return CodexQuotaParser.ParseAppServer(response.RootElement);
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
    }

    private static async Task DrainErrorAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            var buffer = new char[1024];
            while (await reader.ReadAsync(buffer.AsMemory(), ct) != 0) { }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException) { }
    }

    private static async Task<JsonDocument> ReadResponseAsync(Process process, int id, CancellationToken ct)
    {
        while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); } catch (JsonException) { continue; }
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("id", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) && n == id)
            {
                if (doc.RootElement.TryGetProperty("error", out _)) { doc.Dispose(); throw new InvalidOperationException(); }
                return doc;
            }
            doc.Dispose();
        }
        throw new InvalidOperationException();
    }

    private static Task<QuotaSnapshot> FetchWebAsync(PluginSettings settings, CancellationToken ct) =>
        FetchWebAsync(settings, Http, ct);

    internal static async Task<QuotaSnapshot> FetchWebAsync(PluginSettings settings, HttpClient http, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        ct = timeout.Token;
        var path = string.IsNullOrWhiteSpace(settings.CodexAuthFilePath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex", "auth.json")
            : settings.CodexAuthFilePath;
        await using var stream = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Object ||
            !tokens.TryGetProperty("access_token", out var access) || access.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(access.GetString())) throw new InvalidOperationException();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://chatgpt.com/backend-api/wham/usage");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access.GetString());
        if (tokens.TryGetProperty("account_id", out var account) && account.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(account.GetString()))
            request.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", account.GetString());
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new WebRateLimitedException(response.Headers.RetryAfter);
        response.EnsureSuccessStatusCode();
        await using var responseStream = await response.Content.ReadAsStreamAsync(ct);
        using var json = await JsonDocument.ParseAsync(responseStream, cancellationToken: ct);
        return CodexQuotaParser.ParseWeb(json.RootElement);
    }
}

public static class CodexQuotaParser
{
    public static QuotaSnapshot ParseAppServer(JsonElement root)
    {
        var result = Get(root, "result");
        var limits = Get(result, "rateLimits");
        var metrics = new List<QuotaMetric>();
        AddWindow(metrics, Get(limits, "primary"), false, "primary");
        AddWindow(metrics, Get(limits, "secondary"), false, "secondary");
        var main = metrics.ToArray();
        var mainId = Text(Get(limits, "limitId"));
        var byId = Get(result, "rateLimitsByLimitId");
        if (byId.ValueKind == JsonValueKind.Object)
            foreach (var entry in byId.EnumerateObject())
            {
                if (main.Length > 0 && mainId is not null && string.Equals(entry.Name, mainId, StringComparison.OrdinalIgnoreCase)) continue;
                var before = metrics.Count;
                AddWindow(metrics, Get(entry.Value, "primary"), false, entry.Name + "-primary");
                AddWindow(metrics, Get(entry.Value, "secondary"), false, entry.Name + "-secondary");
                if (main.Length == 0 && metrics.Count > before)
                {
                    main = metrics.Skip(before).ToArray();
                    limits = entry.Value;
                }
            }
        return Build(metrics, Get(limits, "planType"), Get(limits, "credits"), "CLI", main);
    }

    public static QuotaSnapshot ParseWeb(JsonElement root)
    {
        var limits = Get(root, "rate_limit");
        var metrics = new List<QuotaMetric>();
        AddWindow(metrics, Get(limits, "primary_window"), true, "primary");
        AddWindow(metrics, Get(limits, "secondary_window"), true, "secondary");
        return Build(metrics, Get(root, "plan_type"), Get(root, "credits"), "接口");
    }

    private static QuotaSnapshot Build(List<QuotaMetric> metrics, JsonElement plan, JsonElement credits, string source, IReadOnlyList<QuotaMetric>? main = null)
    {
        if (metrics.Count == 0) throw new InvalidOperationException();
        var ordered = (main is { Count: > 0 } ? main : metrics).OrderBy(m => m.WindowDurationMinutes ?? int.MaxValue).ToArray();
        return new("codex", "Codex", "CX", QuotaFetchStatus.Ok, source, ordered[0], ordered.Skip(1).FirstOrDefault(),
            metrics.AsReadOnly(), Text(plan), Credits(credits), DateTimeOffset.UtcNow, null, null);
    }
    private static void AddWindow(List<QuotaMetric> metrics, JsonElement window, bool web, string id)
    {
        if (window.ValueKind != JsonValueKind.Object) return;
        var used = Get(window, web ? "used_percent" : "usedPercent");
        if (used.ValueKind != JsonValueKind.Number || !used.TryGetDouble(out var value) || !double.IsFinite(value)) return;
        var duration = Get(window, web ? "limit_window_seconds" : "windowDurationMins");
        int? minutes = duration.ValueKind == JsonValueKind.Number && duration.TryGetInt32(out var n) && n >= 0
            ? web ? n / 60 : n : null;
        var reset = Get(window, web ? "reset_at" : "resetsAt");
        DateTimeOffset? resets = null;
        if (reset.ValueKind == JsonValueKind.Number && reset.TryGetInt64(out var epoch))
        {
            try { resets = DateTimeOffset.FromUnixTimeSeconds(epoch); } catch (ArgumentOutOfRangeException) { }
        }
        else if (reset.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(reset.GetString(), out var parsed)) resets = parsed;
        var label = WindowLabel(minutes);
        metrics.Add(new(id, label, label, Math.Clamp(100 - value, 0, 100), Math.Clamp(value, 0, 100), minutes, resets, true));
    }

    internal static string WindowLabel(int? minutes) => minutes switch
    {
        null => "额度",
        <= 360 => "5h",
        >= 1440 => "7d",
        _ => $"{minutes / 60}h"
    };

    private static JsonElement Get(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement element) => element.ValueKind == JsonValueKind.String ? element.GetString() : null;
    private static string? Credits(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        var unlimited = Get(value, "unlimited");
        if (unlimited.ValueKind == JsonValueKind.True) return "无限";
        var balance = Get(value, "balance");
        return balance.ValueKind switch { JsonValueKind.String => balance.GetString(), JsonValueKind.Number => balance.GetRawText(), _ => null };
    }
}
