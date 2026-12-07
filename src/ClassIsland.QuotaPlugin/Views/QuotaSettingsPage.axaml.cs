using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.QuotaPlugin.Controls;
using ClassIsland.QuotaPlugin.Models;
using ClassIsland.QuotaPlugin.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ClassIsland.QuotaPlugin.Views;

[SettingsPageInfo("lxll.quota-monitor.settings", "AI 额度监控", "\uE8E1", "\uE8E0")]
public partial class QuotaSettingsPage : SettingsPageBase
{
    private readonly PluginSettingsService? _settingsService;
    private readonly QuotaCoordinatorService? _coordinator;
    private bool _isAttached;
    private bool _isSyncing;
    private bool _isRefreshingAll;

    public QuotaSettingsPage()
    {
        InitializeComponent();
        CodexSummaryText.FontFeatures = QuotaVisualHelper.CreateTabularFigures();
        AntigravitySummaryText.FontFeatures = QuotaVisualHelper.CreateTabularFigures();
        CodexProviderIcon.Data = QuotaVisualHelper.CreateProviderIconGeometry("codex", "CX");
        AntigravityProviderIcon.Data = QuotaVisualHelper.CreateProviderIconGeometry("antigravity", "AG");
        ApplyThemeIcons();
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
    }

    [ActivatorUtilitiesConstructor]
    public QuotaSettingsPage(
        PluginSettingsService pluginSettingsService,
        QuotaCoordinatorService coordinator)
        : this()
    {
        _settingsService = pluginSettingsService;
        _coordinator = coordinator;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_isAttached)
            return;

        _isAttached = true;
        if (_settingsService is not null)
            _settingsService.Settings.PropertyChanged += OnPluginSettingsChanged;
        if (_coordinator is not null)
            _coordinator.SnapshotUpdated += OnSnapshotUpdated;

        SyncSettingsToUi();
        RefreshOverviewCards();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_isAttached)
            return;

        _isAttached = false;

        if (_settingsService is not null)
            _settingsService.Settings.PropertyChanged -= OnPluginSettingsChanged;
        if (_coordinator is not null)
            _coordinator.SnapshotUpdated -= OnSnapshotUpdated;
    }

    private void OnPluginSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isAttached) return;
            SyncSettingsToUi();
            RefreshOverviewCards();
        });
    }

    private void OnSnapshotUpdated(object? sender, QuotaSnapshot snapshot)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isAttached)
                RefreshOverviewCards();
        });
    }

    private void SyncSettingsToUi()
    {
        if (_settingsService is null)
            return;

        var s = _settingsService.Settings;
        _isSyncing = true;
        try
        {
            RefreshIntervalInput.Value = s.RefreshIntervalSeconds;
            WarningThresholdInput.Value = (decimal)s.WarningThresholdPercent;
            CriticalThresholdInput.Value = (decimal)s.CriticalThresholdPercent;

            if (CodexPathInput.Text != s.CodexExecutablePath)
                CodexPathInput.Text = s.CodexExecutablePath;
            CodexWebFallbackSwitch.IsChecked = s.EnableCodexWebFallback;
            if (CodexAuthPathInput.Text != s.CodexAuthFilePath)
                CodexAuthPathInput.Text = s.CodexAuthFilePath;

            AntigravityLocalServiceSwitch.IsChecked = s.EnableAntigravityLocalService;
            AntigravityLocalIntervalInput.Value = s.AntigravityLocalServiceIntervalSeconds;
            AntigravityCliSwitch.IsChecked = s.EnableAntigravityCli;
            AntigravityCliIntervalInput.Value = s.AntigravityCliIntervalSeconds;
            AntigravityLocalCacheSwitch.IsChecked = s.EnableAntigravityLocalCacheFallback;
            if (AntigravityExecutablePathInput.Text != s.AntigravityExecutablePath)
                AntigravityExecutablePathInput.Text = s.AntigravityExecutablePath;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        ApplyThemeIcons();
        if (_isAttached)
        {
            RefreshOverviewCards();
        }
    }

    private void ApplyThemeIcons()
    {
        var iconBrush = QuotaVisualHelper.GetIconBrush(QuotaVisualHelper.IsLightTheme(this));
        CodexProviderIcon.Fill = iconBrush;
        AntigravityProviderIcon.Fill = iconBrush;
    }

    private void RefreshOverviewCards()
    {
        var settings = _settingsService?.Settings;
        var isLight = QuotaVisualHelper.IsLightTheme(this);
        ApplyThemeIcons();

        UpdateProviderTile(
            _coordinator?.GetSnapshot("codex"),
            settings,
            isLight,
            CodexStatusDot,
            CodexSourceText,
            CodexSummaryText,
            CodexTimeText);

        UpdateProviderTile(
            _coordinator?.GetSnapshot("antigravity"),
            settings,
            isLight,
            AntigravityStatusDot,
            AntigravitySourceText,
            AntigravitySummaryText,
            AntigravityTimeText);
    }

    private static void UpdateProviderTile(
        QuotaSnapshot? snapshot,
        PluginSettings? settings,
        bool isLight,
        Avalonia.Controls.Shapes.Ellipse dot,
        TextBlock sourceText,
        TextBlock summaryText,
        TextBlock timeText)
    {
        var (dotBrush, sourceLabel) = QuotaVisualHelper.GetSourceStatusBadge(snapshot, isLight);
        dot.Fill = dotBrush;
        sourceText.Text = sourceLabel;
        timeText.Text = QuotaVisualHelper.FormatTimestamp(snapshot);

        var metrics = QuotaVisualHelper.GetDisplayMetrics(snapshot);
        if (metrics.Count > 0)
        {
            var parts = metrics
                .Take(3)
                .Select(m => $"{m.ShortLabel} {QuotaVisualHelper.FormatPercent(m.GetDisplayPercent(PercentDisplayMode.Remaining))}")
                .ToArray();
            summaryText.Text = string.Join(" · ", parts);

            var warn = settings?.WarningThresholdPercent ?? 40d;
            var crit = settings?.CriticalThresholdPercent ?? 20d;
            var allWeekly = metrics.All(QuotaVisualHelper.IsWeeklyMetric);
            var worstHealth = metrics
                .Select(m => m.GetHealthLevel(warn, crit))
                .Where(h => h != QuotaHealthLevel.Unknown)
                .DefaultIfEmpty(QuotaHealthLevel.Unknown)
                .Max();
            var palette = QuotaVisualHelper.GetPalette(worstHealth, snapshot!.Status, isLight, isSecondaryAccent: allWeekly);
            summaryText.Foreground = palette.Accent;
        }
        else
        {
            summaryText.ClearValue(TextBlock.ForegroundProperty);
            summaryText.Text = snapshot switch
            {
                null => "尚未获取额度数据",
                { Status: QuotaFetchStatus.Loading } => "正在采集中…",
                { ErrorMessage: { Length: > 0 } err } => err,
                { Status: QuotaFetchStatus.Unavailable } => "当前数据源不可用",
                _ => "暂无可用指标"
            };
        }
    }

    private void OnNumericSettingChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (_isSyncing || _settingsService is null || e.NewValue is not { } value)
            return;

        var s = _settingsService.Settings;
        if (ReferenceEquals(sender, RefreshIntervalInput))
            s.RefreshIntervalSeconds = Math.Clamp((int)Math.Round(value), 30, 3600);
        else if (ReferenceEquals(sender, AntigravityLocalIntervalInput))
            s.AntigravityLocalServiceIntervalSeconds = (int)Math.Clamp(Math.Round(value), 60, int.MaxValue);
        else if (ReferenceEquals(sender, AntigravityCliIntervalInput))
            s.AntigravityCliIntervalSeconds = (int)Math.Clamp(Math.Round(value), 180, int.MaxValue);
        else if (ReferenceEquals(sender, WarningThresholdInput))
            s.WarningThresholdPercent = Math.Clamp((double)value, 0d, 100d);
        else if (ReferenceEquals(sender, CriticalThresholdInput))
            s.CriticalThresholdPercent = Math.Clamp((double)value, 0d, 100d);
    }

    private void OnTextSettingChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isSyncing || _settingsService is null)
            return;

        var s = _settingsService.Settings;
        if (ReferenceEquals(sender, CodexPathInput))
            s.CodexExecutablePath = CodexPathInput.Text ?? "";
        else if (ReferenceEquals(sender, CodexAuthPathInput))
            s.CodexAuthFilePath = CodexAuthPathInput.Text ?? "";
        else if (ReferenceEquals(sender, AntigravityExecutablePathInput))
            s.AntigravityExecutablePath = AntigravityExecutablePathInput.Text ?? "";
    }

    private void OnToggleSettingChanged(object? sender, RoutedEventArgs e)
    {
        if (_isSyncing || _settingsService is null)
            return;

        var s = _settingsService.Settings;
        if (ReferenceEquals(sender, CodexWebFallbackSwitch))
        {
            s.EnableCodexWebFallback = CodexWebFallbackSwitch.IsChecked ?? false;
        }
        else if (ReferenceEquals(sender, AntigravityLocalServiceSwitch))
            s.EnableAntigravityLocalService = AntigravityLocalServiceSwitch.IsChecked ?? false;
        else if (ReferenceEquals(sender, AntigravityCliSwitch))
            s.EnableAntigravityCli = AntigravityCliSwitch.IsChecked ?? false;
        else if (ReferenceEquals(sender, AntigravityLocalCacheSwitch))
            s.EnableAntigravityLocalCacheFallback = AntigravityLocalCacheSwitch.IsChecked ?? false;
    }

    private async void OnRefreshAllClick(object? sender, RoutedEventArgs e)
    {
        if (_isRefreshingAll || _coordinator is null)
            return;

        _isRefreshingAll = true;
        RefreshAllButton.IsEnabled = false;
        RefreshAllButton.Content = "刷新中…";

        try
        {
            await _coordinator.RefreshAllAsync(force: true);
        }
        catch
        {
            // Coordinator isolates provider errors; keep UI responsive.
        }
        finally
        {
            _isRefreshingAll = false;
            RefreshAllButton.IsEnabled = true;
            RefreshAllButton.Content = "立即全部刷新";
            RefreshOverviewCards();
        }
    }
}
