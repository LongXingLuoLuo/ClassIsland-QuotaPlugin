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
    "A8F3D210-4E7B-4C91-9B52-1C6E8F04D3A1",
    "Codex 额度",
    "quota_icon(codex)",
    "在顶栏显示 OpenAI Codex 5h/7d 剩余额度")]
public partial class CodexQuotaComponent : ComponentBase<CodexComponentSettings>
{
    private const string ProviderId = "codex";

    private readonly QuotaCoordinatorService? _coordinator;
    private readonly PluginSettingsService? _pluginSettingsService;
    private CodexComponentSettings? _subscribedSettings;
    private bool _isAttached;

    public CodexQuotaComponent()
    {
        InitializeComponent();
    }

    [ActivatorUtilitiesConstructor]
    public CodexQuotaComponent(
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
        var preferred = settings?.PreferredWindow ?? CodexPreferredWindow.Auto;
        var (primary, secondary) = QuotaVisualHelper.SelectCodexMetrics(snapshot, preferred);
        DisplayView.UpdateState(
            snapshot,
            primary,
            secondary,
            settings,
            _pluginSettingsService?.Settings,
            fallbackTag: "CX",
            fallbackName: "Codex");
    }
}
