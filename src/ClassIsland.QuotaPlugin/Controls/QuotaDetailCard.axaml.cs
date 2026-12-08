using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Controls;

public partial class QuotaDetailCard : UserControl
{
    private Func<Task>? _refreshHandler;
    private bool _isRefreshing;
    private QuotaSnapshot? _lastSnapshot;
    private PercentDisplayMode _lastMode = PercentDisplayMode.Remaining;
    private double _lastWarning = 40d;
    private double _lastCritical = 20d;
    private string _lastFallbackName = "AI 额度";
    private bool _hasUpdated;

    public QuotaDetailCard()
    {
        InitializeComponent();
        CreditsValueText.FontFeatures = QuotaVisualHelper.CreateTabularFigures();
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
    }

    public bool ShowRefreshButton
    {
        get => RefreshButton.IsVisible;
        set => RefreshButton.IsVisible = value;
    }

    public void SetRefreshHandler(Func<Task>? handler)
    {
        _refreshHandler = handler;
    }

    public void Update(
        QuotaSnapshot? snapshot,
        PercentDisplayMode percentMode,
        double warningThreshold,
        double criticalThreshold,
        string fallbackName)
    {
        _lastSnapshot = snapshot;
        _lastMode = percentMode;
        _lastWarning = warningThreshold;
        _lastCritical = criticalThreshold;
        _lastFallbackName = fallbackName;
        _hasUpdated = true;

        var isLight = QuotaVisualHelper.IsLightTheme(this);
        var title = string.IsNullOrWhiteSpace(snapshot?.DisplayName) ? fallbackName : snapshot!.DisplayName;
        ProviderTitleText.Text = title;

        // Plan badge
        var hasPlan = !string.IsNullOrWhiteSpace(snapshot?.PlanName);
        PlanBadge.IsVisible = hasPlan;
        PlanBadgeText.Text = hasPlan ? FormatPlanName(snapshot!.PlanName!) : "";

        // Source status capsule
        var (sourceDotBrush, sourceLabel) = QuotaVisualHelper.GetSourceStatusBadge(snapshot, isLight);
        SourceDot.Fill = sourceDotBrush;
        SourceLabelText.Text = sourceLabel;

        // Metrics list
        MetricsPanel.Children.Clear();
        var metrics = QuotaVisualHelper.GetDisplayMetrics(snapshot);
        var modeSuffix = QuotaVisualHelper.FormatModeSuffix(percentMode);
        var overallHealth = QuotaHealthLevel.Unknown;
        var allWeekly = metrics.Count > 0 && metrics.All(QuotaVisualHelper.IsWeeklyMetric);

        if (metrics.Count > 0)
        {
            MetricsPanel.IsVisible = true;
            EmptyStatePanel.IsVisible = false;

            foreach (var metric in metrics)
            {
                var health = metric.GetHealthLevel(warningThreshold, criticalThreshold);
                overallHealth = QuotaVisualHelper.CombineWorstHealth(overallHealth, health);
                var isWeekly = QuotaVisualHelper.IsWeeklyMetric(metric);
                MetricsPanel.Children.Add(BuildMetricRow(metric, percentMode, modeSuffix, health, snapshot!, isLight, isWeekly));
            }
        }
        else
        {
            MetricsPanel.IsVisible = false;
            EmptyStatePanel.IsVisible = true;
            EmptyStateText.Text = snapshot switch
            {
                null => "正在等待首次采集额度数据…",
                { Status: QuotaFetchStatus.Loading } => "正在获取最新额度信息…",
                { ErrorMessage: { Length: > 0 } err } => err,
                { Status: QuotaFetchStatus.Unavailable } => "当前数据源不可用，请检查配置或登录后重试。",
                _ => "暂无可显示的额度窗口。"
            };
        }

        var accentPalette = QuotaVisualHelper.GetPalette(overallHealth, snapshot?.Status ?? QuotaFetchStatus.Idle, isLight, isSecondaryAccent: allWeekly);
        ProviderIcon.Data = QuotaVisualHelper.GetProviderIconGeometry(snapshot?.ProviderId, fallbackName);
        ProviderIcon.Fill = accentPalette.Accent;
        ProviderIconBadge.Background = accentPalette.BadgeFill;
        ProviderIconBadge.BorderBrush = accentPalette.BadgeBorder;

        // Credits
        var hasCredits = !string.IsNullOrWhiteSpace(snapshot?.CreditsSummary);
        CreditsRow.IsVisible = hasCredits;
        CreditsValueText.Text = hasCredits ? snapshot!.CreditsSummary! : "";

        // Timestamp
        TimestampText.Text = QuotaVisualHelper.FormatTimestamp(snapshot);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        if (_hasUpdated)
            Update(_lastSnapshot, _lastMode, _lastWarning, _lastCritical, _lastFallbackName);
    }

    private static Control BuildMetricRow(
        QuotaMetric metric,
        PercentDisplayMode mode,
        string modeSuffix,
        QuotaHealthLevel health,
        QuotaSnapshot snapshot,
        bool isLight,
        bool isSecondaryAccent)
    {
        var palette = QuotaVisualHelper.GetPalette(health, snapshot.Status, isLight, isSecondaryAccent);
        var displayPercent = metric.GetDisplayPercent(mode);
        var now = DateTimeOffset.UtcNow;
        var countdown = metric.FormatCountdown(now) is { Length: > 0 } remaining ? $"{remaining} 后重置" : null;
        if (metric.ResetsAt is { } reset && reset <= now)
        {
            if (snapshot.Status == QuotaFetchStatus.Cached)
                countdown = "已过重置时间（缓存）";
            else if (snapshot.SourceLabel == "本地日志")
                countdown = "已过重置时间（本地日志）";
        }

        var container = new StackPanel { Spacing = 4 };

        var headerGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
            ColumnSpacing = 8
        };

        var labelText = new TextBlock
        {
            Text = FormatMetricTitle(metric),
            FontSize = 12,
            FontWeight = FontWeight.Medium,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var valueStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center
        };

        var percentBlock = new TextBlock
        {
            FontFeatures = QuotaVisualHelper.CreateTabularFigures(),
            VerticalAlignment = VerticalAlignment.Center
        };
        if (displayPercent is { } v)
        {
            percentBlock.Inlines?.Add(new Run($"{Math.Round(v):0}")
            {
                FontSize = 13,
                FontWeight = FontWeight.Bold,
                Foreground = palette.Accent
            });
            percentBlock.Inlines?.Add(new Run("%")
            {
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Foreground = palette.AccentSubtle
            });
        }
        else
        {
            percentBlock.Inlines?.Add(new Run("--")
            {
                FontSize = 13,
                FontWeight = FontWeight.Bold,
                Foreground = palette.Accent
            });
        }
        valueStack.Children.Add(percentBlock);

        if (displayPercent.HasValue)
        {
            valueStack.Children.Add(new TextBlock
            {
                Text = modeSuffix,
                FontSize = 10,
                Opacity = 0.58,
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        Grid.SetColumn(valueStack, 1);
        headerGrid.Children.Add(labelText);
        headerGrid.Children.Add(valueStack);
        container.Children.Add(headerGrid);

        var bar = new BarProgressControl
        {
            Height = 5,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Progress = displayPercent ?? 0d,
            TrackBrush = palette.Track,
            FillBrush = palette.Accent
        };
        container.Children.Add(bar);

        if (!string.IsNullOrWhiteSpace(countdown))
        {
            container.Children.Add(new TextBlock
            {
                Text = countdown,
                FontSize = 10.5,
                Opacity = 0.56,
                HorizontalAlignment = HorizontalAlignment.Right,
                FontFeatures = QuotaVisualHelper.CreateTabularFigures()
            });
        }

        return container;
    }

    private static string FormatMetricTitle(QuotaMetric metric)
    {
        if (string.Equals(metric.Label, "5h", StringComparison.OrdinalIgnoreCase))
            return "5 小时窗口";
        if (string.Equals(metric.Label, "7d", StringComparison.OrdinalIgnoreCase))
            return "7 天窗口";
        return string.IsNullOrWhiteSpace(metric.Label) ? metric.ShortLabel : metric.Label;
    }

    private static string FormatPlanName(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0) return trimmed;
        return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
    }

    private async void OnRefreshButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_isRefreshing || _refreshHandler is null)
            return;

        _isRefreshing = true;
        RefreshButton.IsEnabled = false;
        RefreshButton.Content = "刷新中…";

        try
        {
            await _refreshHandler();
        }
        catch
        {
            // Coordinator isolates fetch exceptions; prevent unhandled async void crash.
        }
        finally
        {
            _isRefreshing = false;
            RefreshButton.IsEnabled = true;
            RefreshButton.Content = "立即刷新";
        }
    }
}
