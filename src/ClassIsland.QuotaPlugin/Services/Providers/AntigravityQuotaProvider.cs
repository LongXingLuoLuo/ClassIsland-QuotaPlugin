using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Security;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services.Providers;

public sealed class AntigravityQuotaProvider : IQuotaProvider
{
    private const string QuotaSummaryMethod = "RetrieveUserQuotaSummary";
    private const string UserStatusMethod = "GetUserStatus";
    private static readonly HttpClient LocalHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (sender, _, _, errors) =>
                errors == SslPolicyErrors.None || sender is SslStream { TargetHostName: "127.0.0.1" }
        }
    }) { Timeout = TimeSpan.FromSeconds(3) };

    private sealed record HubDescriptor(int Pid, string Token, int? HttpPort, int? HttpsPort)
    {
        public int? GetPort(string scheme) => scheme == "http" ? HttpPort : HttpsPort;
    }

    private sealed record HubEndpoint(string Path, int Pid, DateTime ProcessStartTimeUtc, string Scheme, int Port, string Token);
    private sealed record LocalTarget(HubEndpoint Hub, string Method);
    private LocalTarget? _lastLocalTarget;
    private DateTimeOffset? _legacyAttempt;
    private readonly AntigravityLocalCacheStore? _cache;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<bool, CancellationToken, Task<QuotaSnapshot?>> _local;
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
        _local = local is null ? LocalAsync : (_, ct) => local(ct);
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
            var localStatus = settings.EnableAntigravityLocalService ? "cooldown" : "disabled";
            var cliStatus = settings.EnableAntigravityCli ? "cooldown" : "disabled";
            if (settings.EnableAntigravityLocalService && Due(_localAttempt, Math.Max(60, settings.AntigravityLocalServiceIntervalSeconds)))
            {
                _localAttempt = now;
                if (await Attempt(() => _local(force, ct), "本地服务") is { } snapshot) return snapshot;
                localStatus = "failed";
            }
            else if (!force && settings.EnableAntigravityLocalService && _last?.SourceLabel == "本地服务") return _last;
            if (settings.EnableAntigravityCli && Due(_cliAttempt, Math.Max(180, settings.AntigravityCliIntervalSeconds)))
            {
                _cliAttempt = now;
                if (await Attempt(() => _cli(settings, ct), "CLI") is { } snapshot) return snapshot;
                cliStatus = "failed";
            }
            if (_last is not null) return _last with { Status = QuotaFetchStatus.Cached, SourceUpdatedAt = _last.FetchedAt };
            if (settings.EnableAntigravityLocalCacheFallback && _cache is not null && await _cache.ReadAsync(ct) is { } cached)
                return cached with { FetchedAt = now };
            return new(ProviderId, DisplayName, ShortTag, QuotaFetchStatus.Unavailable, "", null, null,
                Array.Empty<QuotaMetric>(), null, null, now, null, $"Antigravity 额度不可用 (local={localStatus}, cli={cliStatus})");
        }
        finally { _gate.Release(); }
    }

    private Task<QuotaSnapshot?> LocalAsync(bool force, CancellationToken ct) =>
        LocalAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity", "daemon"), LocalHttp, force, ct);

    internal async Task<QuotaSnapshot?> LocalAsync(string directory, HttpClient http, bool force, CancellationToken ct)
    {
        var previous = _lastLocalTarget;
        if (previous is not null && await CanReuseAsync(previous.Hub, ct) &&
            await FetchLocalEndpointAsync(http, Loopback(previous.Hub.Scheme, previous.Hub.Port),
                previous.Hub.Token, previous.Method, ct) is { } cachedEndpointResult)
            return cachedEndpointResult;

        _lastLocalTarget = null;
        var foundAlive = false;
        var files = Directory.Exists(directory) ? new DirectoryInfo(directory).GetFiles("hub_*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToArray() : [];
        foreach (var file in files)
        {
            var hub = await ReadHubAsync(file.FullName, ct);
            if (hub is null || GetProcessStartTimeUtc(hub.Pid) is not { } startedAt) continue;
            foundAlive = true;
            foreach (var scheme in new[] { "http", "https" })
            {
                if (hub.GetPort(scheme) is not { } port) continue;
                var (snapshot, method) = await ProbeLocalEndpointAsync(http, Loopback(scheme, port), hub.Token, ct);
                if (snapshot is null) continue;
                _lastLocalTarget = new(new(file.FullName, hub.Pid, startedAt, scheme, port, hub.Token), method);
                return snapshot;
            }
        }
        if (foundAlive || !OperatingSystem.IsWindows()) return null;
        var now = _now();
        if (!force && _legacyAttempt is { } lastAttempt && now - lastAttempt < TimeSpan.FromSeconds(600))
            return null;

        _legacyAttempt = now;
        return await LegacyLocalAsync(http, ct);
    }

    private static DateTime? GetProcessStartTimeUtc(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited ? null : process.StartTime.ToUniversalTime();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static async Task<bool> CanReuseAsync(HubEndpoint target, CancellationToken ct)
    {
        var hub = await ReadHubAsync(target.Path, ct);
        return hub is not null && hub.Pid == target.Pid && hub.Token == target.Token &&
            hub.GetPort(target.Scheme) == target.Port &&
            GetProcessStartTimeUtc(target.Pid) == target.ProcessStartTimeUtc;
    }

    private static async Task<HubDescriptor?> ReadHubAsync(string path, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path, ct));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("pid", out var pid) || pid.ValueKind != JsonValueKind.Number ||
                !pid.TryGetInt32(out var id) || id <= 0 ||
                !root.TryGetProperty("csrfToken", out var tokenElement) || tokenElement.ValueKind != JsonValueKind.String ||
                tokenElement.GetString() is not { } token || string.IsNullOrWhiteSpace(token))
                return null;

            int? ReadPort(string name) =>
                root.TryGetProperty(name, out var port) && port.ValueKind == JsonValueKind.Number &&
                port.TryGetInt32(out var number) && number is >= 1 and <= 65535 ? number : null;

            return new(id, token, ReadPort("httpPort"), ReadPort("httpsPort"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string Loopback(string scheme, int port) => $"{scheme}://127.0.0.1:{port}";

    private static async Task<QuotaSnapshot?> LegacyLocalAsync(HttpClient http, CancellationToken ct)
    {
        const string script = "$p=Get-CimInstance Win32_Process -Filter \"Name LIKE '%language_server%'\" | Where-Object {$_.CommandLine -match '--csrf_token(?:\\s|=)'}; $(foreach($x in $p){$ports=Get-NetTCPConnection -OwningProcess $x.ProcessId -State Listen -ErrorAction SilentlyContinue | Where-Object {$_.LocalAddress -eq '127.0.0.1'} | Select-Object -ExpandProperty LocalPort; foreach($port in $ports){[pscustomobject]@{pid=$x.ProcessId;command=$x.CommandLine;port=$port}}}) | ConvertTo-Json -Compress";
        var output = await RunAsync("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", "& { " + script + " }" }, TimeSpan.FromSeconds(5), ct);
        if (string.IsNullOrWhiteSpace(output)) return null;
        using var doc = JsonDocument.Parse(output);
        var entries = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToArray() : new[] { doc.RootElement };
        foreach (var entry in entries)
        {
            if (!entry.TryGetProperty("command", out var command) || !entry.TryGetProperty("port", out var port) || !port.TryGetInt32(out var p) || p is < 1 or > 65535) continue;
            if (!entry.TryGetProperty("pid", out var pid) || !pid.TryGetInt32(out var id) || id <= 0 || GetProcessStartTimeUtc(id) is null) continue;
            var match = Regex.Match(command.GetString() ?? "", @"(?:^|\s)--csrf_token(?:=|\s+)(?:""([^""]+)""|([^\s""]+))");
            if (!match.Success) continue;
            var token = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            foreach (var scheme in new[] { "https", "http" })
            {
                var (snapshot, _) = await ProbeLocalEndpointAsync(http, Loopback(scheme, p), token, ct);
                if (snapshot is not null) return snapshot;
            }
        }
        return null;
    }

    private static async Task<(QuotaSnapshot? Snapshot, string Method)> ProbeLocalEndpointAsync(
        HttpClient http, string endpoint, string token, CancellationToken ct)
    {
        foreach (var method in new[] { QuotaSummaryMethod, UserStatusMethod })
        {
            if (await FetchLocalEndpointAsync(http, endpoint, token, method, ct) is { } snapshot)
                return (snapshot, method);
        }
        return (null, "");
    }

    private static async Task<QuotaSnapshot?> FetchLocalEndpointAsync(
        HttpClient http, string endpoint, string token, string method, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/exa.language_server_pb.LanguageServerService/{method}");
            req.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
            req.Headers.TryAddWithoutValidation("x-codeium-csrf-token", token);
            req.Headers.TryAddWithoutValidation("x-antigravity-csrf-token", token);
            req.Content = method == QuotaSummaryMethod
                ? JsonContent.Create(new { })
                : JsonContent.Create(new { metadata = new { ideName = "antigravity", extensionName = "antigravity", ideVersion = "unknown", locale = "en" } });
            using var response = await http.SendAsync(req, ct);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return method == QuotaSummaryMethod
                ? AntigravityQuotaParser.ParseQuotaSummary(json.RootElement, "本地服务")
                : AntigravityQuotaParser.ParseLanguageServer(json.RootElement);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; }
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
        var executable = FindExecutable(settings.AntigravityExecutablePath, dirs);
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

    internal static string? FindExecutable(string configured, IEnumerable<string> directories)
    {
        if (File.Exists(configured)) return configured;
        foreach (var name in OperatingSystem.IsWindows() ? new[] { "agy.exe", "agy.cmd", "agy.bat" } : new[] { "agy" })
        foreach (var dir in directories)
        {
            var candidate = Path.Combine(dir.Trim('"'), name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static async Task<string> RunAsync(string file, string[] args, TimeSpan duration, CancellationToken ct, string? rawArgs = null)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (rawArgs is not null) psi.Arguments = rawArgs; else foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(duration);
        try
        {
            process.StandardInput.Close();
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
