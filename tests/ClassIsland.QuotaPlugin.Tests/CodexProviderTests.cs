using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;
using ClassIsland.QuotaPlugin.Services;
using ClassIsland.QuotaPlugin.Services.Providers;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public sealed class CodexProviderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "codex-quota-tests-" + Guid.NewGuid());
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(true, 1, 0, "接口")]
    [InlineData(false, 0, 1, "CLI")]
    public async Task SelectsFirstChannelFromSettings(bool enableWeb, int expectedWeb, int expectedCli, string source)
    {
        var web = 0;
        var cli = 0;
        var provider = new CodexQuotaProvider(web: (_, _) => { web++; return Task.FromResult(Snapshot("接口")); },
            cli: (_, _) => { cli++; return Task.FromResult(Snapshot("CLI")); });

        var result = await provider.FetchAsync(new() { EnableCodexWebFallback = enableWeb }, default);

        Assert.Equal(QuotaFetchStatus.Ok, result.Status);
        Assert.Equal(source, result.SourceLabel);
        Assert.Equal(expectedWeb, web);
        Assert.Equal(expectedCli, cli);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(null)]
    public async Task WebFailureFallsBackToCli(HttpStatusCode? status)
    {
        var provider = new CodexQuotaProvider(
            web: (_, _) => throw (status is { } code ? new HttpRequestException("private response", null, code) : new FileNotFoundException()),
            cli: (_, _) => Task.FromResult(Snapshot("CLI")));

        var result = await provider.FetchAsync(new() { EnableCodexWebFallback = true }, default);

        Assert.Equal(QuotaFetchStatus.Ok, result.Status);
        Assert.Equal("CLI", result.SourceLabel);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public async Task WebRequestReadsAuthAndHonorsRetryAfterDateFromHttpResponse()
    {
        Directory.CreateDirectory(_directory);
        var authPath = Path.Combine(_directory, "auth.json");
        await File.WriteAllTextAsync(authPath, """{"tokens":{"access_token":"fixture-access","account_id":"fixture-account"}}""");
        var settings = new PluginSettings { EnableCodexWebFallback = true, CodexAuthFilePath = authPath };
        var now = Start;
        var requests = new List<(HttpMethod Method, string? Uri, string? Authorization, string Account)>();
        using var http = new HttpClient(new WebHandler(request =>
        {
            requests.Add((request.Method, request.RequestUri?.AbsoluteUri,
                request.Headers.Authorization?.ToString(), request.Headers.GetValues("ChatGPT-Account-Id").Single()));
            if (requests.Count == 1)
                return new(HttpStatusCode.TooManyRequests)
                {
                    Headers = { RetryAfter = new RetryConditionHeaderValue(Start.AddSeconds(20)) }
                };
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"rate_limit":{"primary_window":{"used_percent":25,"limit_window_seconds":18000}}}""")
            };
        }));
        var provider = new CodexQuotaProvider(now: () => now,
            web: (settings, ct) => CodexQuotaProvider.FetchWebAsync(settings, http, ct),
            cli: (_, _) => Task.FromResult(Snapshot("CLI")));

        Assert.Equal("CLI", (await provider.FetchAsync(settings, default)).SourceLabel);
        now = Start.AddSeconds(19);
        Assert.Equal("CLI", (await provider.FetchAsync(settings, default)).SourceLabel);
        Assert.Single(requests);
        now = now.AddSeconds(1);
        var result = await provider.FetchAsync(settings, default);
        Assert.Equal("接口", result.SourceLabel);
        Assert.Equal(75, result.PrimaryMetric!.RemainingPercent);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request => Assert.Equal(
            (HttpMethod.Get, "https://chatgpt.com/backend-api/wham/usage", "Bearer fixture-access", "fixture-account"), request));
    }

    [Theory]
    [InlineData(null, 300)]
    [InlineData(45, 45)]
    [InlineData(9000, 1800)]
    public async Task RateLimitBackoffUsesRetryAfterAndForceBypassesIt(int? headerSeconds, int expectedSeconds)
    {
        var now = Start;
        var web = 0;
        var provider = new CodexQuotaProvider(now: () => now,
            web: (_, _) =>
            {
                web++;
                var header = headerSeconds is { } delay
                    ? new RetryConditionHeaderValue(TimeSpan.FromSeconds(delay))
                    : null;
                throw new CodexQuotaProvider.WebRateLimitedException(header);
            },
            cli: (_, _) => Task.FromResult(Snapshot("CLI")));
        var settings = new PluginSettings { EnableCodexWebFallback = true };

        Assert.Equal("CLI", (await provider.FetchAsync(settings, default)).SourceLabel);
        Assert.Equal(1, web);
        await provider.FetchAsync(settings, true, default);
        Assert.Equal(2, web);
        now = Start.AddSeconds(expectedSeconds - 1);
        await provider.FetchAsync(settings, default);
        Assert.Equal(2, web);
        now = now.AddSeconds(1);
        await provider.FetchAsync(settings, default);
        Assert.Equal(3, web);
    }

    [Fact]
    public async Task FailedChannelsPreferMemoryThenReadOnlySanitizedDisk()
    {
        const string secret = "opaquePrivateValue";
        var store = new CodexLocalCacheStore(_directory);
        var now = Start;
        var offline = false;
        var metric = new QuotaMetric(secret + "-primary", secret, "email@example.com", 75, 25, 300, Start.AddHours(1), true);
        var snapshot = Snapshot("接口") with
        {
            PrimaryMetric = metric, Groups = [metric], CreditsSummary = secret, ErrorMessage = "stderr " + secret
        };
        var provider = new CodexQuotaProvider(store, () => now,
            (_, _) => offline ? throw new HttpRequestException(secret, null, HttpStatusCode.Unauthorized) : Task.FromResult(snapshot),
            (_, _) => throw new IOException(secret));
        var settings = new PluginSettings { EnableCodexWebFallback = true };
        await provider.FetchAsync(settings, default);

        var json = await File.ReadAllTextAsync(store.CachePath);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(new[] { "PlanName", "CreditsSummary", "UpdatedAt", "Groups" }, doc.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(new[] { "Id", "Label", "ShortLabel", "RemainingPercent", "UsedPercent", "WindowMinutes", "ResetsAt", "IsAvailable" },
            doc.RootElement.GetProperty("Groups")[0].EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain(secret, json);
        Assert.DoesNotContain("stderr", json);
        Assert.DoesNotContain("@", json);
        Assert.Single(Directory.GetFiles(_directory));

        offline = true;
        now = now.AddMinutes(2);
        var memory = await provider.FetchAsync(settings, default);
        Assert.Equal(QuotaFetchStatus.Cached, memory.Status);
        Assert.Equal(75, memory.PrimaryMetric!.RemainingPercent);
        Assert.Equal("5h", memory.PrimaryMetric.Label);
        Assert.Null(memory.CreditsSummary);
        Assert.DoesNotContain(secret, JsonSerializer.Serialize(memory));
        Assert.DoesNotContain("@", JsonSerializer.Serialize(memory));
        Assert.Equal(Start, memory.SourceUpdatedAt);
        Assert.Equal(now, memory.FetchedAt);
        Assert.Equal("Codex 额度不可用 (web=http_401, cli=failed)", memory.ErrorMessage);

        var restarted = new CodexQuotaProvider(store, () => now,
            (_, _) => throw new IOException(secret), (_, _) => throw new IOException(secret));
        var disk = await restarted.FetchAsync(settings, default);
        Assert.Equal(QuotaFetchStatus.Cached, disk.Status);
        Assert.Equal("本地缓存", disk.SourceLabel);
        Assert.Equal("plus", disk.PlanName);
        Assert.Equal(75, disk.PrimaryMetric!.RemainingPercent);
        Assert.Equal(metric.ResetsAt, disk.PrimaryMetric.ResetsAt);
        Assert.Equal(Start, disk.SourceUpdatedAt);
        Assert.Equal(now, disk.FetchedAt);
        Assert.Equal(json, await File.ReadAllTextAsync(store.CachePath));

        File.Delete(store.CachePath);
        var unavailable = await restarted.FetchAsync(settings, default);
        Assert.Equal(QuotaFetchStatus.Unavailable, unavailable.Status);
        Assert.Equal("Codex 额度不可用 (web=failed, cli=failed)", unavailable.ErrorMessage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SanitizesPlanAndCreditsBeforeReturningFreshAndMemorySnapshots(bool useWeb)
    {
        var offline = false;
        QuotaSnapshot Fetch(string source) => offline
            ? throw new IOException("private@example.com")
            : Snapshot(source) with { PlanName = "private@example.com", CreditsSummary = "Bearer fixture-secret" };
        var provider = new CodexQuotaProvider(web: (_, _) => Task.FromResult(Fetch("接口")),
            cli: (_, _) => Task.FromResult(Fetch("CLI")));
        var settings = new PluginSettings { EnableCodexWebFallback = useWeb };
        var fresh = await provider.FetchAsync(settings, default);
        offline = true;
        var cached = await provider.FetchAsync(settings, default);

        Assert.Equal(QuotaFetchStatus.Ok, fresh.Status);
        Assert.Equal(QuotaFetchStatus.Cached, cached.Status);
        Assert.All(new[] { fresh, cached }, snapshot =>
        {
            Assert.Null(snapshot.PlanName);
            Assert.Null(snapshot.CreditsSummary);
            Assert.DoesNotContain("private@example.com", JsonSerializer.Serialize(snapshot));
            Assert.DoesNotContain("fixture-secret", JsonSerializer.Serialize(snapshot));
        });
    }

    [Fact]
    public void InvalidCustomPathFallsBackAndNativeExecutableWinsAcrossDirectories()
    {
        var early = Directory.CreateDirectory(Path.Combine(_directory, "early")).FullName;
        var late = Directory.CreateDirectory(Path.Combine(_directory, "late")).FullName;
        var native = Path.Combine(late, OperatingSystem.IsWindows() ? "codex.exe" : "codex");
        var wrapper = Path.Combine(early, "codex.cmd");
        File.WriteAllText(wrapper, "");
        File.WriteAllText(native, "");

        Assert.Equal(native, CodexQuotaProvider.FindExecutable(Path.Combine(_directory, "missing"), [early, late]));
        Assert.Equal(wrapper, CodexQuotaProvider.FindExecutable(wrapper, [early, late]));
        if (OperatingSystem.IsWindows())
        {
            File.Delete(native);
            Assert.Equal(wrapper, CodexQuotaProvider.FindExecutable("", [early, late]));
        }
    }

    [Fact]
    public void McpOverridesUseOnlyDistinctSafeTableNames()
    {
        var arguments = CodexQuotaProvider.BuildMcpDisableArguments(
        [
            "[mcp_servers.first]",
            "command = \"secret-command\"",
            "[mcp_servers.\"with-dash_2\"] # comment",
            "[mcp_servers.first.env]",
            "[mcp_servers.\"first\"]",
            "[mcp_servers.\"unsafe.name\"]",
            "# [mcp_servers.commented]",
            "[other.example]"
        ]);
        Assert.Equal(new[] { "-c", "mcp_servers.first.enabled=false", "-c", "mcp_servers.with-dash_2.enabled=false" }, arguments);
        var start = CodexQuotaProvider.CreateCliStartInfo("codex.exe", arguments);
        Assert.True(start.CreateNoWindow);
        Assert.False(start.UseShellExecute);
        Assert.Equal(new[] { "app-server" }.Concat(arguments), start.ArgumentList);
    }

    [Fact]
    public void McpOverridesHandleNestedTablesAndDottedKeysOutsideMultilineStrings()
    {
        var args = CodexQuotaProvider.BuildMcpDisableArguments(
        [
            "description = \"\"\"",
            "[mcp_servers.fake_basic]",
            "\"\"\" # end",
            "literal = '''",
            "[mcp_servers.fake_literal.env]",
            "'''",
            "[mcp_servers.demo.env] # comment",
            "[mcp_servers.\"quoted-name\".env.\"nested#key\"]",
            "# [mcp_servers.fake_comment]",
            "[mcp_servers]",
            "direct.command = \"fixture # value\"",
            "\"nested-key\".env.command = \"\"\"",
            "[mcp_servers.fake_inside_assignment]",
            "fake_key.command = bogus",
            "\"\"\"",
            "demo.args = []",
            "demo.array = [",
            "[true]",
            "]",
            "after-array.command = \"fixture\"",
            "[another_table]",
            "fake_outside.command = \"ignored\""
        ]);

        Assert.Equal(new[]
        {
            "-c", "mcp_servers.demo.enabled=false",
            "-c", "mcp_servers.quoted-name.enabled=false",
            "-c", "mcp_servers.direct.enabled=false",
            "-c", "mcp_servers.nested-key.enabled=false",
            "-c", "mcp_servers.after-array.enabled=false"
        }, args);
    }

    private static QuotaSnapshot Snapshot(string source) => new("codex", "Codex", "CX", QuotaFetchStatus.Ok,
        source, null, null, [], "plus", "12.5", Start, null, null);

    private sealed class WebHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
    }
}
