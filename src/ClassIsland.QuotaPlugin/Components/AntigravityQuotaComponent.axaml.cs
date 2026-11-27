using System.ComponentModel;
using Avalonia;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.QuotaPlugin.Controls;
using ClassIsland.QuotaPlugin.Models;
using ClassIsland.QuotaPlugin.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ClassIsland.QuotaPlugin.Components;

[ComponentInfo(
    "B9E4C321-5F8A-4D02-8C63-2D7F9A15E4B2",
    "Antigravity 额度",
    "quota_icon(antigravity)",
    "在顶栏显示 Antigravity 模型分组剩余额度")]
public partial class AntigravityQuotaComponent : ComponentBase<AntigravityComponentSettings>
{
    private const string ProviderId = "antigravity";

    private readonly QuotaCoordinatorService? _coordinator;
    private readonly PluginSettingsService? _pluginSettingsService;
    private AntigravityComponentSettings? _subscribedSettings;
    private bool _isAttached;

    public AntigravityQuotaComponent()
    {
        InitializeComponent();
    }

    [ActivatorUtilitiesConstructor]
    public AntigravityQuotaComponent(
        QuotaCoordinatorService coordinator,
        PluginSettingsService pluginSettingsService)
        : this()
    {
        _coordinator = coordinator;
        _pluginSettingsService = pluginSettingsService;
        DisplayView.SetRefreshHandler(() => _coordinator.RefreshProviderAsync(ProviderId, force: true));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_isAttached)
            return;

        _isAttached = true;
        _subscribedSettings = Settings;
        if (_subscribedSettings is not null)
            _subscribedSettings.PropertyChanged += OnComponentSettingsChanged;

        if (_pluginSettingsService is not null)
            _pluginSettingsService.Settings.PropertyChanged += OnPluginSettingsChanged;
        if (_coordinator is not null)
            _coordinator.SnapshotUpdated += OnSnapshotUpdated;

        RefreshDisplay();

        if (_coordinator is not null && _coordinator.GetSnapshot(ProviderId) is null)
            _ = _coordinator.RefreshProviderAsync(ProviderId);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_isAttached)
            return;

        _isAttached = false;
        if (_subscribedSettings is not null)
        {
            _subscribedSettings.PropertyChanged -= OnComponentSettingsChanged;
            _subscribedSettings = null;
        }

        if (_pluginSettingsService is not null)
            _pluginSettingsService.Settings.PropertyChanged -= OnPluginSettingsChanged;
        if (_coordinator is not null)
            _coordinator.SnapshotUpdated -= OnSnapshotUpdated;
    }

    private void OnComponentSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(RefreshDisplay);
    }

    private void OnPluginSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PluginSettings.WarningThresholdPercent) or nameof(PluginSettings.CriticalThresholdPercent))
        {
            Dispatcher.UIThread.Post(RefreshDisplay);
        }
    }

    private void OnSnapshotUpdated(object? sender, QuotaSnapshot snapshot)
    {
        if (!string.Equals(snapshot.ProviderId, ProviderId, StringComparison.OrdinalIgnoreCase))
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_isAttached)
                RefreshDisplay(snapshot);
        });
    }

    private void RefreshDisplay()
    {
        RefreshDisplay(_coordinator?.GetSnapshot(ProviderId));
    }

    private void RefreshDisplay(QuotaSnapshot? snapshot)
    {
        var settings = Settings;
        var preferredGroup = settings?.PrimaryGroup ?? AntigravityPrimaryGroup.Lowest;
        var (primary, secondary) = QuotaVisualHelper.SelectAntigravityMetrics(snapshot, preferredGroup);
        DisplayView.UpdateState(
            snapshot,
            primary,
            secondary,
            settings,
            _pluginSettingsService?.Settings,
            fallbackTag: "AG",
            fallbackName: "Antigravity");
    }
}
