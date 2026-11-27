using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services.Providers;

public sealed class CodexQuotaProvider : IQuotaProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    public string ProviderId => "codex";
    public string DisplayName => "Codex";
    public string ShortTag => "CX";

    public async Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct)
    {
        try { return await FetchCliAsync(settings, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* Never expose process output or credentials in errors. */ }
        if (settings.EnableCodexWebFallback)
        {
            try { return await FetchWebAsync(settings, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        return new(ProviderId, DisplayName, ShortTag, QuotaFetchStatus.Unavailable, "", null, null,
            Array.Empty<QuotaMetric>(), null, null, DateTimeOffset.UtcNow, null, "Codex 额度不可用");
    }

    private static string? FindExecutable(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData)) dirs.Add(Path.Combine(appData, "npm"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        dirs.Add(Path.Combine(home, ".npm-global", "bin"));
        foreach (var dir in dirs)
        foreach (var name in OperatingSystem.IsWindows() ? new[] { "codex.exe", "codex.cmd", "codex.bat" } : new[] { "codex" })
        {
            try { var path = Path.Combine(dir.Trim('"'), name); if (File.Exists(path)) return path; }
            catch (ArgumentException) { }
        }
        return null;
    }

    private static async Task<QuotaSnapshot> FetchCliAsync(PluginSettings settings, CancellationToken ct)
    {
        var executable = FindExecutable(settings.CodexExecutablePath) ?? throw new InvalidOperationException();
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
            psi.Arguments = $"/d /s /c \"\"{executable}\" app-server\"";
        }
        else psi.ArgumentList.Add("app-server");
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

    private static async Task<QuotaSnapshot> FetchWebAsync(PluginSettings settings, CancellationToken ct)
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
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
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
        var label = minutes switch
        {
            null => "额度",
            <= 360 => "5h",
            >= 1440 => "7d",
            _ => $"{minutes / 60}h"
        };
        metrics.Add(new(id, label, label, Math.Clamp(100 - value, 0, 100), Math.Clamp(value, 0, 100), minutes, resets, true));
    }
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
