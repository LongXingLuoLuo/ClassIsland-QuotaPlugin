using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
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
    private readonly AntigravityOAuthService? _oauthService;
    private CancellationTokenSource? _signInCts;
    private bool _isAttached;
    private bool _isSyncing;
    private bool _isRefreshingAll;
    private bool _isSigningIn;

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
        QuotaCoordinatorService coordinator,
        AntigravityOAuthService oauthService)
        : this()
    {
        _settingsService = pluginSettingsService;
        _coordinator = coordinator;
        _oauthService = oauthService;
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
        if (_oauthService is not null)
            _oauthService.AuthStateChanged += OnOAuthStateChanged;

        SyncSettingsToUi();
        RefreshOverviewCards();
        RefreshOAuthStatusUi();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_isAttached)
            return;

        _isAttached = false;
        CancelPendingSignIn();

        if (_settingsService is not null)
            _settingsService.Settings.PropertyChanged -= OnPluginSettingsChanged;
        if (_coordinator is not null)
            _coordinator.SnapshotUpdated -= OnSnapshotUpdated;
        if (_oauthService is not null)
            _oauthService.AuthStateChanged -= OnOAuthStateChanged;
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

    private void OnOAuthStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isAttached)
                RefreshOAuthStatusUi();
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

            AntigravityCloudRealtimeSwitch.IsChecked = s.EnableAntigravityCloudRealtime;
            AntigravityAuthModeComboBox.SelectedIndex = (int)s.AntigravityRealtimeAuthMode;
            AntigravityAuthModeComboBox.IsEnabled = s.EnableAntigravityCloudRealtime;

            if (AntigravityCloudEndpointInput.Text != s.AntigravityCloudEndpoint)
                AntigravityCloudEndpointInput.Text = s.AntigravityCloudEndpoint;
            if (AntigravityOAuthClientIdInput.Text != s.AntigravityOAuthClientId)
                AntigravityOAuthClientIdInput.Text = s.AntigravityOAuthClientId;
            if (AntigravityOAuthClientSecretInput.Text != s.AntigravityOAuthClientSecret)
                AntigravityOAuthClientSecretInput.Text = s.AntigravityOAuthClientSecret;

            AntigravityCacheFallbackSwitch.IsChecked = s.EnableAntigravityCacheFallback;
            if (AntigravityAccountsPathInput.Text != s.OpenCodeAntigravityAccountsPath)
                AntigravityAccountsPathInput.Text = s.OpenCodeAntigravityAccountsPath;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void RefreshOAuthStatusUi()
    {
        var status = _oauthService?.Status;
        var isSignedIn = status?.IsSignedIn == true;
        var isLight = QuotaVisualHelper.IsLightTheme(this);

        if (_isSigningIn)
        {
            OAuthStatusDot.Fill = isLight ? QuotaVisualHelper.LightWarningAccent : QuotaVisualHelper.WarningAccent;
            OAuthStatusText.Text = "正在等待浏览器完成 Google OAuth 授权…";
            OAuthTimeText.IsVisible = false;
            OAuthSignInButton.Content = "正在等待浏览器授权…";
            OAuthSignInButton.IsEnabled = false;
            OAuthCancelButton.IsVisible = true;
            OAuthSignOutButton.IsEnabled = false;
            return;
        }

        OAuthCancelButton.IsVisible = false;
        OAuthSignInButton.IsEnabled = _oauthService is not null;

        if (isSignedIn)
        {
            var hint = string.IsNullOrWhiteSpace(status!.AccountHint) ? "Google 账号" : status.AccountHint;
            OAuthStatusDot.Fill = isLight ? QuotaVisualHelper.LightNormalAccent : QuotaVisualHelper.NormalAccent;
            OAuthStatusText.Text = $"已登录 · {hint}（Windows DPAPI 加密保存）";
            if (status.SignedInAt is { } signedAt)
            {
                OAuthTimeText.Text = $"授权时间：{signedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
                OAuthTimeText.IsVisible = true;
            }
            else
            {
                OAuthTimeText.IsVisible = false;
            }

            OAuthSignInButton.Content = "重新授权账号";
            OAuthSignOutButton.IsEnabled = true;
        }
        else
        {
            OAuthStatusDot.Fill = isLight ? QuotaVisualHelper.LightMutedAccent : QuotaVisualHelper.MutedAccent;
            OAuthStatusText.Text = "未登录（点击授权后可脱离 OpenCode 独立实时查询）";
            OAuthTimeText.IsVisible = false;
            OAuthSignInButton.Content = "使用 Google 账号登录";
            OAuthSignOutButton.IsEnabled = false;
        }
    }

    private void SetOAuthFeedback(string? message, IBrush? foreground = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            OAuthMessageText.IsVisible = false;
            OAuthMessageText.Text = "";
            return;
        }

        OAuthMessageText.Text = message;
        if (foreground is not null)
            OAuthMessageText.Foreground = foreground;
        else
            OAuthMessageText.ClearValue(TextBlock.ForegroundProperty);
        OAuthMessageText.IsVisible = true;
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        ApplyThemeIcons();
        if (_isAttached)
        {
            RefreshOverviewCards();
            RefreshOAuthStatusUi();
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
        else if (ReferenceEquals(sender, AntigravityAccountsPathInput))
            s.OpenCodeAntigravityAccountsPath = AntigravityAccountsPathInput.Text ?? "";
        else if (ReferenceEquals(sender, AntigravityOAuthClientIdInput))
            s.AntigravityOAuthClientId = AntigravityOAuthClientIdInput.Text?.Trim() ?? "";
        else if (ReferenceEquals(sender, AntigravityOAuthClientSecretInput))
            s.AntigravityOAuthClientSecret = AntigravityOAuthClientSecretInput.Text?.Trim() ?? "";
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
        else if (ReferenceEquals(sender, AntigravityCacheFallbackSwitch))
        {
            s.EnableAntigravityCacheFallback = AntigravityCacheFallbackSwitch.IsChecked ?? false;
        }
        else if (ReferenceEquals(sender, AntigravityCloudRealtimeSwitch))
        {
            var enabled = AntigravityCloudRealtimeSwitch.IsChecked ?? false;
            s.EnableAntigravityCloudRealtime = enabled;
            AntigravityAuthModeComboBox.IsEnabled = enabled;
            TriggerAntigravityRefresh();
        }
    }

    private void OnAuthModeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSyncing || _settingsService is null || AntigravityAuthModeComboBox.SelectedIndex < 0)
            return;

        _settingsService.Settings.AntigravityRealtimeAuthMode =
            (AntigravityRealtimeAuthMode)AntigravityAuthModeComboBox.SelectedIndex;
        TriggerAntigravityRefresh();
    }

    private void OnCloudEndpointSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isSyncing || _settingsService is null)
            return;

        if (AntigravityCloudEndpointInput.SelectedItem is string selected && !string.IsNullOrWhiteSpace(selected))
        {
            _settingsService.Settings.AntigravityCloudEndpoint = selected.Trim();
        }
    }

    private void OnCloudEndpointLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_isSyncing || _settingsService is null)
            return;

        var text = AntigravityCloudEndpointInput.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(text))
            text = "https://daily-cloudcode-pa.googleapis.com";

        _settingsService.Settings.AntigravityCloudEndpoint = text;
        if (AntigravityCloudEndpointInput.Text != text)
        {
            _isSyncing = true;
            try { AntigravityCloudEndpointInput.Text = text; }
            finally { _isSyncing = false; }
        }
    }

    private async void OnOAuthSignInClick(object? sender, RoutedEventArgs e)
    {
        if (_isSigningIn || _oauthService is null || _settingsService is null)
            return;

        CancelPendingSignIn();
        var cts = new CancellationTokenSource();
        _signInCts = cts;
        _isSigningIn = true;
        SetOAuthFeedback(null);
        RefreshOAuthStatusUi();

        try
        {
            await _oauthService.SignInInteractiveAsync(_settingsService.Settings, cts.Token);
            if (!_isAttached)
                return;

            _isSigningIn = false;
            RefreshOAuthStatusUi();
            SetOAuthFeedback("授权成功，正在刷新 Antigravity 实时额度…", QuotaVisualHelper.NormalAccent);
            if (_coordinator is not null)
                await _coordinator.RefreshProviderAsync("antigravity", force: true);
            if (_isAttached)
                SetOAuthFeedback("授权成功，已更新 Antigravity 实时额度。", QuotaVisualHelper.NormalAccent);
        }
        catch (OperationCanceledException)
        {
            if (_isAttached)
                SetOAuthFeedback("已取消 Google 账号授权。", QuotaVisualHelper.WarningAccent);
        }
        catch (Exception ex)
        {
            if (_isAttached)
                SetOAuthFeedback(ex.Message, QuotaVisualHelper.CriticalAccent);
        }
        finally
        {
            if (ReferenceEquals(_signInCts, cts))
                _signInCts = null;
            cts.Dispose();
            _isSigningIn = false;
            if (_isAttached)
            {
                RefreshOAuthStatusUi();
                RefreshOverviewCards();
            }
        }
    }

    private void OnOAuthCancelClick(object? sender, RoutedEventArgs e)
    {
        CancelPendingSignIn();
    }

    private async void OnOAuthSignOutClick(object? sender, RoutedEventArgs e)
    {
        if (_isSigningIn || _oauthService is null)
            return;

        try
        {
            _oauthService.SignOut();
            SetOAuthFeedback("已清除独立登录凭证。", QuotaVisualHelper.MutedAccent);
            RefreshOAuthStatusUi();
            if (_coordinator is not null)
                await _coordinator.RefreshProviderAsync("antigravity", force: true);
            if (_isAttached)
                RefreshOverviewCards();
        }
        catch (Exception ex)
        {
            if (_isAttached)
                SetOAuthFeedback($"退出登录失败：{ex.Message}", QuotaVisualHelper.CriticalAccent);
        }
    }

    private void CancelPendingSignIn()
    {
        var cts = _signInCts;
        if (cts is null)
            return;

        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void TriggerAntigravityRefresh()
    {
        if (_coordinator is null)
            return;

        _ = RefreshAntigravitySafeAsync();
    }

    private async Task RefreshAntigravitySafeAsync()
    {
        if (_coordinator is null)
            return;

        try
        {
            await _coordinator.RefreshProviderAsync("antigravity", force: true);
        }
        catch
        {
            // Coordinator isolates provider errors; keep UI responsive.
        }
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
