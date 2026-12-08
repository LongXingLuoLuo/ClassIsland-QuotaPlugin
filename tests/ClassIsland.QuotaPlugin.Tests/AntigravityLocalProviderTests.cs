using System.Net;
using System.Text.Json;
using ClassIsland.QuotaPlugin.Models;
using ClassIsland.QuotaPlugin.Services;
using ClassIsland.QuotaPlugin.Services.Providers;
using Xunit;

namespace ClassIsland.QuotaPlugin.Tests;

public sealed class AntigravityLocalProviderTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "quota-tests-" + Guid.NewGuid());
    private static QuotaSnapshot Snapshot() => new("antigravity", "private-email@example.com", "AG", QuotaFetchStatus.Ok,
        "csrf-secret", null, null, new[] { new QuotaMetric("gemini", "Gemini", "G", 40, 60, 300, null, true) },
        "Pro", "token-secret", DateTimeOffset.UtcNow, null, "process-secret");
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }

    [Theory]
    [InlineData(true, 12346, "replacement-fixture")]
    [InlineData(false, 12345, "rotated-fixture")]
    [InlineData(false, 12346, "old-fixture")]
    public async Task ReusesUnchangedHubButRescansWhenHubChanges(bool deleteHub, int updatedPort, string updatedToken)
    {
        Directory.CreateDirectory(_directory);
        var hub = Path.Combine(_directory, "hub_test.json");
        var otherHub = Path.Combine(_directory, "hub_other.json");
        Task WriteHub(string path, int httpPort, string csrfToken) =>
            File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { pid = Environment.ProcessId, httpPort, csrfToken }));

        var requests = new List<(int Port, string Method, string Token)>();
        using var http = new HttpClient(new LocalHandler(request =>
        {
            var uri = request.RequestUri!;
            requests.Add((uri.Port, uri.Segments[^1], request.Headers.GetValues("x-antigravity-csrf-token").Single()));
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"response":{"buckets":[{"bucketId":"gemini-5h","remainingFraction":0.4}]}}""")
            };
        }));
        var provider = new AntigravityQuotaProvider();
        await WriteHub(hub, 12345, "old-fixture");
        Assert.NotNull(await provider.LocalAsync(_directory, http, default));
        await WriteHub(otherHub, 12346, "replacement-fixture");
        File.SetLastWriteTimeUtc(otherHub, DateTime.UtcNow.AddMinutes(1));
        Assert.NotNull(await provider.LocalAsync(_directory, http, default));
        if (deleteHub) File.Delete(hub);
        else
        {
            File.Delete(otherHub);
            await WriteHub(hub, updatedPort, updatedToken);
        }
        Assert.NotNull(await provider.LocalAsync(_directory, http, default));

        Assert.Equal(new[]
        {
            (12345, "RetrieveUserQuotaSummary", "old-fixture"),
            (12345, "RetrieveUserQuotaSummary", "old-fixture"),
            (updatedPort, "RetrieveUserQuotaSummary", updatedToken)
        }, requests);
    }

    [Fact]
    public async Task UnavailableDiagnosticDoesNotExposeLocalErrors()
    {
        var provider = new AntigravityQuotaProvider(local: _ => throw new IOException("fixture-secret"));
        var result = await provider.FetchAsync(new(), true, default);
        Assert.Equal(QuotaFetchStatus.Unavailable, result.Status);
        Assert.Equal("Antigravity 本地服务暂无额度数据", result.ErrorMessage);
    }

    private sealed class LocalHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    [Fact]
    public async Task CacheWritesOnlyAllowlistedDataAndFallbackIsReadOnly()
    {
        var store = new AntigravityLocalCacheStore(_directory);
        var provider = new AntigravityQuotaProvider(store, local: _ => Task.FromResult<QuotaSnapshot?>(Snapshot()));
        var fresh = await provider.FetchAsync(new(), true, default);
        var bytes = await File.ReadAllBytesAsync(store.CachePath);
        using var doc = JsonDocument.Parse(bytes);
        Assert.Equal(new[] { "PlanName", "UpdatedAt", "Groups" }, doc.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(new[] { "Id", "Label", "ShortLabel", "RemainingPercent", "UsedPercent", "WindowMinutes", "ResetsAt", "IsAvailable" }, doc.RootElement.GetProperty("Groups")[0].EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain("secret", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain("@", System.Text.Encoding.UTF8.GetString(bytes));
        var offline = new AntigravityQuotaProvider(store, local: _ => Task.FromResult<QuotaSnapshot?>(null));
        var cached = await offline.FetchAsync(new(), false, default);
        Assert.Equal(QuotaFetchStatus.Cached, cached.Status);
        Assert.Equal("本地缓存", cached.SourceLabel);
        Assert.Equal(fresh.FetchedAt, cached.SourceUpdatedAt);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(store.CachePath));
        Assert.Equal(QuotaFetchStatus.Unavailable, (await offline.FetchAsync(new() { EnableAntigravityLocalCacheFallback = false }, false, default)).Status);
    }

    [Fact]
    public async Task LocalServiceRespectsCooldownAndForceAndKeepsMemoryAfterFailure()
    {
        var now = DateTimeOffset.UtcNow;
        var localCalls = 0;
        var localWorks = true;
        var provider = new AntigravityQuotaProvider(now: () => now, local: _ =>
        {
            localCalls++;
            return Task.FromResult<QuotaSnapshot?>(localWorks ? Snapshot() : null);
        });
        var settings = new PluginSettings();
        Assert.Equal(TimeSpan.FromSeconds(180), provider.GetRefreshInterval(settings, null));
        Assert.Equal(QuotaFetchStatus.Ok, (await provider.FetchAsync(settings, default)).Status);
        now = now.AddSeconds(179);
        Assert.Equal(QuotaFetchStatus.Ok, (await provider.FetchAsync(settings, default)).Status);
        Assert.Equal(1, localCalls);

        localWorks = false;
        now = now.AddSeconds(1);
        Assert.Equal(QuotaFetchStatus.Cached, (await provider.FetchAsync(settings, default)).Status);
        Assert.Equal(QuotaFetchStatus.Cached, (await provider.FetchAsync(settings, default)).Status);
        Assert.Equal(2, localCalls);

        localWorks = true;
        Assert.Equal(QuotaFetchStatus.Ok, (await provider.FetchAsync(settings, true, default)).Status);
        Assert.Equal(3, localCalls);
        settings.EnableAntigravityLocalService = false;
        Assert.Equal(QuotaFetchStatus.Cached, (await provider.FetchAsync(settings, true, default)).Status);
        Assert.Equal(3, localCalls);
    }

    [Fact]
    public async Task FailedLocalServiceCoolsDownWithOnlyDiskCache()
    {
        var store = new AntigravityLocalCacheStore(_directory);
        await store.WriteAsync(Snapshot(), default);
        var calls = 0;
        var now = DateTimeOffset.UtcNow;
        var provider = new AntigravityQuotaProvider(store, () => now, _ => { calls++; throw new IOException(); });
        Assert.Equal("本地缓存", (await provider.FetchAsync(new(), default)).SourceLabel);
        now = now.AddSeconds(179);
        Assert.Equal("本地缓存", (await provider.FetchAsync(new(), default)).SourceLabel);
        Assert.Equal(1, calls);
        now = now.AddSeconds(1);
        await provider.FetchAsync(new(), default);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void LegacySettingsIgnoreRemovedFieldsAndKeepSupportedValues()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "Settings.json");
        File.WriteAllText(path, """
            {"RefreshIntervalSeconds":77,"EnableAntigravityCloudRealtime":true,"AntigravityCloudEndpoint":"old",
             "AntigravityOAuthClientSecret":"old","OpenCodeAntigravityAccountsPath":"old",
             "CodexExecutablePath":"old","EnableCodexWebFallback":true,"CodexAuthFilePath":"old",
             "EnableAntigravityCli":true,"AntigravityCliIntervalSeconds":600,"AntigravityExecutablePath":"old",
             "EnableAntigravityLocalService":false,"EnableAntigravityLocalCacheFallback":false}
            """);
        using var service = new PluginSettingsService(_directory);
        var settings = service.Settings;
        Assert.Equal(77, settings.RefreshIntervalSeconds);
        Assert.Equal("", settings.CodexSessionsDirectory);
        Assert.False(settings.EnableAntigravityLocalService);
        Assert.False(settings.EnableAntigravityLocalCacheFallback);
        Assert.Equal(180, settings.AntigravityLocalServiceIntervalSeconds);
        settings.AntigravityLocalServiceIntervalSeconds = 0;
        settings.RefreshIntervalSeconds = 0;
        settings.CodexSessionsDirectory = "custom-sessions";
        Assert.Equal(60, settings.AntigravityLocalServiceIntervalSeconds);
        Assert.Equal(30, settings.RefreshIntervalSeconds);
        service.Save();
        var saved = File.ReadAllText(path);
        Assert.Contains("custom-sessions", saved);
        Assert.DoesNotContain("Cli", saved);
        Assert.DoesNotContain("WebFallback", saved);
        Assert.DoesNotContain("Cloud", saved);
    }
}
