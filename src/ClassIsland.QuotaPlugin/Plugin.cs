using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Extensions.Registry;
using ClassIsland.Core.Helpers.UI;
using ClassIsland.QuotaPlugin.Components;
using ClassIsland.QuotaPlugin.Controls;
using ClassIsland.QuotaPlugin.Views;
using ClassIsland.QuotaPlugin.Services;
using ClassIsland.QuotaPlugin.Services.Providers;
using FluentAvalonia.UI.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ClassIsland.QuotaPlugin;

[PluginEntrance]
public sealed class Plugin : PluginBase
{
    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        if (!IconExpressionHelper.IconExpressionHandlers.ContainsKey("quota_icon"))
        {
            IconExpressionHelper.RegisterHandler("quota_icon", static args =>
            {
                var providerId = args.Length > 0 ? args[0] : null;
                return new PathIconSource
                {
                    Data = QuotaVisualHelper.CreateProviderIconGeometry(providerId, null)
                };
            });
        }

        services.AddSingleton(_ => new PluginSettingsService(PluginConfigFolder));
        services.AddSingleton(_ => new AntigravityOAuthService(PluginConfigFolder));
        services.AddSingleton<IQuotaProvider, CodexQuotaProvider>();
        services.AddSingleton<IQuotaProvider, AntigravityQuotaProvider>();
        services.AddSingleton<QuotaCoordinatorService>();
        services.AddHostedService<QuotaStartupService>();
        services.AddComponent<CodexQuotaComponent, CodexQuotaSettingsControl>();
        services.AddComponent<AntigravityQuotaComponent, AntigravityQuotaSettingsControl>();
        services.AddSettingsPage<QuotaSettingsPage>();
    }
}

internal sealed class QuotaStartupService(QuotaCoordinatorService coordinator, PluginSettingsService settings, AntigravityOAuthService oauth) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) { coordinator.Dispose(); settings.Dispose(); oauth.Dispose(); return Task.CompletedTask; }
}
