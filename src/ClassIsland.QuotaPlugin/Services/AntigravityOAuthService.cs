using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services;

public sealed record StandaloneAuthStatus(bool IsSignedIn, string? AccountHint, DateTimeOffset? SignedInAt);
public sealed record AntigravityAuthContext(string AccessToken, string? ProjectId, bool IsStandalone);

public sealed class AntigravityOAuthService : IDisposable
{
    private sealed record StoredAuth(string RefreshToken, string? ProjectId, string? AccountHint, DateTimeOffset SignedInAt);
    private sealed record TokenCache(string Fingerprint, string Token, DateTimeOffset ExpiresAt, string? ProjectId);
    private readonly string _path;
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = true, Proxy = HttpClient.DefaultProxy, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private TokenCache? _standalone, _opencode;
    private bool _disposed;
    private int _generation;
    public event EventHandler? AuthStateChanged;
    public AntigravityOAuthService(string configFolder) => _path = Path.Combine(configFolder, "antigravity-oauth.dat");
    public StandaloneAuthStatus Status
    {
        get { var auth = ReadStored(); return new(auth is not null, auth?.AccountHint, auth?.SignedInAt); }
    }

    public static bool TryResolveClientCredentials(PluginSettings settings, out string clientId, out string clientSecret)
    {
        clientId = settings.AntigravityOAuthClientId;
        clientSecret = settings.AntigravityOAuthClientSecret;
        if (!string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(clientSecret)) return true;
        clientId = clientSecret = "";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string>
        {
            Path.Combine(home, ".cache", "opencode", "node_modules", "opencode-antigravity-auth", "dist", "src", "constants.js"),
            Path.Combine(home, ".config", "opencode", "node_modules", "opencode-antigravity-auth", "dist", "src", "constants.js")
        };
        try
        {
            var npm = Path.Combine(home, ".cache", "opencode", "npm");
            if (Directory.Exists(npm))
                foreach (var package in Directory.EnumerateDirectories(npm, "opencode-antigravity-auth@*"))
                    foreach (var version in Directory.EnumerateDirectories(package))
                        candidates.Add(Path.Combine(version, "node_modules", "opencode-antigravity-auth", "dist", "src", "constants.js"));
            foreach (var file in candidates.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc))
            {
                var text = File.ReadAllText(file);
                var id = Extract(text, "ANTIGRAVITY_CLIENT_ID");
                var secret = Extract(text, "ANTIGRAVITY_CLIENT_SECRET");
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(secret)) { clientId = id; clientSecret = secret; return true; }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return false;
    }
    private static string? Extract(string text, string name)
    {
        var match = Regex.Match(text, @"\b" + Regex.Escape(name) + @"\s*=\s*(['""`])(?<v>[^'""`\r\n]+)\1", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return match.Success ? match.Groups["v"].Value : null;
    }
    public static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var at = email.IndexOf('@');
        if (at <= 0 || at == email.Length - 1) return null;
        var visible = Math.Min(2, Math.Max(0, at - 1));
        return email[..visible] + "***" + email[at..];
    }

    public async Task<StandaloneAuthStatus> SignInInteractiveAsync(PluginSettings settings, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("独立登录仅支持 Windows");
        if (!TryResolveClientCredentials(settings, out var id, out var secret)) throw new InvalidOperationException("未找到 OAuth Client 配置，请在高级设置中填写或安装 OpenCode Antigravity 插件");
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        const string redirect = "http://localhost:51121/oauth-callback";
        using var listener = new HttpListener();
        listener.Prefixes.Add("http://localhost:51121/");
        try { listener.Start(); }
        catch (HttpListenerException) { throw new InvalidOperationException("本地授权端口 51121 不可用，请关闭占用程序后重试"); }
        var args = new Dictionary<string, string>
        {
            ["client_id"] = id, ["redirect_uri"] = redirect, ["response_type"] = "code", ["access_type"] = "offline", ["prompt"] = "consent",
            ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["state"] = state,
            ["scope"] = "https://www.googleapis.com/auth/cloud-platform https://www.googleapis.com/auth/userinfo.email https://www.googleapis.com/auth/userinfo.profile https://www.googleapis.com/auth/cclog https://www.googleapis.com/auth/experimentsandconfigs"
        };
        var url = "https://accounts.google.com/o/oauth2/v2/auth?" + string.Join("&", args.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { throw new InvalidOperationException("无法打开浏览器进行授权"); }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(180));
        HttpListenerContext callback;
        try { callback = await listener.GetContextAsync().WaitAsync(timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("授权等待超时"); }
        var incomingState = callback.Request.QueryString["state"];
        var code = callback.Request.QueryString["code"];
        var valid = callback.Request.Url?.AbsolutePath.TrimEnd('/') == "/oauth-callback" && incomingState is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(incomingState)) && !string.IsNullOrWhiteSpace(code);
        var message = valid ? "授权完成，可关闭此页面返回 ClassIsland" : "授权失败，请返回 ClassIsland 重试";
        var page = Encoding.UTF8.GetBytes("<!doctype html><meta charset=\"utf-8\"><p>" + message + "</p>");
        callback.Response.StatusCode = valid ? 200 : 400;
        callback.Response.ContentType = "text/html; charset=utf-8";
        await callback.Response.OutputStream.WriteAsync(page, timeout.Token);
        callback.Response.Close();
        if (!valid) throw new InvalidOperationException("授权校验失败，请重试");
        try
        {
            using var json = await TokenRequestAsync(new Dictionary<string, string> { ["code"] = code!, ["client_id"] = id, ["client_secret"] = secret, ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code", ["code_verifier"] = verifier }, timeout.Token);
            var access = Text(json.RootElement, "access_token");
            var refresh = Text(json.RootElement, "refresh_token");
            if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(refresh)) throw new InvalidOperationException();
            string? hint = null;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v2/userinfo");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
                using var response = await _http.SendAsync(request, timeout.Token);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var user = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
                hint = MaskEmail(Text(user.RootElement, "email"));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
            var stored = new StoredAuth(refresh, null, hint, DateTimeOffset.UtcNow);
            var plain = JsonSerializer.SerializeToUtf8Bytes(stored);
            try
            {
                var encrypted = DpapiProtector.Protect(plain);
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                await File.WriteAllBytesAsync(_path, encrypted, timeout.Token);
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
            _standalone = new(Fingerprint(refresh, id, secret), access, Expires(json.RootElement), null);
            Interlocked.Increment(ref _generation);
            AuthStateChanged?.Invoke(this, EventArgs.Empty);
            return new(true, hint, stored.SignedInAt);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw new InvalidOperationException("授权失败，请重试"); }
    }
    public void SignOut()
    {
        Interlocked.Increment(ref _generation);
        _standalone = null;
        if (File.Exists(_path)) File.Delete(_path);
        AuthStateChanged?.Invoke(this, EventArgs.Empty);
    }
    public async Task<AntigravityAuthContext?> AcquireAccessTokenAsync(PluginSettings settings, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(ct);
        try
        {
            if (!TryResolveClientCredentials(settings, out var id, out var secret)) return null;
            if (settings.AntigravityRealtimeAuthMode != AntigravityRealtimeAuthMode.OpenCodeReuseOnly)
            {
                var auth = ReadStored();
                if (auth is not null)
                {
                    try
                    {
                        var context = await AcquireAsync(auth.RefreshToken, auth.ProjectId, id, secret, true, ct);
                        if (context is not null || settings.AntigravityRealtimeAuthMode == AntigravityRealtimeAuthMode.StandaloneOnly) return context;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch { if (settings.AntigravityRealtimeAuthMode == AntigravityRealtimeAuthMode.StandaloneOnly) return null; }
                }
            }
            if (settings.AntigravityRealtimeAuthMode != AntigravityRealtimeAuthMode.StandaloneOnly)
            {
                var path = string.IsNullOrWhiteSpace(settings.OpenCodeAntigravityAccountsPath)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "opencode", "antigravity-accounts.json") : settings.OpenCodeAntigravityAccountsPath;
                try
                {
                    await using var stream = File.OpenRead(path);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("accounts", out var accounts) || accounts.ValueKind != JsonValueKind.Array) return null;
                    var index = root.TryGetProperty("activeIndex", out var idx) && idx.TryGetInt32(out var i) ? i : 0;
                    if (index < 0 || index >= accounts.GetArrayLength()) return null;
                    var account = accounts[index];
                    var refresh = Text(account, "refreshToken");
                    if (string.IsNullOrEmpty(refresh)) return null;
                    return await AcquireAsync(refresh, Text(account, "projectId"), id, secret, false, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch { return null; }
            }
            return null;
        }
        finally { _gate.Release(); }
    }
    private async Task<AntigravityAuthContext?> AcquireAsync(string refresh, string? project, string id, string secret, bool standalone, CancellationToken ct)
    {
        var generation = Volatile.Read(ref _generation);
        var fingerprint = Fingerprint(refresh, id, secret);
        var cached = standalone ? _standalone : _opencode;
        if (cached is not null && cached.Fingerprint == fingerprint && cached.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(5))
            return new(cached.Token, project, standalone);
        using var json = await TokenRequestAsync(new Dictionary<string, string> { ["client_id"] = id, ["client_secret"] = secret, ["refresh_token"] = refresh, ["grant_type"] = "refresh_token" }, ct);
        var access = Text(json.RootElement, "access_token");
        if (string.IsNullOrEmpty(access) || (standalone && generation != Volatile.Read(ref _generation))) return null;
        var updated = new TokenCache(fingerprint, access, Expires(json.RootElement), project);
        if (standalone) _standalone = updated; else _opencode = updated;
        return new(access, project, standalone);
    }
    private async Task<JsonDocument> TokenRequestAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await _http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(form), ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }
    private StoredAuth? ReadStored()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var plain = DpapiProtector.Unprotect(File.ReadAllBytes(_path));
            try { var auth = JsonSerializer.Deserialize<StoredAuth>(plain); return string.IsNullOrEmpty(auth?.RefreshToken) ? null : auth; }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception or CryptographicException) { return null; }
    }
    private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static DateTimeOffset Expires(JsonElement e) => DateTimeOffset.UtcNow.AddSeconds(e.TryGetProperty("expires_in", out var v) && v.TryGetInt32(out var n) ? Math.Clamp(n, 0, 86400) : 0);
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Fingerprint(string refresh, string id, string secret)
    {
        var bytes = Encoding.UTF8.GetBytes(string.Join("\0", refresh, id, secret));
        try { return Convert.ToHexString(SHA256.HashData(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public void Dispose() { if (_disposed) return; _disposed = true; _standalone = _opencode = null; _http.Dispose(); }
}
