using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using ClassIsland.QuotaPlugin.Models;

namespace ClassIsland.QuotaPlugin.Controls;

internal readonly record struct QuotaSemanticPalette(
    IBrush Accent,
    IBrush AccentSubtle,
    IBrush BadgeFill,
    IBrush BadgeBorder,
    IBrush Track);

internal static class QuotaVisualHelper
{
    // ---- 深色主题调色板（兼容默认调用） ----
    public static readonly IBrush NormalAccent = new SolidColorBrush(Color.Parse("#34D399"));
    public static readonly IBrush NormalAccentSubtle = WithOpacityBrush(Color.Parse("#34D399"), 0.78);
    public static readonly IBrush NormalBadgeFill = new SolidColorBrush(Color.FromArgb(46, 52, 211, 153));
    public static readonly IBrush NormalBadgeBorder = new SolidColorBrush(Color.FromArgb(120, 52, 211, 153));

    public static readonly IBrush SecondaryNormalAccent = new SolidColorBrush(Color.Parse("#38BDF8"));
    public static readonly IBrush SecondaryNormalAccentSubtle = WithOpacityBrush(Color.Parse("#38BDF8"), 0.78);
    public static readonly IBrush SecondaryNormalBadgeFill = new SolidColorBrush(Color.FromArgb(46, 56, 189, 248));
    public static readonly IBrush SecondaryNormalBadgeBorder = new SolidColorBrush(Color.FromArgb(120, 56, 189, 248));

    public static readonly IBrush WarningAccent = new SolidColorBrush(Color.Parse("#FBBF24"));
    public static readonly IBrush WarningAccentSubtle = WithOpacityBrush(Color.Parse("#FBBF24"), 0.78);
    public static readonly IBrush WarningBadgeFill = new SolidColorBrush(Color.FromArgb(48, 251, 191, 36));
    public static readonly IBrush WarningBadgeBorder = new SolidColorBrush(Color.FromArgb(125, 251, 191, 36));

    public static readonly IBrush CriticalAccent = new SolidColorBrush(Color.Parse("#F87171"));
    public static readonly IBrush CriticalAccentSubtle = WithOpacityBrush(Color.Parse("#F87171"), 0.78);
    public static readonly IBrush CriticalBadgeFill = new SolidColorBrush(Color.FromArgb(52, 248, 113, 113));
    public static readonly IBrush CriticalBadgeBorder = new SolidColorBrush(Color.FromArgb(130, 248, 113, 113));

    public static readonly IBrush CachedAccent = new SolidColorBrush(Color.Parse("#818CF8"));
    public static readonly IBrush CachedAccentSubtle = WithOpacityBrush(Color.Parse("#818CF8"), 0.78);
    public static readonly IBrush CachedDot = new SolidColorBrush(Color.Parse("#FBBF24"));
    public static readonly IBrush CachedBadgeFill = new SolidColorBrush(Color.FromArgb(46, 129, 140, 248));
    public static readonly IBrush CachedBadgeBorder = new SolidColorBrush(Color.FromArgb(115, 129, 140, 248));

    public static readonly IBrush MutedAccent = new SolidColorBrush(Color.Parse("#94A3B8"));
    public static readonly IBrush MutedAccentSubtle = WithOpacityBrush(Color.Parse("#94A3B8"), 0.78);
    public static readonly IBrush MutedBadgeFill = new SolidColorBrush(Color.FromArgb(36, 148, 163, 184));
    public static readonly IBrush MutedBadgeBorder = new SolidColorBrush(Color.FromArgb(85, 148, 163, 184));

    public static readonly IBrush DarkTrack = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
    public static readonly IBrush DarkSecondaryTrack = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
    public static readonly IBrush DarkPillSurface = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
    public static readonly IBrush DarkPillBorder = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));

    // ---- 浅色主题高对比调色板（适配毛玻璃浅灰顶栏） ----
    public static readonly IBrush LightNormalAccent = new SolidColorBrush(Color.Parse("#059669"));
    public static readonly IBrush LightNormalAccentSubtle = WithOpacityBrush(Color.Parse("#059669"), 0.78);
    public static readonly IBrush LightNormalBadgeFill = new SolidColorBrush(Color.FromArgb(34, 5, 150, 105));
    public static readonly IBrush LightNormalBadgeBorder = new SolidColorBrush(Color.FromArgb(110, 5, 150, 105));

    public static readonly IBrush LightSecondaryNormalAccent = new SolidColorBrush(Color.Parse("#0284C7"));
    public static readonly IBrush LightSecondaryNormalAccentSubtle = WithOpacityBrush(Color.Parse("#0284C7"), 0.78);
    public static readonly IBrush LightSecondaryNormalBadgeFill = new SolidColorBrush(Color.FromArgb(34, 2, 132, 199));
    public static readonly IBrush LightSecondaryNormalBadgeBorder = new SolidColorBrush(Color.FromArgb(105, 2, 132, 199));

    public static readonly IBrush LightWarningAccent = new SolidColorBrush(Color.Parse("#D97706"));
    public static readonly IBrush LightWarningAccentSubtle = WithOpacityBrush(Color.Parse("#D97706"), 0.78);
    public static readonly IBrush LightWarningBadgeFill = new SolidColorBrush(Color.FromArgb(38, 217, 119, 6));
    public static readonly IBrush LightWarningBadgeBorder = new SolidColorBrush(Color.FromArgb(115, 217, 119, 6));

    public static readonly IBrush LightCriticalAccent = new SolidColorBrush(Color.Parse("#DC2626"));
    public static readonly IBrush LightCriticalAccentSubtle = WithOpacityBrush(Color.Parse("#DC2626"), 0.78);
    public static readonly IBrush LightCriticalBadgeFill = new SolidColorBrush(Color.FromArgb(40, 220, 38, 38));
    public static readonly IBrush LightCriticalBadgeBorder = new SolidColorBrush(Color.FromArgb(120, 220, 38, 38));

    public static readonly IBrush LightCachedAccent = new SolidColorBrush(Color.Parse("#4F46E5"));
    public static readonly IBrush LightCachedAccentSubtle = WithOpacityBrush(Color.Parse("#4F46E5"), 0.78);
    public static readonly IBrush LightCachedDot = new SolidColorBrush(Color.Parse("#D97706"));
    public static readonly IBrush LightCachedBadgeFill = new SolidColorBrush(Color.FromArgb(34, 79, 70, 229));
    public static readonly IBrush LightCachedBadgeBorder = new SolidColorBrush(Color.FromArgb(105, 79, 70, 229));

    public static readonly IBrush LightMutedAccent = new SolidColorBrush(Color.Parse("#64748B"));
    public static readonly IBrush LightMutedAccentSubtle = WithOpacityBrush(Color.Parse("#64748B"), 0.78);
    public static readonly IBrush LightMutedBadgeFill = new SolidColorBrush(Color.FromArgb(28, 100, 116, 139));
    public static readonly IBrush LightMutedBadgeBorder = new SolidColorBrush(Color.FromArgb(80, 100, 116, 139));

    public static readonly IBrush LightTrack = new SolidColorBrush(Color.FromArgb(48, 15, 23, 42));
    public static readonly IBrush LightSecondaryTrack = new SolidColorBrush(Color.FromArgb(36, 15, 23, 42));
    public static readonly IBrush LightPillSurface = new SolidColorBrush(Color.FromArgb(20, 15, 23, 42));
    public static readonly IBrush LightPillBorder = new SolidColorBrush(Color.FromArgb(38, 15, 23, 42));

    public static readonly IBrush LightIconBrush = new SolidColorBrush(Color.Parse("#334155"));
    public static readonly IBrush DarkIconBrush = new SolidColorBrush(Color.Parse("#E2E8F0"));

    // ---- 官方标准单色品牌矢量图标（24×24 坐标系，EvenOdd 渲染，与官方品牌标识一致） ----
    // Codex：正统 OpenAI / ChatGPT 六瓣交织几何花结
    private const string CodexIconPathData =
        "F0 M9.205 8.658v-2.26c0-0.19 0.072-0.333 0.238-0.428l4.543-2.616c0.619-0.357 1.356-0.523 2.117-0.523 2.854 0 4.662 2.212 4.662 4.566 0 0.167 0 0.357-0.024 0.547l-4.71-2.759a 0.797 0.797 0 0 0 -0.856 0l-5.97 3.473zm10.609 8.8V12.06c0-0.333-0.143-0.57-0.429-0.737l-5.97-3.473 1.95-1.118a 0.433 0.433 0 0 1 0.476 0l4.543 2.617c1.309 0.76 2.189 2.378 2.189 3.948 0 1.808-1.07 3.473-2.76 4.163zM7.802 12.703l-1.95-1.142c-0.167-0.095-0.239-0.238-0.239-0.428V5.899c0-2.545 1.95-4.472 4.591-4.472 1 0 1.927 0.333 2.712 0.928L8.23 5.067c-0.285 0.166-0.428 0.404-0.428 0.737v6.898zM12 15.128l-2.795-1.57v-3.33L12 8.658l2.795 1.57v3.33L12 15.128zm1.796 7.23c-1 0-1.927-0.332-2.712-0.927l4.686-2.712c0.285-0.166 0.428-0.404 0.428-0.737v-6.898l1.974 1.142c0.167 0.095 0.238 0.238 0.238 0.428v5.233c0 2.545-1.974 4.472-4.614 4.472zm-5.637-5.303l-4.544-2.617c-1.308-0.761-2.188-2.378-2.188-3.948A 4.482 4.482 0 0 1 4.21 6.327v5.423c0 0.333 0.143 0.571 0.428 0.738l5.947 3.449-1.95 1.118a 0.432 0.432 0 0 1 -0.476 0zm-0.262 3.9c-2.688 0-4.662-2.021-4.662-4.519 0-0.19 0.024-0.38 0.047-0.57l4.686 2.71c0.286 0.167 0.571 0.167 0.856 0l5.97-3.448v2.26c0 0.19-0.07 0.333-0.237 0.428l-4.543 2.616c-0.619 0.357-1.356 0.523-2.117 0.523zm5.899 2.83a 5.947 5.947 0 0 0 5.827 -4.756C22.287 18.339 24 15.84 24 13.296c0-1.665-0.713-3.282-1.998-4.448 0.119-0.5 0.19-0.999 0.19-1.498 0-3.401-2.759-5.947-5.946-5.947-0.642 0-1.26 0.095-1.88 0.31A 5.962 5.962 0 0 0 10.205 0a 5.947 5.947 0 0 0 -5.827 4.757C1.713 5.447 0 7.945 0 10.49c0 1.666 0.713 3.283 1.998 4.448-0.119 0.5-0.19 1-0.19 1.499 0 3.401 2.759 5.946 5.946 5.946 0.642 0 1.26-0.095 1.88-0.309a 5.96 5.96 0 0 0 4.162 1.713z";

    // Antigravity：流线四角星芒 + 右上轨道微星
    private const string AntigravityIconPathData =
        "F1 M6.95,2.00 C8.95,6.45 8.95,6.45 13.40,8.45 C8.95,10.45 8.95,10.45 6.95,14.90 C4.95,10.45 4.95,10.45 0.50,8.45 C4.95,6.45 4.95,6.45 6.95,2.00 Z M13.05,0.50 C13.80,2.10 13.80,2.10 15.40,2.85 C13.80,3.60 13.80,3.60 13.05,5.20 C12.30,3.60 12.30,3.60 10.70,2.85 C12.30,2.10 12.30,2.10 13.05,0.50 Z";

    // 兜底通用 AI 图标：简洁对称星芒
    private const string FallbackIconPathData =
        "F1 M8.00,1.40 C9.95,6.05 9.95,6.05 14.60,8.00 C9.95,9.95 9.95,9.95 8.00,14.60 C6.05,9.95 6.05,9.95 1.40,8.00 C6.05,6.05 6.05,6.05 8.00,1.40 Z";

    private static readonly Geometry CodexIconGeometry = Geometry.Parse(CodexIconPathData);
    private static readonly Geometry AntigravityIconGeometry = Geometry.Parse(AntigravityIconPathData);
    private static readonly Geometry FallbackIconGeometry = Geometry.Parse(FallbackIconPathData);

    private static IBrush WithOpacityBrush(Color color, double opacity)
        => new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(Math.Round(color.A * opacity), 0, 255), color.R, color.G, color.B));

    public static bool IsLightTheme(StyledElement element)
        => element.ActualThemeVariant == ThemeVariant.Light;

    public static IBrush GetSecondaryTrack(bool isLightTheme)
        => isLightTheme ? LightSecondaryTrack : DarkSecondaryTrack;

    public static IBrush GetPillSurface(bool isLightTheme)
        => isLightTheme ? LightPillSurface : DarkPillSurface;

    public static IBrush GetPillBorder(bool isLightTheme)
        => isLightTheme ? LightPillBorder : DarkPillBorder;

    public static IBrush GetCachedDot(bool isLightTheme)
        => isLightTheme ? LightCachedDot : CachedDot;

    public static IBrush GetIconBrush(bool isLightTheme)
        => isLightTheme ? LightIconBrush : DarkIconBrush;

    public static string GetProviderIconPathData(string? providerId, string? fallbackTag = null)
    {
        if (IsCodexKey(providerId) || IsCodexKey(fallbackTag))
            return CodexIconPathData;

        if (IsAntigravityKey(providerId) || IsAntigravityKey(fallbackTag))
            return AntigravityIconPathData;

        return FallbackIconPathData;
    }

    public static Geometry GetProviderIconGeometry(string? providerId, string? fallbackTag = null)
    {
        if (IsCodexKey(providerId) || IsCodexKey(fallbackTag))
            return CodexIconGeometry;

        if (IsAntigravityKey(providerId) || IsAntigravityKey(fallbackTag))
            return AntigravityIconGeometry;

        return FallbackIconGeometry;
    }

    /// <summary>
    /// 每次解析并返回独立的 Geometry 实例，供 PathIconSource / 跨视觉树组件列表安全使用。
    /// </summary>
    public static Geometry CreateProviderIconGeometry(string? providerId, string? fallbackTag = null)
        => Geometry.Parse(GetProviderIconPathData(providerId, fallbackTag));

    private static bool IsCodexKey(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
           (string.Equals(value, "codex", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "cx", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("codex", StringComparison.OrdinalIgnoreCase));

    private static bool IsAntigravityKey(string? value)
        => !string.IsNullOrWhiteSpace(value) &&
           (string.Equals(value, "antigravity", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "ag", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("antigravity", StringComparison.OrdinalIgnoreCase));

    public static FontFeatureCollection CreateTabularFigures()
    {
        var collection = new FontFeatureCollection
        {
            FontFeature.Parse("tnum")
        };
        return collection;
    }

    public static QuotaSemanticPalette GetPalette(
        QuotaHealthLevel health,
        QuotaFetchStatus status,
        bool isLightTheme = false,
        bool isSecondaryAccent = false)
    {
        var track = isLightTheme ? LightTrack : DarkTrack;

        if (status is QuotaFetchStatus.Unavailable or QuotaFetchStatus.Error or QuotaFetchStatus.Loading or QuotaFetchStatus.Idle)
        {
            if (status == QuotaFetchStatus.Error)
            {
                return isLightTheme
                    ? new(LightCriticalAccent, LightCriticalAccentSubtle, LightCriticalBadgeFill, LightCriticalBadgeBorder, track)
                    : new(CriticalAccent, CriticalAccentSubtle, CriticalBadgeFill, CriticalBadgeBorder, track);
            }

            return isLightTheme
                ? new(LightMutedAccent, LightMutedAccentSubtle, LightMutedBadgeFill, LightMutedBadgeBorder, track)
                : new(MutedAccent, MutedAccentSubtle, MutedBadgeFill, MutedBadgeBorder, track);
        }

        if (isLightTheme)
        {
            return health switch
            {
                QuotaHealthLevel.Normal => isSecondaryAccent
                    ? new(LightSecondaryNormalAccent, LightSecondaryNormalAccentSubtle, LightSecondaryNormalBadgeFill, LightSecondaryNormalBadgeBorder, track)
                    : new(LightNormalAccent, LightNormalAccentSubtle, LightNormalBadgeFill, LightNormalBadgeBorder, track),
                QuotaHealthLevel.Warning => new(LightWarningAccent, LightWarningAccentSubtle, LightWarningBadgeFill, LightWarningBadgeBorder, track),
                QuotaHealthLevel.Critical => new(LightCriticalAccent, LightCriticalAccentSubtle, LightCriticalBadgeFill, LightCriticalBadgeBorder, track),
                _ => status == QuotaFetchStatus.Cached
                    ? new(LightCachedAccent, LightCachedAccentSubtle, LightCachedBadgeFill, LightCachedBadgeBorder, track)
                    : new(LightMutedAccent, LightMutedAccentSubtle, LightMutedBadgeFill, LightMutedBadgeBorder, track)
            };
        }

        return health switch
        {
            QuotaHealthLevel.Normal => isSecondaryAccent
                ? new(SecondaryNormalAccent, SecondaryNormalAccentSubtle, SecondaryNormalBadgeFill, SecondaryNormalBadgeBorder, track)
                : new(NormalAccent, NormalAccentSubtle, NormalBadgeFill, NormalBadgeBorder, track),
            QuotaHealthLevel.Warning => new(WarningAccent, WarningAccentSubtle, WarningBadgeFill, WarningBadgeBorder, track),
            QuotaHealthLevel.Critical => new(CriticalAccent, CriticalAccentSubtle, CriticalBadgeFill, CriticalBadgeBorder, track),
            _ => status == QuotaFetchStatus.Cached
                ? new(CachedAccent, CachedAccentSubtle, CachedBadgeFill, CachedBadgeBorder, track)
                : new(MutedAccent, MutedAccentSubtle, MutedBadgeFill, MutedBadgeBorder, track)
        };
    }

    public static QuotaHealthLevel CombineWorstHealth(QuotaHealthLevel first, QuotaHealthLevel second)
    {
        if (second == QuotaHealthLevel.Unknown) return first;
        if (first == QuotaHealthLevel.Unknown) return second;
        return (QuotaHealthLevel)Math.Max((int)first, (int)second);
    }

    public static (IBrush DotBrush, string Label) GetSourceStatusBadge(QuotaSnapshot? snapshot, bool isLightTheme = false)
    {
        var normalDot = isLightTheme ? LightNormalAccent : NormalAccent;
        var cachedDot = isLightTheme ? LightCachedDot : CachedDot;
        var criticalDot = isLightTheme ? LightCriticalAccent : CriticalAccent;
        var mutedDot = isLightTheme ? LightMutedAccent : MutedAccent;

        if (snapshot is null)
            return (mutedDot, "等待采集");

        var source = snapshot.SourceLabel?.Trim() ?? "";
        return snapshot.Status switch
        {
            QuotaFetchStatus.Ok => (
                normalDot,
                string.IsNullOrEmpty(source)
                    ? "实时"
                    : (source.Contains("实时", StringComparison.Ordinal) ? source : $"实时 · {source}")),
            QuotaFetchStatus.Cached => (
                cachedDot,
                string.IsNullOrEmpty(source)
                    ? "本地缓存"
                    : (source.Contains("缓存", StringComparison.Ordinal) ? source : $"{source} · 缓存")),
            QuotaFetchStatus.Loading => (mutedDot, "刷新中…"),
            QuotaFetchStatus.Idle => (mutedDot, "等待采集"),
            QuotaFetchStatus.Error => (criticalDot, "采集异常"),
            _ => (mutedDot, "暂不可用")
        };
    }

    public static string FormatPercent(double? percent)
        => percent is { } v ? $"{Math.Round(v):0}%" : "--";

    public static string FormatCompactNumber(double? percent)
        => percent is { } v ? $"{Math.Round(v):0}" : "--";

    public static string FormatModeSuffix(PercentDisplayMode mode)
        => mode == PercentDisplayMode.Remaining ? "剩余" : "已用";

    public static string FormatWindowTag(QuotaMetric? metric)
    {
        if (metric is null)
            return "";

        if (IsFiveHourMetric(metric))
            return "5h";
        if (IsWeeklyMetric(metric))
            return "7d";

        if (!string.IsNullOrWhiteSpace(metric.ShortLabel))
            return metric.ShortLabel;
        return metric.Label ?? "";
    }

    public static bool IsFiveHourMetric(QuotaMetric? metric)
    {
        if (metric is null)
            return false;

        if (metric.WindowDurationMinutes is > 0 and <= 360)
            return true;

        var haystack = $"{metric.Id} {metric.Label} {metric.ShortLabel}";
        return haystack.Contains("5h", StringComparison.OrdinalIgnoreCase) ||
               haystack.Contains("five_hour", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsWeeklyMetric(QuotaMetric? metric)
    {
        if (metric is null)
            return false;

        if (metric.WindowDurationMinutes is >= 1440)
            return true;

        var haystack = $"{metric.Id} {metric.Label} {metric.ShortLabel}";
        return haystack.Contains("weekly", StringComparison.OrdinalIgnoreCase) ||
               haystack.Contains("7d", StringComparison.OrdinalIgnoreCase) ||
               haystack.Contains("week", StringComparison.OrdinalIgnoreCase) ||
               haystack.Contains('周');
    }

    public static string FormatTimestamp(QuotaSnapshot? snapshot)
    {
        if (snapshot is null || snapshot.Status == QuotaFetchStatus.Idle)
            return "尚未采集";

        var now = DateTimeOffset.Now;
        var suffix = "";
        if (snapshot.Status == QuotaFetchStatus.Cached)
        {
            var resetTimes = snapshot.Groups.Concat(new[] { snapshot.PrimaryMetric, snapshot.SecondaryMetric })
                .OfType<QuotaMetric>().Select(m => m.ResetsAt).OfType<DateTimeOffset>().ToArray();
            if (resetTimes.Length > 0 && resetTimes.All(reset => reset <= now)) suffix = " · 待刷新";
            if (snapshot.SourceUpdatedAt is { } cachedAt)
            {
                var localCached = cachedAt.ToLocalTime();
                var fmt = localCached.Date == now.Date ? "HH:mm" : "MM-dd HH:mm";
                return $"缓存于 {localCached.ToString(fmt)}{suffix}";
            }
        }

        var localFetched = snapshot.FetchedAt.ToLocalTime();
        var fetchedFmt = localFetched.Date == now.Date ? "HH:mm:ss" : "MM-dd HH:mm";
        return $"更新于 {localFetched.ToString(fetchedFmt)}{suffix}";
    }

    public static IReadOnlyList<QuotaMetric> GetDisplayMetrics(QuotaSnapshot? snapshot)
    {
        if (snapshot is null)
            return Array.Empty<QuotaMetric>();

        if (snapshot.Groups is { Count: > 0 })
            return snapshot.Groups;

        var list = new List<QuotaMetric>(2);
        if (snapshot.PrimaryMetric is { } p) list.Add(p);
        if (snapshot.SecondaryMetric is { } s && !string.Equals(s.Id, snapshot.PrimaryMetric?.Id, StringComparison.OrdinalIgnoreCase))
            list.Add(s);
        return list;
    }

    public static (QuotaMetric? Primary, QuotaMetric? Secondary) SelectCodexMetrics(
        QuotaSnapshot? snapshot,
        CodexPreferredWindow preferred)
    {
        if (snapshot is null)
            return (null, null);

        var all = GetDisplayMetrics(snapshot);
        if (all.Count == 0)
            return (snapshot.PrimaryMetric, snapshot.SecondaryMetric);

        var fiveHour = all.FirstOrDefault(IsFiveHourMetric);
        var sevenDay = all.FirstOrDefault(m => !ReferenceEquals(m, fiveHour) && IsWeeklyMetric(m));

        // 无明确 5h/7d 标识时回退原顺序
        if (fiveHour is null && sevenDay is null)
            return (all[0], all.Count > 1 ? all[1] : null);

        return preferred switch
        {
            CodexPreferredWindow.SevenDay => (
                sevenDay ?? fiveHour,
                fiveHour is not null && !ReferenceEquals(fiveHour, sevenDay) ? fiveHour : null),
            // Auto 与 FiveHour：同时有 5h + 7d 时固定 5h 在前、7d 在后；无 5h 时仅返回 7d
            _ => OrderWindowPair(fiveHour, sevenDay)
        };
    }

    public static (QuotaMetric? Primary, QuotaMetric? Secondary) SelectAntigravityMetrics(
        QuotaSnapshot? snapshot,
        AntigravityPrimaryGroup preferred)
    {
        if (snapshot is null)
            return (null, null);

        var all = GetDisplayMetrics(snapshot);
        if (all.Count == 0)
            return (snapshot.PrimaryMetric, snapshot.SecondaryMetric);

        var available = all.Where(m => m.IsAvailable && m.RemainingPercent.HasValue).ToList();
        var pool = available.Count > 0 ? available : all.ToList();

        // 1. 识别是否存在 5h / 7d 周期共享桶（如 gemini-5h/gemini-weekly、3p-5h/3p-weekly）
        var geminiWindowed = pool.Where(m => IsGeminiFamily(m) && IsWindowedMetric(m)).ToList();
        var gemini5h = LowestMatching(geminiWindowed, IsFiveHourMetric);
        var gemini7d = LowestMatching(geminiWindowed, IsWeeklyMetric);

        var thirdPartyWindowed = pool.Where(m => IsThirdPartyFamily(m) && IsWindowedMetric(m)).ToList();
        var tp5h = LowestMatching(thirdPartyWindowed, IsFiveHourMetric);
        var tp7d = LowestMatching(thirdPartyWindowed, IsWeeklyMetric);

        var otherWindowed = pool
            .Where(m => !IsGeminiFamily(m) && !IsThirdPartyFamily(m) && IsWindowedMetric(m))
            .ToList();
        var other5h = LowestMatching(otherWindowed, IsFiveHourMetric);
        var other7d = LowestMatching(otherWindowed, IsWeeklyMetric);

        var hasGeminiWindowed = gemini5h is not null || gemini7d is not null;
        var hasTpWindowed = tp5h is not null || tp7d is not null;
        var hasOtherWindowed = other5h is not null || other7d is not null;

        if (hasGeminiWindowed || hasTpWindowed || hasOtherWindowed)
        {
            switch (preferred)
            {
                case AntigravityPrimaryGroup.Claude:
                    if (hasTpWindowed)
                        return OrderWindowPair(tp5h, tp7d);
                    break;

                case AntigravityPrimaryGroup.GeminiPro:
                case AntigravityPrimaryGroup.GeminiFlash:
                    if (hasGeminiWindowed)
                        return OrderWindowPair(gemini5h, gemini7d);
                    break;

                case AntigravityPrimaryGroup.Lowest:
                default:
                    var lowest = LowestMatching(pool, static _ => true);
                    if (lowest is not null)
                    {
                        if (hasGeminiWindowed && IsGeminiFamily(lowest))
                            return OrderWindowPair(gemini5h, gemini7d);
                        if (hasTpWindowed && IsThirdPartyFamily(lowest))
                            return OrderWindowPair(tp5h, tp7d);
                        if (hasOtherWindowed && IsWindowedMetric(lowest))
                            return OrderWindowPair(other5h, other7d);
                    }
                    break;
            }
        }

        // 2. 降级路径：无 5h/7d 周期桶（如本地服务返回的模型分组）
        QuotaMetric? primary = preferred switch
        {
            AntigravityPrimaryGroup.GeminiPro => LowestMatching(pool, m => MatchesGroup(m, "gemini", "pro"))
                ?? LowestMatching(pool, m => MatchesKeyword(m, "pro"))
                ?? LowestMatching(pool, IsGeminiFamily),
            AntigravityPrimaryGroup.GeminiFlash => LowestMatching(pool, m => MatchesGroup(m, "gemini", "flash"))
                ?? LowestMatching(pool, m => MatchesKeyword(m, "flash"))
                ?? LowestMatching(pool, IsGeminiFamily),
            AntigravityPrimaryGroup.Claude => LowestMatching(pool, m => MatchesKeyword(m, "claude"))
                ?? LowestMatching(pool, m => MatchesKeyword(m, "3p")),
            _ => LowestMatching(pool, static _ => true)
        };

        primary ??= LowestMatching(pool, static _ => true) ?? snapshot.PrimaryMetric;

        // 若降级命中的本身是周期桶，则按同家族 5h+7d 固定配对
        if (primary is not null && IsWindowedMetric(primary))
        {
            if (hasGeminiWindowed && IsGeminiFamily(primary))
                return OrderWindowPair(gemini5h, gemini7d);
            if (hasTpWindowed && IsThirdPartyFamily(primary))
                return OrderWindowPair(tp5h, tp7d);
            if (hasOtherWindowed)
                return OrderWindowPair(other5h, other7d);
        }

        var secondary = pool
            .Where(m => !ReferenceEquals(m, primary) && !string.Equals(m.Id, primary?.Id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.RemainingPercent ?? double.MaxValue)
            .FirstOrDefault();

        return (primary, secondary);
    }

    private static (QuotaMetric? Primary, QuotaMetric? Secondary) OrderWindowPair(
        QuotaMetric? fiveHour,
        QuotaMetric? weekly)
    {
        if (fiveHour is not null && weekly is not null && !ReferenceEquals(fiveHour, weekly))
            return (fiveHour, weekly);
        if (fiveHour is not null)
            return (fiveHour, null);
        return (weekly, null);
    }

    private static bool IsWindowedMetric(QuotaMetric metric)
        => IsFiveHourMetric(metric) || IsWeeklyMetric(metric);

    private static bool IsGeminiFamily(QuotaMetric metric)
        => MatchesKeyword(metric, "gemini");

    private static bool IsThirdPartyFamily(QuotaMetric metric)
        => MatchesKeyword(metric, "3p") || MatchesKeyword(metric, "claude");

    private static QuotaMetric? LowestMatching(IEnumerable<QuotaMetric> pool, Func<QuotaMetric, bool> predicate)
        => pool.Where(predicate)
               .OrderBy(m => m.RemainingPercent ?? double.MaxValue)
               .FirstOrDefault();

    private static bool MatchesGroup(QuotaMetric m, string first, string second)
    {
        var haystack = $"{m.Id} {m.Label} {m.ShortLabel}";
        return haystack.Contains(first, StringComparison.OrdinalIgnoreCase) &&
               haystack.Contains(second, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesKeyword(QuotaMetric m, string keyword)
    {
        var haystack = $"{m.Id} {m.Label} {m.ShortLabel}";
        return haystack.Contains(keyword, StringComparison.OrdinalIgnoreCase);
    }
}
