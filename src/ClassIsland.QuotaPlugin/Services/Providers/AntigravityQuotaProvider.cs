using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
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
            CertificateChainPolicy = new X509ChainPolicy
            {
                DisableCertificateDownloads = true,
                RevocationMode = X509RevocationMode.NoCheck
            },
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
    private readonly AntigravityLocalCacheStore? _cache;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<CancellationToken, Task<QuotaSnapshot?>> _local;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset? _localAttempt;
    private bool _localAttemptSucceeded;
    private QuotaSnapshot? _last;
    public AntigravityQuotaProvider(AntigravityLocalCacheStore? cache = null, Func<DateTimeOffset>? now = null,
        Func<CancellationToken, Task<QuotaSnapshot?>>? local = null)
    {
        _cache = cache;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _local = local ?? LocalAsync;
    }
    public string ProviderId => "antigravity";
    public string DisplayName => "Antigravity";
    public string ShortTag => "AG";
    public TimeSpan GetRefreshInterval(PluginSettings settings, QuotaSnapshot? lastSnapshot) =>
        TimeSpan.FromSeconds(settings.AntigravityLocalServiceIntervalSeconds);

    public Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct) => FetchAsync(settings, false, ct);
    public async Task<QuotaSnapshot> FetchAsync(PluginSettings settings, bool force, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var now = _now();
            var diagnostic = "Antigravity 本地服务已关闭";
            if (settings.EnableAntigravityLocalService)
            {
                diagnostic = "Antigravity 本地服务暂无额度数据";
                if (force || _localAttempt is not { } attempted || now - attempted >= GetRefreshInterval(settings, _last))
                {
                    _localAttempt = now;
                    _localAttemptSucceeded = false;
                    var snapshot = await TryLocalAsync(ct);
                    if (snapshot is not null && snapshot.Groups.Any(m => m.IsAvailable && m.RemainingPercent is { } n && double.IsFinite(n)))
                    {
                        _last = snapshot with
                        {
                            Status = QuotaFetchStatus.Ok, SourceLabel = "本地服务", FetchedAt = now,
                            SourceUpdatedAt = null, ErrorMessage = null
                        };
                        _localAttemptSucceeded = true;
                        if (_cache is not null) await _cache.WriteAsync(_last, ct);
                        return _last;
                    }
                }
                else if (_localAttemptSucceeded && _last is not null)
                    return _last;
            }
            if (_last is not null)
                return _last with { Status = QuotaFetchStatus.Cached, SourceUpdatedAt = _last.FetchedAt, FetchedAt = now };
            if (settings.EnableAntigravityLocalCacheFallback && _cache is not null && await _cache.ReadAsync(ct) is { } cached)
                return cached with { FetchedAt = now };
            return new(ProviderId, DisplayName, ShortTag, QuotaFetchStatus.Unavailable, "", null, null,
                Array.Empty<QuotaMetric>(), null, null, now, null, diagnostic);
        }
        finally { _gate.Release(); }
    }

    private async Task<QuotaSnapshot?> TryLocalAsync(CancellationToken ct)
    {
        try { return await _local(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    private Task<QuotaSnapshot?> LocalAsync(CancellationToken ct) =>
        LocalAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "antigravity", "daemon"), LocalHttp, ct);

    internal async Task<QuotaSnapshot?> LocalAsync(string directory, HttpClient http, CancellationToken ct)
    {
        var previous = _lastLocalTarget;
        if (previous is not null && await CanReuseAsync(previous.Hub, ct) &&
            await FetchLocalEndpointAsync(http, Loopback(previous.Hub.Scheme, previous.Hub.Port),
                previous.Hub.Token, previous.Method, ct) is { } cachedEndpointResult)
            return cachedEndpointResult;

        _lastLocalTarget = null;
        var files = Directory.Exists(directory) ? new DirectoryInfo(directory).GetFiles("hub_*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToArray() : [];
        foreach (var file in files)
        {
            var hub = await ReadHubAsync(file.FullName, ct);
            if (hub is null || GetProcessStartTimeUtc(hub.Pid) is not { } startedAt) continue;
            foreach (var scheme in new[] { "http", "https" })
            {
                if (hub.GetPort(scheme) is not { } port) continue;
                var (snapshot, method) = await ProbeLocalEndpointAsync(http, Loopback(scheme, port), hub.Token, ct);
                if (snapshot is null) continue;
                _lastLocalTarget = new(new(file.FullName, hub.Pid, startedAt, scheme, port, hub.Token), method);
                return snapshot;
            }
        }
        return null;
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
}
