using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Services.Providers;

public sealed class AntigravityQuotaProvider : IQuotaProvider
{
    private readonly AntigravityOAuthService? _oauth;
    private static readonly HttpClient CloudHttp = new(new SocketsHttpHandler { UseProxy = true, Proxy = HttpClient.DefaultProxy, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly Lazy<string> CloudUserAgent = new(CreateCloudUserAgent);
    public AntigravityQuotaProvider() { }
    public AntigravityQuotaProvider(AntigravityOAuthService oauth) => _oauth = oauth;
    public string ProviderId => "antigravity";
    public string DisplayName => "Antigravity";
    public string ShortTag => "AG";

    public async Task<QuotaSnapshot> FetchAsync(PluginSettings settings, CancellationToken ct)
    {
        if (settings.EnableAntigravityCloudRealtime && _oauth is not null)
        {
            try { if (await CloudAsync(settings, ct) is { } cloud) return cloud; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        try { if (OperatingSystem.IsWindows() && await LocalAsync(ct) is { } local) return local; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { }
        try { if (await CliAsync(ct) is { } cli) return cli; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { }
        if (settings.EnableAntigravityCacheFallback)
        {
            try
            {
                var path = string.IsNullOrWhiteSpace(settings.OpenCodeAntigravityAccountsPath)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "opencode", "antigravity-accounts.json")
                    : settings.OpenCodeAntigravityAccountsPath;
                await using var stream = File.OpenRead(path);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                return AntigravityQuotaParser.ParseOpenCodeAccounts(doc.RootElement);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        return new(ProviderId, DisplayName, ShortTag, QuotaFetchStatus.Unavailable, "", null, null,
            Array.Empty<QuotaMetric>(), null, null, DateTimeOffset.UtcNow, null, "Antigravity 额度不可用");
    }

    private async Task<QuotaSnapshot?> CloudAsync(PluginSettings settings, CancellationToken ct)
    {
        var auth = await _oauth!.AcquireAccessTokenAsync(settings, ct);
        if (auth is null) return null;
        if (!Uri.TryCreate(settings.AntigravityCloudEndpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return null;
        var endpoint = uri.ToString().TrimEnd('/');
        var project = auth.ProjectId;
        string? plan = null;
        try
        {
            using var load = await CloudPostAsync(endpoint, "loadCodeAssist", auth.AccessToken, new { metadata = new { ideType = "ANTIGRAVITY" } }, ct);
            (var discovered, plan) = AntigravityQuotaParser.ParseLoadCodeAssist(load.RootElement);
            if (string.IsNullOrWhiteSpace(project)) project = discovered;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { }
        object body = string.IsNullOrWhiteSpace(project) ? new { } : new { project };
        var source = auth.IsStandalone ? "独立登录" : "复用凭证";
        QuotaSnapshot? summarySnapshot = null, modelsSnapshot = null;
        try
        {
            using var quota = await CloudPostAsync(endpoint, "retrieveUserQuotaSummary", auth.AccessToken, body, ct);
            summarySnapshot = AntigravityQuotaParser.ParseQuotaSummary(quota.RootElement, source, plan);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { }
        if (summarySnapshot is not null && AntigravityQuotaParser.HasGeminiBucket(summarySnapshot))
            return summarySnapshot;
        try
        {
            using var models = await CloudPostAsync(endpoint, "fetchAvailableModels", auth.AccessToken, body, ct);
            modelsSnapshot = AntigravityQuotaParser.ParseFetchAvailableModels(models.RootElement, source, plan);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { }
        return summarySnapshot is not null && modelsSnapshot is not null
            ? AntigravityQuotaParser.MergeCloudSnapshots(summarySnapshot, modelsSnapshot, source, plan)
            : summarySnapshot ?? modelsSnapshot;
    }
    private static async Task<JsonDocument> CloudPostAsync(string endpoint, string method, string access, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint + "/v1internal:" + method);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        request.Headers.TryAddWithoutValidation("User-Agent", CloudUserAgent.Value);
        request.Content = JsonContent.Create(body);
        using var response = await CloudHttp.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }
    private static string CreateCloudUserAgent()
    {
        var minimum = new Version(2, 35, 2);
        var version = minimum;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var path = Path.Combine(local, "Programs", "antigravity", "Antigravity.exe");
                if (File.Exists(path))
                {
                    var productVersion = FileVersionInfo.GetVersionInfo(path).ProductVersion ?? "";
                    var match = Regex.Match(productVersion, @"(?<!\d)\d+\.\d+\.\d+");
                    if (match.Success && Version.TryParse(match.Value, out var found) && found >= minimum)
                        version = found;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception) { }
        }
        return $"antigravity/hub/{version.Major}.{version.Minor}.{version.Build} (aidev_client; os_type=windows; arch=amd64)";
    }
    private static async Task<QuotaSnapshot?> LocalAsync(CancellationToken ct)
    {
        const string script = "$p=Get-CimInstance Win32_Process -Filter \"Name LIKE '%language_server%'\" | Where-Object {$_.CommandLine -match '--csrf_token(?:\\s|=)'}; $(foreach($x in $p){$ports=Get-NetTCPConnection -OwningProcess $x.ProcessId -State Listen -ErrorAction SilentlyContinue | Where-Object {$_.LocalAddress -eq '127.0.0.1'} | Select-Object -ExpandProperty LocalPort; foreach($port in $ports){[pscustomobject]@{command=$x.CommandLine;port=$port}}}) | ConvertTo-Json -Compress";
        var output = await RunAsync("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-Command", "& { " + script + " }" }, TimeSpan.FromSeconds(3), ct);
        if (string.IsNullOrWhiteSpace(output)) return null;
        using var doc = JsonDocument.Parse(output);
        var entries = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToArray() : new[] { doc.RootElement };
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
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

    private static async Task<QuotaSnapshot?> CliAsync(CancellationToken ct)
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(local)) dirs.Add(Path.Combine(local, "Programs", "Antigravity", "bin"));
        string? executable = null;
        foreach (var dir in dirs)
        {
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
            output = await RunAsync(Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe", Array.Empty<string>(), TimeSpan.FromSeconds(8), ct, $"/d /s /c \"\"{executable}\" -p /usage --output-format json\"");
        }
        else output = await RunAsync(executable, new[] { "-p", "/usage", "--output-format", "json" }, TimeSpan.FromSeconds(8), ct);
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

public static class AntigravityQuotaParser
{
    private static JsonElement Get(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;
    private static string? Text(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    public static (string? ProjectId, string? PlanName) ParseLoadCodeAssist(JsonElement root)
    {
        var project = Get(root, "cloudaicompanionProject");
        return (Text(project) ?? Text(Get(project, "id")),
            Text(Get(Get(root, "paidTier"), "name")) ?? Text(Get(Get(root, "currentTier"), "name")));
    }
    public static QuotaSnapshot ParseQuotaSummary(JsonElement root, string sourceLabel, string? planName = null)
    {
        var metrics = new List<QuotaMetric>();
        void ReadBuckets(JsonElement buckets)
        {
            if (buckets.ValueKind != JsonValueKind.Array) return;
            foreach (var bucket in buckets.EnumerateArray())
            {
                var id = Text(Get(bucket, "bucketId"));
                if (string.IsNullOrWhiteSpace(id)) continue;
                var fraction = Get(bucket, "remainingFraction");
                if (fraction.ValueKind != JsonValueKind.Number) fraction = Get(Get(bucket, "remaining"), "remainingFraction");
                if (fraction.ValueKind != JsonValueKind.Number || !fraction.TryGetDouble(out var number) || !double.IsFinite(number)) continue;
                var window = Text(Get(bucket, "window")) ?? "";
                var key = (id + " " + window).ToLowerInvariant();
                var weekly = key.Contains("weekly") || key.Contains("7d") || key.Contains("week");
                var five = key.Contains("5h") || key.Contains("five_hour");
                var minutes = weekly ? 10080 : five ? 300 : (int?)null;
                var gemini = key.Contains("gemini");
                var thirdParty = key.Contains("3p") || key.Contains("claude");
                var normalized = gemini && five ? "gemini-5h" : gemini && weekly ? "gemini-weekly" : thirdParty && five ? "3p-5h" : thirdParty && weekly ? "3p-weekly" : id;
                var label = normalized switch
                {
                    "gemini-5h" => "Gemini 5h", "gemini-weekly" => "Gemini 周",
                    "3p-5h" => "Claude/3P 5h", "3p-weekly" => "Claude/3P 周",
                    _ => Text(Get(bucket, "displayName")) ?? System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('-', ' ').Replace('_', ' '))
                };
                var shortLabel = normalized switch { "gemini-5h" => "G·5h", "gemini-weekly" => "G·7d", "3p-5h" => "3P·5h", "3p-weekly" => "3P·7d", _ => label };
                var remaining = Math.Clamp(number * 100, 0, 100);
                metrics.Add(new(normalized, label, shortLabel, remaining, 100 - remaining, minutes, ParseTime(Get(bucket, "resetTime")), true));
            }
        }
        ReadBuckets(Get(root, "buckets"));
        var groups = Get(root, "groups");
        if (groups.ValueKind == JsonValueKind.Array) foreach (var group in groups.EnumerateArray()) ReadBuckets(Get(group, "buckets"));
        if (metrics.Count == 0) throw new InvalidOperationException();
        var deduplicated = metrics.GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(m => m.RemainingPercent).ThenByDescending(m => m.ResetsAt is not null).First());
        var ordered = deduplicated.OrderBy(m => m.Id switch { "gemini-5h" => 0, "gemini-weekly" => 1, "3p-5h" => 2, "3p-weekly" => 3, _ => 4 }).ThenBy(m => m.Label, StringComparer.OrdinalIgnoreCase).ToArray();
        var lowest = ordered.OrderBy(m => m.RemainingPercent).ToArray();
        return new("antigravity", "Antigravity", "AG", QuotaFetchStatus.Ok, sourceLabel, lowest[0], lowest.Skip(1).FirstOrDefault(), Array.AsReadOnly(ordered), planName, null, DateTimeOffset.UtcNow, null, null);
    }
    public static QuotaSnapshot ParseFetchAvailableModels(JsonElement root, string sourceLabel, string? planName = null)
    {
        var models = Get(root, "models");
        if (models.ValueKind != JsonValueKind.Object) throw new InvalidOperationException();
        var groups = new Dictionary<string, QuotaMetric>(StringComparer.OrdinalIgnoreCase);
        var allFullWithoutReset = true;
        foreach (var item in models.EnumerateObject())
        {
            var quota = Get(item.Value, "quotaInfo");
            var name = item.Name + " " + (Text(Get(item.Value, "displayName")) ?? "");
            var id = Family(name);
            if (id is not ("gemini-pro" or "gemini-flash" or "claude") && name.Contains("gemini", StringComparison.OrdinalIgnoreCase)) id = "gemini";
            if (id is not ("gemini-pro" or "gemini-flash" or "gemini" or "claude")) continue;
            var metric = Metric(id, Get(quota, "remainingFraction"), Get(quota, "resetTime"));
            if (metric is null) continue;
            if (metric.RemainingPercent < 100 || metric.ResetsAt is not null) allFullWithoutReset = false;
            if (!groups.TryGetValue(id, out var previous) || metric.RemainingPercent < previous.RemainingPercent ||
                (metric.RemainingPercent == previous.RemainingPercent && metric.ResetsAt is not null && previous.ResetsAt is null)) groups[id] = metric;
        }
        if (allFullWithoutReset) throw new InvalidOperationException();
        var snapshot = Build(groups.Values.ToList(), QuotaFetchStatus.Ok, sourceLabel, null);
        return snapshot with { PlanName = planName };
    }
    public static QuotaSnapshot MergeCloudSnapshots(QuotaSnapshot summary, QuotaSnapshot models, string sourceLabel, string? planName)
    {
        if (HasGeminiBucket(summary))
            return summary with { Status = QuotaFetchStatus.Ok, SourceLabel = sourceLabel, PlanName = planName };
        static bool Valid(QuotaMetric metric) => metric.IsAvailable && metric.RemainingPercent is { } value && double.IsFinite(value);
        var groups = summary.Groups.Where(Valid).ToList();
        var thirdParty = groups.Where(m => string.Equals(m.Id, "3p-5h", StringComparison.OrdinalIgnoreCase))
            .MinBy(m => m.RemainingPercent);
        foreach (var metric in models.Groups.Where(Valid))
        {
            if (string.Equals(metric.Id, "claude", StringComparison.OrdinalIgnoreCase) &&
                thirdParty is not null && metric.RemainingPercent >= thirdParty.RemainingPercent)
                continue;
            groups.Add(metric);
        }
        if (groups.Count == 0) throw new InvalidOperationException();
        var ordered = groups.OrderBy(m => m.Id.ToLowerInvariant() switch
        {
            "gemini-5h" => 0, "gemini-weekly" => 1, "gemini-pro" => 2, "gemini-flash" => 3, "gemini" => 4,
            "3p-5h" => 5, "3p-weekly" => 6, "claude" => 7, _ => 8
        }).ThenBy(m => m.Label, StringComparer.OrdinalIgnoreCase).ToArray();
        var lowest = ordered.OrderBy(m => m.RemainingPercent).ThenByDescending(m => m.ResetsAt is not null).ToArray();
        return new("antigravity", "Antigravity", "AG", QuotaFetchStatus.Ok, sourceLabel,
            lowest[0], lowest.Skip(1).FirstOrDefault(), Array.AsReadOnly(ordered), planName, null, DateTimeOffset.UtcNow, null, null);
    }
    public static bool HasGeminiBucket(QuotaSnapshot summary) => summary.Groups.Any(m =>
        m.IsAvailable && m.RemainingPercent is { } value && double.IsFinite(value) &&
        m.Id.StartsWith("gemini", StringComparison.OrdinalIgnoreCase));
    public static QuotaSnapshot ParseOpenCodeAccounts(JsonElement root)
    {
        var accounts = Get(root, "accounts");
        if (accounts.ValueKind != JsonValueKind.Array) throw new InvalidOperationException();
        var array = accounts.EnumerateArray().ToArray();
        var index = Get(root, "activeIndex");
        var selected = index.ValueKind == JsonValueKind.Number && index.TryGetInt32(out var n) && n >= 0 && n < array.Length ? array[n] : default;
        if (!HasQuota(selected)) selected = array.FirstOrDefault(HasQuota);
        var groups = ParseGroups(Get(selected, "cachedQuota"));
        return Build(groups, QuotaFetchStatus.Cached, "OpenCode", ParseTime(Get(selected, "cachedQuotaUpdatedAt")));
    }
    private static bool HasQuota(JsonElement account) => ParseGroups(Get(account, "cachedQuota")).Count > 0;

    public static QuotaSnapshot ParseLanguageServer(JsonElement root)
    {
        var configs = Get(Get(Get(root, "userStatus"), "cascadeModelConfigData"), "clientModelConfigs");
        if (configs.ValueKind != JsonValueKind.Array) throw new InvalidOperationException();
        var groups = new Dictionary<string, QuotaMetric>(StringComparer.OrdinalIgnoreCase);
        foreach (var config in configs.EnumerateArray())
        {
            var name = Text(Get(config, "label")) ?? Text(Get(config, "model")) ?? Text(Get(Get(config, "modelOrAlias"), "model")) ?? "";
            var id = Family(name);
            var quota = Get(config, "quotaInfo");
            var metric = Metric(id, Get(quota, "remainingFraction"), Get(quota, "resetTime"));
            if (metric is not null && (!groups.TryGetValue(id, out var previous) || metric.RemainingPercent < previous.RemainingPercent)) groups[id] = metric;
        }
        return Build(groups.Values.ToList(), QuotaFetchStatus.Ok, "本地服务", null);
    }

    public static QuotaSnapshot ParseAgyCli(JsonElement root)
    {
        var result = Get(root, "result");
        if (result.ValueKind == JsonValueKind.String)
        {
            using var nested = JsonDocument.Parse(result.GetString()!);
            return ParseAgyCli(nested.RootElement);
        }
        if (result.ValueKind == JsonValueKind.Object) root = result;
        var groups = ParseGroups(Get(root, "cachedQuota"));
        if (groups.Count == 0) groups = ParseGroups(Get(root, "groups"));
        if (groups.Count == 0) groups = ParseGroups(Get(root, "models"));
        if (groups.Count == 0) groups = ParseGroups(Get(root, "quota"));
        if (groups.Count == 0) groups = ParseGroups(root);
        return Build(groups, QuotaFetchStatus.Ok, "CLI", null);
    }

    private static List<QuotaMetric> ParseGroups(JsonElement obj)
    {
        var result = new List<QuotaMetric>();
        if (obj.ValueKind != JsonValueKind.Object) return result;
        foreach (var item in obj.EnumerateObject())
        {
            var metric = Metric(item.Name, Get(item.Value, "remainingFraction"),
                Get(item.Value, "resetTime").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? Get(item.Value, "remainingFractionResetTime") : Get(item.Value, "resetTime"));
            if (metric is not null) result.Add(metric);
        }
        return result;
    }
    private static QuotaMetric? Metric(string id, JsonElement fraction, JsonElement reset)
    {
        if (fraction.ValueKind != JsonValueKind.Number || !fraction.TryGetDouble(out var n) || !double.IsFinite(n)) return null;
        var remaining = Math.Clamp(n * 100, 0, 100);
        var (label, shortLabel) = id switch
        {
            "gemini-pro" => ("Gemini Pro", "Pro"), "gemini-flash" => ("Gemini Flash", "Flash"), "gemini" => ("Gemini", "Gemini"), "claude" => ("Claude", "Claude"),
            _ => (System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('-', ' ').Replace('_', ' ')), System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('-', ' ').Replace('_', ' ')))
        };
        return new(id, label, shortLabel, remaining, 100 - remaining, null, ParseTime(reset), true);
    }
    private static string Family(string name)
    {
        if (name.Contains("claude", StringComparison.OrdinalIgnoreCase)) return "claude";
        if (name.Contains("gemini", StringComparison.OrdinalIgnoreCase) && name.Contains("flash", StringComparison.OrdinalIgnoreCase)) return "gemini-flash";
        if (name.Contains("gemini", StringComparison.OrdinalIgnoreCase) && name.Contains("pro", StringComparison.OrdinalIgnoreCase)) return "gemini-pro";
        return string.IsNullOrWhiteSpace(name) ? "other" : name.ToLowerInvariant().Replace(' ', '-');
    }
    private static DateTimeOffset? ParseTime(JsonElement e)
    {
        try
        {
            if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var n)) return Math.Abs(n) >= 100000000000 ? DateTimeOffset.FromUnixTimeMilliseconds(n) : DateTimeOffset.FromUnixTimeSeconds(n);
            if (e.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(e.GetString(), out var d)) return d;
        }
        catch (ArgumentOutOfRangeException) { }
        catch (OverflowException) { }
        return null;
    }
    private static QuotaSnapshot Build(List<QuotaMetric> groups, QuotaFetchStatus status, string source, DateTimeOffset? updated)
    {
        if (groups.Count == 0) throw new InvalidOperationException();
        var ordered = groups.OrderBy(g => g.Id switch { "gemini-pro" => 0, "gemini-flash" => 1, "claude" => 2, _ => 3 }).ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase).ToArray();
        var lowest = ordered.OrderBy(g => g.RemainingPercent).ToArray();
        return new("antigravity", "Antigravity", "AG", status, source, lowest[0], lowest.Skip(1).FirstOrDefault(), Array.AsReadOnly(ordered), null, null, DateTimeOffset.UtcNow, updated, null);
    }
}
