using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Controls;

public partial class QuotaDisplayView : UserControl
{
    private readonly record struct CountdownColumnState(
        string? TopText,
        IBrush? TopBrush,
        string? BottomText,
        IBrush? BottomBrush)
    {
        public bool HasTop => !string.IsNullOrWhiteSpace(TopText);
        public bool HasBottom => !string.IsNullOrWhiteSpace(BottomText);
        public bool IsVisible => HasTop || HasBottom;
    }

    private static readonly IBrush LightHoverBrush = new SolidColorBrush(Color.FromArgb(18, 15, 23, 42));
    private static readonly IBrush DarkHoverBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
    private static readonly IBrush LightCachedStroke = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255));
    private static readonly IBrush DarkCachedStroke = new SolidColorBrush(Color.FromArgb(210, 15, 23, 42));

    private static readonly IBrush LightRingSlash = new SolidColorBrush(Color.FromArgb(56, 15, 23, 42));
    private static readonly IBrush DarkRingSlash = new SolidColorBrush(Color.FromArgb(66, 226, 232, 240));

    private readonly QuotaDetailCard _tooltipDetailCard;
    private QuotaSnapshot? _lastSnapshot;
    private QuotaMetric? _lastPrimary;
    private QuotaMetric? _lastSecondary;
    private QuotaComponentSettingsBase? _lastComponentSettings;
    private PluginSettings? _lastPluginSettings;
    private string _lastFallbackTag = "";
    private string _lastFallbackName = "AI 额度";
    private bool _hasState;

    public QuotaDisplayView()
    {
        InitializeComponent();

        _tooltipDetailCard = new QuotaDetailCard { ShowRefreshButton = false };
        FlyoutDetailCard.ShowRefreshButton = true;
        ToolTip.SetTip(RootTrigger, _tooltipDetailCard);

        ApplyTabularFigures();
        ApplyThemeResources(QuotaVisualHelper.IsLightTheme(this));
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
    }

    public void SetRefreshHandler(Func<Task>? refreshHandler)
    {
        FlyoutDetailCard.SetRefreshHandler(refreshHandler);
    }

    public void UpdateState(
        QuotaSnapshot? snapshot,
        QuotaMetric? primary,
        QuotaMetric? secondary,
        QuotaComponentSettingsBase? componentSettings,
        PluginSettings? pluginSettings,
        string fallbackTag,
        string fallbackName)
    {
        _lastSnapshot = snapshot;
        _lastPrimary = primary;
        _lastSecondary = secondary;
        _lastComponentSettings = componentSettings;
        _lastPluginSettings = pluginSettings;
        _lastFallbackTag = fallbackTag;
        _lastFallbackName = fallbackName;
        _hasState = true;

        RenderCurrentState();
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        ApplyThemeResources(QuotaVisualHelper.IsLightTheme(this));
        if (_hasState)
            RenderCurrentState();
    }

    private void ApplyThemeResources(bool isLight)
    {
        Resources["QuotaHoverBrush"] = isLight ? LightHoverBrush : DarkHoverBrush;
    }

    private void RenderCurrentState()
    {
        var snapshot = _lastSnapshot;
        var primary = _lastPrimary;
        var secondary = _lastSecondary;
        var componentSettings = _lastComponentSettings;
        var pluginSettings = _lastPluginSettings;

        var isLight = QuotaVisualHelper.IsLightTheme(this);
        ApplyThemeResources(isLight);

        var style = componentSettings?.DisplayStyle ?? QuotaDisplayStyle.Ring;
        var mode = componentSettings?.PercentMode ?? PercentDisplayMode.Remaining;
        var showLabel = componentSettings?.ShowLabel ?? true;
        var showSecondary = componentSettings?.ShowSecondaryMetric ?? true;
        var showCountdown = componentSettings?.ShowResetCountdown ?? true;
        var compact = componentSettings?.CompactMode ?? false;

        var warn = pluginSettings?.WarningThresholdPercent ?? 40d;
        var crit = pluginSettings?.CriticalThresholdPercent ?? 20d;

        var status = snapshot?.Status ?? QuotaFetchStatus.Idle;
        var isCached = status == QuotaFetchStatus.Cached;
        var isUnavailable = status is QuotaFetchStatus.Idle or QuotaFetchStatus.Loading or QuotaFetchStatus.Unavailable or QuotaFetchStatus.Error;

        var primaryPercent = primary?.GetDisplayPercent(mode);
        var secondaryPercent = secondary?.GetDisplayPercent(mode);

        var showDualVisual = showSecondary && secondary is not null && secondaryPercent.HasValue;
        var showSecondaryText = !compact && showDualVisual;

        var primaryHealth = primary?.GetHealthLevel(warn, crit) ?? QuotaHealthLevel.Unknown;
        var secondaryHealth = secondary?.GetHealthLevel(warn, crit) ?? QuotaHealthLevel.Unknown;

        // 按周期严格配色：5h 正常态翡翠绿，7d/周 正常态晴空蓝；触发警戒/告急时自动切换琥珀/珊瑚红
        var primaryIsWeekly = QuotaVisualHelper.IsWeeklyMetric(primary);
        var secondaryIsWeekly = QuotaVisualHelper.IsWeeklyMetric(secondary);
        var primaryPalette = QuotaVisualHelper.GetPalette(primaryHealth, status, isLight, isSecondaryAccent: primaryIsWeekly);
        var secondaryPalette = QuotaVisualHelper.GetPalette(secondaryHealth, status, isLight, isSecondaryAccent: secondaryIsWeekly || (!primaryIsWeekly && secondary is not null));

        var countdownColumn = ResolveCountdownColumn(
            primary,
            secondary,
            primaryPalette,
            secondaryPalette,
            showCountdown);

        var badgeHealth = showDualVisual
            ? QuotaVisualHelper.CombineWorstHealth(primaryHealth, secondaryHealth)
            : primaryHealth;
        var badgeUseBlue = !showDualVisual && primaryIsWeekly;
        var badgeContainerPalette = QuotaVisualHelper.GetPalette(badgeHealth, status, isLight, isSecondaryAccent: badgeUseBlue);

        var iconGeometry = QuotaVisualHelper.GetProviderIconGeometry(snapshot?.ProviderId, _lastFallbackTag);
        var iconBrush = QuotaVisualHelper.GetIconBrush(isLight);
        var cachedDotBrush = QuotaVisualHelper.GetCachedDot(isLight);
        var secondaryTrackBrush = QuotaVisualHelper.GetSecondaryTrack(isLight);

        RootTrigger.Padding = compact ? new Thickness(4, 1.5) : new Thickness(5, 2);

        // 切换 5 种视觉样式面板
        RingPanel.IsVisible = style == QuotaDisplayStyle.Ring;
        PillPanel.IsVisible = style == QuotaDisplayStyle.Pill;
        BadgePanel.IsVisible = style == QuotaDisplayStyle.Badge;
        StackStyleHost.IsVisible = style == QuotaDisplayStyle.Stack;
        MinimalPanel.IsVisible = style == QuotaDisplayStyle.Minimal;

        switch (style)
        {
            case QuotaDisplayStyle.Ring:
            {
                var weeklyFirst = showDualVisual && !primaryIsWeekly && secondaryIsWeekly;
                var upperPalette = weeklyFirst ? secondaryPalette : primaryPalette;
                var lowerPalette = weeklyFirst ? primaryPalette : secondaryPalette;

                var ringCountdown = countdownColumn;
                if (showDualVisual)
                {
                    var upperMetric = weeklyFirst ? secondary : primary;
                    var lowerMetric = weeklyFirst ? primary : secondary;
                    ringCountdown = showCountdown
                        ? new CountdownColumnState(upperMetric?.FormatCountdown(), upperPalette.Accent,
                            lowerMetric?.FormatCountdown(), lowerPalette.Accent)
                        : default;
                }

                UpdateRingStyle(
                    weeklyFirst ? secondaryPercent : primaryPercent,
                    weeklyFirst ? primaryPercent : secondaryPercent,
                    ringCountdown, iconGeometry, iconBrush,
                    upperPalette, lowerPalette, secondaryTrackBrush, cachedDotBrush,
                    isLight, isCached, isUnavailable, compact,
                    showLabel, showDualVisual);
                break;
            }

            case QuotaDisplayStyle.Pill:
                UpdatePillStyle(
                    primaryPercent, secondaryPercent, countdownColumn, iconGeometry, iconBrush,
                    primaryPalette, secondaryPalette, secondaryTrackBrush, cachedDotBrush,
                    isLight, isCached, compact,
                    showLabel, showDualVisual, showSecondaryText);
                break;

            case QuotaDisplayStyle.Badge:
                UpdateBadgeStyle(
                    primaryPercent, secondaryPercent, countdownColumn, iconGeometry, iconBrush,
                    primaryPalette, secondaryPalette, badgeContainerPalette, cachedDotBrush,
                    isLight, isCached, compact,
                    showLabel, showDualVisual, showSecondaryText);
                break;

            case QuotaDisplayStyle.Stack:
                UpdateStackStyle(
                    primaryPercent, secondaryPercent, countdownColumn, iconGeometry, iconBrush,
                    primaryPalette, secondaryPalette, secondaryTrackBrush, cachedDotBrush,
                    isLight, isCached, compact,
                    showLabel, showDualVisual, showSecondaryText);
                break;

            case QuotaDisplayStyle.Minimal:
                UpdateMinimalStyle(
                    primaryPercent, secondaryPercent, countdownColumn, iconGeometry, iconBrush,
                    primaryPalette, secondaryPalette, cachedDotBrush,
                    isLight, isCached, compact,
                    showLabel, showDualVisual, showSecondaryText);
                break;
        }

        SyncDetailCards();
    }

    private static CountdownColumnState ResolveCountdownColumn(
        QuotaMetric? primary,
        QuotaMetric? secondary,
        QuotaSemanticPalette primaryPalette,
        QuotaSemanticPalette secondaryPalette,
        bool showCountdown)
    {
        if (!showCountdown)
            return default;

        var primaryIs5h = QuotaVisualHelper.IsFiveHourMetric(primary);
        var secondaryIs5h = QuotaVisualHelper.IsFiveHourMetric(secondary);
        var primaryIs7d = QuotaVisualHelper.IsWeeklyMetric(primary);
        var secondaryIs7d = QuotaVisualHelper.IsWeeklyMetric(secondary);

        if (primaryIs5h || secondaryIs5h || primaryIs7d || secondaryIs7d)
        {
            // 上行固定为 5h 刷新时间，下行固定为 7d 刷新时间，各自呼应所属窗口语义色
            string? topText = null;
            IBrush? topBrush = null;
            if (primaryIs5h)
            {
                topText = primary?.FormatCountdown();
                topBrush = primaryPalette.Accent;
            }
            else if (secondaryIs5h)
            {
                topText = secondary?.FormatCountdown();
                topBrush = secondaryPalette.Accent;
            }

            string? bottomText = null;
            IBrush? bottomBrush = null;
            if (primaryIs7d)
            {
                bottomText = primary?.FormatCountdown();
                bottomBrush = primaryPalette.Accent;
            }
            else if (secondaryIs7d)
            {
                bottomText = secondary?.FormatCountdown();
                bottomBrush = secondaryPalette.Accent;
            }

            return new CountdownColumnState(topText, topBrush, bottomText, bottomBrush);
        }

        // 无周期标识的降级兜底：上行主指标，下行次指标
        return new CountdownColumnState(
            primary?.FormatCountdown(),
            primaryPalette.Accent,
            secondary?.FormatCountdown(),
            secondaryPalette.Accent);
    }

    private static void ApplyCountdownColumn(
        StackPanel column,
        TextBlock topBlock,
        TextBlock bottomBlock,
        CountdownColumnState state,
        bool compact,
        bool isLight)
    {
        column.IsVisible = state.IsVisible;
        if (!state.IsVisible)
        {
            topBlock.IsVisible = false;
            bottomBlock.IsVisible = false;
            return;
        }

        var fontSize = compact ? 9d : 9.5d;
        var lineHeight = compact ? 10.5d : 11d;
        var opacity = isLight ? 0.86d : 0.82d;

        topBlock.IsVisible = state.HasTop;
        if (state.HasTop)
        {
            topBlock.Text = state.TopText;
            topBlock.FontSize = fontSize;
            topBlock.LineHeight = lineHeight;
            topBlock.Opacity = opacity;
            if (state.TopBrush is not null)
                topBlock.Foreground = state.TopBrush;
        }

        bottomBlock.IsVisible = state.HasBottom;
        if (state.HasBottom)
        {
            bottomBlock.Text = state.BottomText;
            bottomBlock.FontSize = fontSize;
            bottomBlock.LineHeight = lineHeight;
            bottomBlock.Opacity = opacity;
            if (state.BottomBrush is not null)
                bottomBlock.Foreground = state.BottomBrush;
        }
    }

    private void UpdateRingStyle(
        double? primaryPercent,
        double? secondaryPercent,
        CountdownColumnState countdownColumn,
        Geometry iconGeometry,
        IBrush iconBrush,
        QuotaSemanticPalette primaryPalette,
        QuotaSemanticPalette secondaryPalette,
        IBrush secondaryTrackBrush,
        IBrush cachedDotBrush,
        bool isLight,
        bool isCached,
        bool isUnavailable,
        bool compact,
        bool showIcon,
        bool showSecondaryText)
    {
        var ringSize = compact ? 22d : 24d;
        var stroke = compact ? 2.2d : 2.4d;
        RingVisualHost.Width = ringSize;
        RingVisualHost.Height = ringSize;
        RingControl.Width = ringSize;
        RingControl.Height = ringSize;

        RingControl.StrokeThickness = stroke;
        RingControl.Progress = primaryPercent ?? 0d;
        RingControl.TrackBrush = primaryPalette.Track;
        RingControl.AccentBrush = primaryPalette.Accent;
        RingControl.IsIndeterminate = isUnavailable && !primaryPercent.HasValue;

        RingControl.HasSecondaryRing = showSecondaryText;
        RingControl.SecondaryProgress = secondaryPercent ?? 0d;
        RingControl.SecondaryTrackBrush = secondaryTrackBrush;
        RingControl.SecondaryAccentBrush = secondaryPalette.Accent;

        var dotSize = compact ? 4.2d : 4.7d;
        var radius = (ringSize - stroke) / 2d;
        var dotOffset = (ringSize - dotSize) / 2d;
        const double gapAngle = 24d * Math.PI / 180d;
        RingCachedDot.Width = dotSize;
        RingCachedDot.Height = dotSize;
        Canvas.SetLeft(RingCachedDot, dotOffset + radius * Math.Cos(gapAngle));
        Canvas.SetTop(RingCachedDot, dotOffset + radius * Math.Sin(gapAngle));
        RingCachedDot.IsVisible = isCached;
        RingCachedDot.Fill = cachedDotBrush;
        RingCachedDot.Stroke = isLight ? LightCachedStroke : DarkCachedStroke;

        RingPanel.Spacing = compact ? 4.5d : 5.5d;

        var iconSize = compact ? 10.5d : 11.5d;
        RingProviderIcon.Width = iconSize;
        RingProviderIcon.Height = iconSize;
        RingProviderIcon.IsVisible = showIcon;
        RingProviderIcon.Data = iconGeometry;
        RingProviderIcon.Fill = iconBrush;

        RingPercentGroup.Height = ringSize;
        RingPrimaryText.VerticalAlignment = showSecondaryText ? VerticalAlignment.Top : VerticalAlignment.Center;
        RingPrimaryText.Margin = showSecondaryText ? new Thickness(0, 0.5, 0, 0) : default;
        RingPercentSlash.IsVisible = showSecondaryText;
        RingPercentSlash.Stroke = isLight ? LightRingSlash : DarkRingSlash;
        RingSecondaryText.IsVisible = showSecondaryText;

        SetPercentRuns(
            RingPrimaryNumberRun,
            RingPrimaryPercentRun,
            primaryPercent,
            numberSize: showSecondaryText ? (compact ? 12d : 13d) : (compact ? 13.5d : 14d),
            percentSize: showSecondaryText ? (compact ? 8.5d : 9d) : (compact ? 10d : 10.5d),
            primaryPalette);

        SetPercentRuns(
            RingSecondaryNumberRun,
            RingSecondaryPercentRun,
            secondaryPercent,
            numberSize: compact ? 11d : 12d,
            percentSize: compact ? 8d : 8.5d,
            secondaryPalette);

        if (showSecondaryText && countdownColumn.HasTop != countdownColumn.HasBottom)
            RingCountdownColumn.VerticalAlignment = countdownColumn.HasTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        else
            RingCountdownColumn.VerticalAlignment = VerticalAlignment.Center;

        ApplyCountdownColumn(RingCountdownColumn, RingCountdownTopText, RingCountdownBottomText, countdownColumn, compact, isLight);
    }

    private void UpdatePillStyle(
        double? primaryPercent,
        double? secondaryPercent,
        CountdownColumnState countdownColumn,
        Geometry iconGeometry,
        IBrush iconBrush,
        QuotaSemanticPalette primaryPalette,
        QuotaSemanticPalette secondaryPalette,
        IBrush secondaryTrackBrush,
        IBrush cachedDotBrush,
        bool isLight,
        bool isCached,
        bool compact,
        bool showIcon,
        bool showDualVisual,
        bool showSecondaryText)
    {
        PillPanel.Padding = compact ? new Thickness(6, 2) : new Thickness(8, 3);
        PillPanel.Background = QuotaVisualHelper.GetPillSurface(isLight);
        PillPanel.BorderBrush = QuotaVisualHelper.GetPillBorder(isLight);
        PillContentStack.Spacing = compact ? 4.5d : 5.5d;

        PillCachedDot.IsVisible = isCached;
        PillCachedDot.Fill = cachedDotBrush;

        PillProviderIcon.IsVisible = showIcon;
        PillProviderIcon.Data = iconGeometry;
        PillProviderIcon.Fill = iconBrush;

        var barWidth = compact ? 24d : 34d;
        PillBarsStack.Spacing = compact ? 1.5d : 2d;

        PillPrimaryBar.Width = barWidth;
        PillPrimaryBar.Height = showDualVisual
            ? (compact ? 3.5d : 4d)
            : (compact ? 5d : 6d);
        PillPrimaryBar.Progress = primaryPercent ?? 0d;
        PillPrimaryBar.TrackBrush = primaryPalette.Track;
        PillPrimaryBar.FillBrush = primaryPalette.Accent;

        PillSecondaryBar.IsVisible = showDualVisual;
        PillSecondaryBar.Width = barWidth;
        PillSecondaryBar.Height = compact ? 2d : 2.5d;
        PillSecondaryBar.Progress = secondaryPercent ?? 0d;
        PillSecondaryBar.TrackBrush = secondaryTrackBrush;
        PillSecondaryBar.FillBrush = secondaryPalette.Accent;

        SetPercentRuns(
            PillPrimaryNumberRun,
            PillPrimaryPercentRun,
            primaryPercent,
            numberSize: compact ? 12.5d : 13d,
            percentSize: 9.5d,
            primaryPalette);

        PillSecondaryGroup.IsVisible = showSecondaryText;
        SetPercentRuns(
            PillSecondaryNumberRun,
            PillSecondaryPercentRun,
            secondaryPercent,
            numberSize: 11.5d,
            percentSize: 9d,
            secondaryPalette);

        ApplyCountdownColumn(PillCountdownColumn, PillCountdownTopText, PillCountdownBottomText, countdownColumn, compact, isLight);
    }

    private void UpdateBadgeStyle(
        double? primaryPercent,
        double? secondaryPercent,
        CountdownColumnState countdownColumn,
        Geometry iconGeometry,
        IBrush iconBrush,
        QuotaSemanticPalette primaryPalette,
        QuotaSemanticPalette secondaryPalette,
        QuotaSemanticPalette containerPalette,
        IBrush cachedDotBrush,
        bool isLight,
        bool isCached,
        bool compact,
        bool showIcon,
        bool showDualVisual,
        bool showSecondaryText)
    {
        BadgePanel.Padding = compact ? new Thickness(6, 2) : new Thickness(7.5, 2.5);
        BadgePanel.Background = containerPalette.BadgeFill;
        BadgePanel.BorderBrush = containerPalette.BadgeBorder;
        BadgeContentStack.Spacing = compact ? 4.5d : 5d;

        BadgePrimaryDot.Fill = isCached && !showDualVisual ? cachedDotBrush : primaryPalette.Accent;
        BadgeSecondaryDot.IsVisible = showDualVisual;
        BadgeSecondaryDot.Fill = secondaryPalette.Accent;

        BadgeProviderIcon.IsVisible = showIcon;
        BadgeProviderIcon.Data = iconGeometry;
        BadgeProviderIcon.Fill = iconBrush;

        SetPercentRuns(
            BadgePrimaryNumberRun,
            BadgePrimaryPercentRun,
            primaryPercent,
            numberSize: compact ? 12.5d : 13d,
            percentSize: 9.5d,
            primaryPalette);

        BadgeSecondaryGroup.IsVisible = showSecondaryText;
        SetPercentRuns(
            BadgeSecondaryNumberRun,
            BadgeSecondaryPercentRun,
            secondaryPercent,
            numberSize: 11.5d,
            percentSize: 9d,
            secondaryPalette);

        ApplyCountdownColumn(BadgeCountdownColumn, BadgeCountdownTopText, BadgeCountdownBottomText, countdownColumn, compact, isLight);
    }

    private void UpdateStackStyle(
        double? primaryPercent,
        double? secondaryPercent,
        CountdownColumnState countdownColumn,
        Geometry iconGeometry,
        IBrush iconBrush,
        QuotaSemanticPalette primaryPalette,
        QuotaSemanticPalette secondaryPalette,
        IBrush secondaryTrackBrush,
        IBrush cachedDotBrush,
        bool isLight,
        bool isCached,
        bool compact,
        bool showIcon,
        bool showDualVisual,
        bool showSecondaryText)
    {
        StackStyleHost.Spacing = compact ? 4.5d : 5.5d;
        StackPanelRoot.MinWidth = compact ? 52d : 68d;
        StackCachedDot.IsVisible = isCached;
        StackCachedDot.Fill = cachedDotBrush;

        StackProviderIcon.IsVisible = showIcon;
        StackProviderIcon.Data = iconGeometry;
        StackProviderIcon.Fill = iconBrush;

        SetPercentRuns(
            StackPrimaryNumberRun,
            StackPrimaryPercentRun,
            primaryPercent,
            numberSize: compact ? 11.5d : 12d,
            percentSize: compact ? 8.5d : 9d,
            primaryPalette);

        StackPrimaryBar.Progress = primaryPercent ?? 0d;
        StackPrimaryBar.TrackBrush = primaryPalette.Track;
        StackPrimaryBar.FillBrush = primaryPalette.Accent;

        StackSecondaryBar.IsVisible = showDualVisual;
        StackSecondaryBar.Progress = secondaryPercent ?? 0d;
        StackSecondaryBar.TrackBrush = secondaryTrackBrush;
        StackSecondaryBar.FillBrush = secondaryPalette.Accent;

        StackSecondaryText.IsVisible = showSecondaryText;
        SetPercentRuns(
            StackSecondaryNumberRun,
            StackSecondaryPercentRun,
            secondaryPercent,
            numberSize: 10d,
            percentSize: 8d,
            secondaryPalette);

        ApplyCountdownColumn(StackCountdownColumn, StackCountdownTopText, StackCountdownBottomText, countdownColumn, compact, isLight);
    }

    private void UpdateMinimalStyle(
        double? primaryPercent,
        double? secondaryPercent,
        CountdownColumnState countdownColumn,
        Geometry iconGeometry,
        IBrush iconBrush,
        QuotaSemanticPalette primaryPalette,
        QuotaSemanticPalette secondaryPalette,
        IBrush cachedDotBrush,
        bool isLight,
        bool isCached,
        bool compact,
        bool showIcon,
        bool showDualVisual,
        bool showSecondaryText)
    {
        MinimalPanel.Spacing = compact ? 4d : 5d;
        MinimalPrimaryDot.Fill = isCached && !showDualVisual ? cachedDotBrush : primaryPalette.Accent;
        MinimalSecondaryDot.IsVisible = showDualVisual;
        MinimalSecondaryDot.Fill = secondaryPalette.Accent;

        MinimalProviderIcon.IsVisible = showIcon;
        MinimalProviderIcon.Data = iconGeometry;
        MinimalProviderIcon.Fill = iconBrush;

        SetPercentRuns(
            MinimalPrimaryNumberRun,
            MinimalPrimaryPercentRun,
            primaryPercent,
            numberSize: compact ? 13.5d : 14d,
            percentSize: compact ? 10d : 10.5d,
            primaryPalette);

        MinimalSecondaryGroup.IsVisible = showSecondaryText;
        SetPercentRuns(
            MinimalSecondaryNumberRun,
            MinimalSecondaryPercentRun,
            secondaryPercent,
            numberSize: 12.5d,
            percentSize: 9.5d,
            secondaryPalette);

        ApplyCountdownColumn(MinimalCountdownColumn, MinimalCountdownTopText, MinimalCountdownBottomText, countdownColumn, compact, isLight);
    }

    private static void SetPercentRuns(
        Run numberRun,
        Run percentRun,
        double? percent,
        double numberSize,
        double percentSize,
        QuotaSemanticPalette palette)
    {
        numberRun.FontSize = numberSize;
        numberRun.Foreground = palette.Accent;

        if (percent is { } v)
        {
            numberRun.Text = $"{Math.Round(v):0}";
            percentRun.Text = "%";
            percentRun.FontSize = percentSize;
            percentRun.Foreground = palette.AccentSubtle;
        }
        else
        {
            numberRun.Text = "--";
            percentRun.Text = "";
        }
    }

    private void SyncDetailCards()
    {
        var mode = _lastComponentSettings?.PercentMode ?? PercentDisplayMode.Remaining;
        var warn = _lastPluginSettings?.WarningThresholdPercent ?? 40d;
        var crit = _lastPluginSettings?.CriticalThresholdPercent ?? 20d;
        _tooltipDetailCard.Update(_lastSnapshot, mode, warn, crit, _lastFallbackName);
        FlyoutDetailCard.Update(_lastSnapshot, mode, warn, crit, _lastFallbackName);
    }

    private void ApplyTabularFigures()
    {
        var tnum = QuotaVisualHelper.CreateTabularFigures();
        RingPrimaryText.FontFeatures = tnum;
        RingSecondaryText.FontFeatures = tnum;
        RingCountdownTopText.FontFeatures = tnum;
        RingCountdownBottomText.FontFeatures = tnum;
        PillPrimaryText.FontFeatures = tnum;
        PillSecondaryText.FontFeatures = tnum;
        PillCountdownTopText.FontFeatures = tnum;
        PillCountdownBottomText.FontFeatures = tnum;
        BadgePrimaryText.FontFeatures = tnum;
        BadgeSecondaryText.FontFeatures = tnum;
        BadgeCountdownTopText.FontFeatures = tnum;
        BadgeCountdownBottomText.FontFeatures = tnum;
        StackPrimaryText.FontFeatures = tnum;
        StackSecondaryText.FontFeatures = tnum;
        StackCountdownTopText.FontFeatures = tnum;
        StackCountdownBottomText.FontFeatures = tnum;
        MinimalPrimaryText.FontFeatures = tnum;
        MinimalSecondaryText.FontFeatures = tnum;
        MinimalCountdownTopText.FontFeatures = tnum;
        MinimalCountdownBottomText.FontFeatures = tnum;
    }

    private void OnRootPointerEntered(object? sender, PointerEventArgs e)
    {
        // 悬停瞬间刷新倒计时与缓存时间戳
        var mode = _lastComponentSettings?.PercentMode ?? PercentDisplayMode.Remaining;
        var warn = _lastPluginSettings?.WarningThresholdPercent ?? 40d;
        var crit = _lastPluginSettings?.CriticalThresholdPercent ?? 20d;
        _tooltipDetailCard.Update(_lastSnapshot, mode, warn, crit, _lastFallbackName);
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(RootTrigger).Properties.IsLeftButtonPressed)
            return;

        var mode = _lastComponentSettings?.PercentMode ?? PercentDisplayMode.Remaining;
        var warn = _lastPluginSettings?.WarningThresholdPercent ?? 40d;
        var crit = _lastPluginSettings?.CriticalThresholdPercent ?? 20d;
        FlyoutDetailCard.Update(_lastSnapshot, mode, warn, crit, _lastFallbackName);
        FlyoutBase.ShowAttachedFlyout(RootTrigger);
        e.Handled = true;
    }
}
