using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services.Providers;

public sealed class AntigravityQuotaProvider : IQuotaProvider
{
    private readonly AntigravityLocalCacheStore? _cache;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<CancellationToken, Task<QuotaSnapshot?>> _local;
    private readonly Func<PluginSettings, CancellationToken, Task<QuotaSnapshot?>> _cli;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset? _localAttempt, _cliAttempt;
    private QuotaSnapshot? _last;
    public AntigravityQuotaProvider(AntigravityLocalCacheStore? cache = null, Func<DateTimeOffset>? now = null,
        Func<CancellationToken, Task<QuotaSnapshot?>>? local = null,
        Func<PluginSettings, CancellationToken, Task<QuotaSnapshot?>>? cli = null)
    {
        _cache = cache;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _local = local ?? LocalAsync;
        _cli = cli ?? CliAsync;
    }
    public string ProviderId => "antigravity";
    public string DisplayName => "Antigravity";
    public string ShortTag => "AG";
    // Drive the primary channel even when CLI was the most recent successful source.
    public TimeSpan GetRefreshInterval(PluginSettings settings, QuotaSnapshot? lastSnapshot) =>
        TimeSpan.FromSeconds(settings.EnableAntigravityLocalService ? Math.Max(60, settings.AntigravityLocalServiceIntervalSeconds)
            : settings.EnableAntigravityCli ? Math.Max(180, settings.AntigravityCliIntervalSeconds) : 60);
    public Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct) => FetchAsync(settings, false, ct);
    public async Task<QuotaSnapshot> FetchAsync(PluginSettings settings, bool force, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var now = _now();
            bool Due(DateTimeOffset? last, int seconds) => force || last is null || now - last.Value >= TimeSpan.FromSeconds(seconds);
            async Task<QuotaSnapshot?> Attempt(Func<Task<QuotaSnapshot?>> fetch, string source)
            {
                QuotaSnapshot? snapshot;
                try { snapshot = await fetch(); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { return null; }
                if (snapshot is null || !snapshot.Groups.Any(m => m.IsAvailable && m.RemainingPercent is { } n && double.IsFinite(n))) return null;
                _last = snapshot with { Status = QuotaFetchStatus.Ok, SourceLabel = source, FetchedAt = now, SourceUpdatedAt = null };
                if (_cache is not null) await _cache.WriteAsync(_last, ct);
                return _last;
            }
            if (settings.EnableAntigravityLocalService && Due(_localAttempt, Math.Max(60, settings.AntigravityLocalServiceIntervalSeconds)))
            {
                _localAttempt = now;
                if (await Attempt(() => _local(ct), "本地服务") is { } snapshot) return snapshot;
            }
            else if (!force && settings.EnableAntigravityLocalService && _last?.SourceLabel == "本地服务") return _last;
            if (settings.EnableAntigravityCli && Due(_cliAttempt, Math.Max(180, settings.AntigravityCliIntervalSeconds)))
            {
                _cliAttempt = now;
                if (await Attempt(() => _cli(settings, ct), "CLI") is { } snapshot) return snapshot;
            }
            if (_last is not null) return _last with { Status = QuotaFetchStatus.Cached, SourceUpdatedAt = _last.FetchedAt };
            if (settings.EnableAntigravityLocalCacheFallback && _cache is not null && await _cache.ReadAsync(ct) is { } cached)
                return cached with { FetchedAt = now };
            return new(ProviderId, DisplayName, ShortTag, QuotaFetchStatus.Unavailable, "", null, null,
                Array.Empty<QuotaMetric>(), null, null, now, null, "Antigravity 额度不可用");
        }
        finally { _gate.Release(); }
    }

    private static async Task<QuotaSnapshot?> LocalAsync(CancellationToken ct)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity", "daemon");
        var foundAlive = false;
        var files = Directory.Exists(directory) ? new DirectoryInfo(directory).GetFiles("hub_*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToArray() : [];
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false };
        handler.ServerCertificateCustomValidationCallback = (request, _, _, errors) =>
            errors == System.Net.Security.SslPolicyErrors.None || request.RequestUri?.Host == "127.0.0.1";
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        foreach (var file in files)
        {
            try
            {
                using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file.FullName, ct));
                var root = doc.RootElement;
                if (!root.TryGetProperty("pid", out var pid) || !pid.TryGetInt32(out var id) || id <= 0) continue;
                using var process = Process.GetProcessById(id);
                if (process.HasExited) continue;
                foundAlive = true;
                var token = root.GetProperty("csrfToken").GetString();
                if (string.IsNullOrWhiteSpace(token)) continue;
                foreach (var (scheme, field) in new[] { ("http", "httpPort"), ("https", "httpsPort") })
                {
                    if (!root.TryGetProperty(field, out var port) || !port.TryGetInt32(out var number) || number is < 1 or > 65535) continue;
                    try
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Post, $"{scheme}://127.0.0.1:{number}/exa.language_server_pb.LanguageServerService/GetUserStatus");
                        req.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
                        req.Headers.TryAddWithoutValidation("x-codeium-csrf-token", token);
                        req.Headers.TryAddWithoutValidation("x-antigravity-csrf-token", token);
                        req.Content = JsonContent.Create(new { metadata = new { ideName = "antigravity", extensionName = "antigravity", ideVersion = "unknown", locale = "en" } });
                        using var response = await http.SendAsync(req, ct);
                        response.EnsureSuccessStatusCode();
                        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                        return AntigravityQuotaParser.ParseLanguageServer(json.RootElement);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch { }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        return !foundAlive && OperatingSystem.IsWindows() ? await LegacyLocalAsync(ct) : null;
    }

    private static async Task<QuotaSnapshot?> LegacyLocalAsync(CancellationToken ct)
    {
        const string script = "$p=Get-CimInstance Win32_Process -Filter \"Name LIKE '%language_server%'\" | Where-Object {$_.CommandLine -match '--csrf_token(?:\\s|=)'}; $(foreach($x in $p){$ports=Get-NetTCPConnection -OwningProcess $x.ProcessId -State Listen -ErrorAction SilentlyContinue | Where-Object {$_.LocalAddress -eq '127.0.0.1'} | Select-Object -ExpandProperty LocalPort; foreach($port in $ports){[pscustomobject]@{command=$x.CommandLine;port=$port}}}) | ConvertTo-Json -Compress";
        var output = await RunAsync("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-Command", "& { " + script + " }" }, TimeSpan.FromSeconds(3), ct);
        if (string.IsNullOrWhiteSpace(output)) return null;
        using var doc = JsonDocument.Parse(output);
        var entries = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToArray() : new[] { doc.RootElement };
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false };
        handler.ServerCertificateCustomValidationCallback = (request, _, _, errors) =>
            errors == System.Net.Security.SslPolicyErrors.None || request.RequestUri?.Host == "127.0.0.1";
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
        foreach (var entry in entries)
        {
            if (!entry.TryGetProperty("command", out var command) || !entry.TryGetProperty("port", out var port) || !port.TryGetInt32(out var p) || p is < 1 or > 65535) continue;
            var match = Regex.Match(command.GetString() ?? "", @"(?:^|\s)--csrf_token(?:=|\s+)(?:""([^""]+)""|([^\s""]+))");
            if (!match.Success) continue;
            var token = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            foreach (var scheme in new[] { "https", "http" })
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, $"{scheme}://127.0.0.1:{p}/exa.language_server_pb.LanguageServerService/GetUserStatus");
                    req.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
                    req.Headers.TryAddWithoutValidation("x-codeium-csrf-token", token);
                    req.Headers.TryAddWithoutValidation("x-antigravity-csrf-token", token);
                    req.Content = JsonContent.Create(new { metadata = new { ideName = "antigravity", extensionName = "antigravity", ideVersion = "unknown", locale = "en" } });
                    using var response = await http.SendAsync(req, ct);
                    response.EnsureSuccessStatusCode();
                    await using var stream = await response.Content.ReadAsStreamAsync(ct);
                    using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                    return AntigravityQuotaParser.ParseLanguageServer(json.RootElement);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { }
            }
        }
        return null;
    }

    private static async Task<QuotaSnapshot?> CliAsync(PluginSettings settings, CancellationToken ct)
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(local))
        {
            dirs.Add(Path.Combine(local, "agy", "bin"));
            dirs.Add(Path.Combine(local, "Programs", "Antigravity", "bin"));
        }
        string? executable = File.Exists(settings.AntigravityExecutablePath) ? settings.AntigravityExecutablePath : null;
        foreach (var dir in dirs)
        {
            if (executable is not null) break;
            foreach (var name in OperatingSystem.IsWindows() ? new[] { "agy.exe", "agy.cmd", "agy.bat" } : new[] { "agy" })
            {
                try { var candidate = Path.Combine(dir.Trim('"'), name); if (File.Exists(candidate)) { executable = candidate; break; } }
                catch (ArgumentException) { }
            }
            if (executable is not null) break;
        }
        if (executable is null) return null;
        var batch = OperatingSystem.IsWindows() && (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase));
        string output;
        if (batch)
        {
            if (executable.IndexOfAny(new[] { '"', '\r', '\n', '&', '|', '<', '>', '%', '!' }) >= 0) return null;
            output = await RunAsync(Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe", Array.Empty<string>(), TimeSpan.FromSeconds(8), ct, $"/d /s /c \"\"{executable}\" usage --json\"");
        }
        else output = await RunAsync(executable, new[] { "usage", "--json" }, TimeSpan.FromSeconds(8), ct);
        using var doc = JsonDocument.Parse(output);
        return AntigravityQuotaParser.ParseAgyCli(doc.RootElement);
    }

    private static async Task<string> RunAsync(string file, string[] args, TimeSpan duration, CancellationToken ct, string? rawArgs = null)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (rawArgs is not null) psi.Arguments = rawArgs; else foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(duration);
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var text = await stdout;
            await stderr;
            if (process.ExitCode != 0) throw new InvalidOperationException();
            return text;
        }
        finally { try { if (!process.HasExited) process.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { } }
    }
}
