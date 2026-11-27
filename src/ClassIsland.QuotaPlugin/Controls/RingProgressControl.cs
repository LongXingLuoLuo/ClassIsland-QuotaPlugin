using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ClassIsland.QuotaPlugin.Controls;

/// <summary>
/// 平滑抗锯齿圆环进度控件，支持单环与同心双环（外环主窗口 + 内环次窗口），从 12 点钟方向顺时针绘制圆角端帽进度弧。
/// </summary>
public sealed class RingProgressControl : Control
{
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<RingProgressControl, double>(
            nameof(Progress),
            defaultValue: 0d,
            coerce: static (_, value) => double.IsFinite(value) ? Math.Clamp(value, 0d, 100d) : 0d);

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<RingProgressControl, double>(nameof(StrokeThickness), 2.5d);

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<RingProgressControl, IBrush?>(
            nameof(TrackBrush),
            new SolidColorBrush(Color.FromArgb(46, 148, 163, 184)));

    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<RingProgressControl, IBrush?>(
            nameof(AccentBrush),
            new SolidColorBrush(Color.Parse("#10B981")));

    public static readonly StyledProperty<bool> HasSecondaryRingProperty =
        AvaloniaProperty.Register<RingProgressControl, bool>(nameof(HasSecondaryRing), false);

    public static readonly StyledProperty<double> SecondaryProgressProperty =
        AvaloniaProperty.Register<RingProgressControl, double>(
            nameof(SecondaryProgress),
            defaultValue: 0d,
            coerce: static (_, value) => double.IsFinite(value) ? Math.Clamp(value, 0d, 100d) : 0d);

    public static readonly StyledProperty<double> SecondaryStrokeThicknessProperty =
        AvaloniaProperty.Register<RingProgressControl, double>(nameof(SecondaryStrokeThickness), 2.0d);

    public static readonly StyledProperty<IBrush?> SecondaryTrackBrushProperty =
        AvaloniaProperty.Register<RingProgressControl, IBrush?>(
            nameof(SecondaryTrackBrush),
            new SolidColorBrush(Color.FromArgb(38, 148, 163, 184)));

    public static readonly StyledProperty<IBrush?> SecondaryAccentBrushProperty =
        AvaloniaProperty.Register<RingProgressControl, IBrush?>(
            nameof(SecondaryAccentBrush),
            new SolidColorBrush(Color.Parse("#10B981")));

    public static readonly StyledProperty<double> RingGapProperty =
        AvaloniaProperty.Register<RingProgressControl, double>(nameof(RingGap), 1.6d);

    public static readonly StyledProperty<string?> CenterTextProperty =
        AvaloniaProperty.Register<RingProgressControl, string?>(nameof(CenterText));

    public static readonly StyledProperty<IBrush?> CenterTextBrushProperty =
        AvaloniaProperty.Register<RingProgressControl, IBrush?>(nameof(CenterTextBrush));

    public static readonly StyledProperty<double> CenterFontSizeProperty =
        AvaloniaProperty.Register<RingProgressControl, double>(nameof(CenterFontSize), 8.5d);

    public static readonly StyledProperty<bool> IsIndeterminateProperty =
        AvaloniaProperty.Register<RingProgressControl, bool>(nameof(IsIndeterminate), false);

    static RingProgressControl()
    {
        AffectsRender<RingProgressControl>(
            ProgressProperty,
            StrokeThicknessProperty,
            TrackBrushProperty,
            AccentBrushProperty,
            HasSecondaryRingProperty,
            SecondaryProgressProperty,
            SecondaryStrokeThicknessProperty,
            SecondaryTrackBrushProperty,
            SecondaryAccentBrushProperty,
            RingGapProperty,
            CenterTextProperty,
            CenterTextBrushProperty,
            CenterFontSizeProperty,
            IsIndeterminateProperty);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? AccentBrush
    {
        get => GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public bool HasSecondaryRing
    {
        get => GetValue(HasSecondaryRingProperty);
        set => SetValue(HasSecondaryRingProperty, value);
    }

    public double SecondaryProgress
    {
        get => GetValue(SecondaryProgressProperty);
        set => SetValue(SecondaryProgressProperty, value);
    }

    public double SecondaryStrokeThickness
    {
        get => GetValue(SecondaryStrokeThicknessProperty);
        set => SetValue(SecondaryStrokeThicknessProperty, value);
    }

    public IBrush? SecondaryTrackBrush
    {
        get => GetValue(SecondaryTrackBrushProperty);
        set => SetValue(SecondaryTrackBrushProperty, value);
    }

    public IBrush? SecondaryAccentBrush
    {
        get => GetValue(SecondaryAccentBrushProperty);
        set => SetValue(SecondaryAccentBrushProperty, value);
    }

    public double RingGap
    {
        get => GetValue(RingGapProperty);
        set => SetValue(RingGapProperty, value);
    }

    public string? CenterText
    {
        get => GetValue(CenterTextProperty);
        set => SetValue(CenterTextProperty, value);
    }

    public IBrush? CenterTextBrush
    {
        get => GetValue(CenterTextBrushProperty);
        set => SetValue(CenterTextBrushProperty, value);
    }

    public double CenterFontSize
    {
        get => GetValue(CenterFontSizeProperty);
        set => SetValue(CenterFontSizeProperty, value);
    }

    public bool IsIndeterminate
    {
        get => GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var fallback = HasSecondaryRing ? 22d : 20d;
        var w = double.IsInfinity(availableSize.Width) ? fallback : availableSize.Width;
        var h = double.IsInfinity(availableSize.Height) ? fallback : availableSize.Height;
        var side = Math.Max(12d, Math.Min(w, h));
        return new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 1d || height <= 1d)
            return;

        var minSide = Math.Min(width, height);
        var outerStroke = Math.Clamp(StrokeThickness, 1d, minSide * 0.36d);
        var outerDiameter = minSide - outerStroke;
        if (outerDiameter <= 1d)
            return;

        var outerRadius = outerDiameter * 0.5d;
        var center = new Point(width * 0.5d, height * 0.5d);

        // 1. 外环（单环模式为主指标；双环模式为 5h 主窗口）
        DrawRing(
            context,
            center,
            outerRadius,
            outerStroke,
            Progress,
            TrackBrush,
            AccentBrush,
            IsIndeterminate);

        // 2. 内环（仅双环模式绘制，代表 7d 次窗口，保持清晰间隔不粘连）
        if (HasSecondaryRing)
        {
            var innerStroke = Math.Clamp(SecondaryStrokeThickness, 1d, minSide * 0.28d);
            var gap = Math.Max(0.8d, RingGap);
            var innerRadius = outerRadius - outerStroke * 0.5d - gap - innerStroke * 0.5d;
            if (innerRadius > 1.5d)
            {
                DrawRing(
                    context,
                    center,
                    innerRadius,
                    innerStroke,
                    SecondaryProgress,
                    SecondaryTrackBrush ?? TrackBrush,
                    SecondaryAccentBrush ?? AccentBrush,
                    isIndeterminate: false);
            }
        }

        // 3. 可选中心数字文本（仅单环或空间充足时使用）
        if (!string.IsNullOrWhiteSpace(CenterText))
        {
            var textBrush = CenterTextBrush ?? TextElement.GetForeground(this) ?? Brushes.White;
            var fontSize = Math.Max(6d, CenterFontSize);
            var formatted = new FormattedText(
                CenterText,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold),
                fontSize,
                textBrush);

            var origin = new Point(
                center.X - formatted.Width * 0.5d,
                center.Y - formatted.Height * 0.5d);
            context.DrawText(formatted, origin);
        }
    }

    private static void DrawRing(
        DrawingContext context,
        Point center,
        double radius,
        double stroke,
        double progress,
        IBrush? trackBrush,
        IBrush? accentBrush,
        bool isIndeterminate)
    {
        if (trackBrush is not null)
        {
            var trackPen = new Pen(trackBrush, stroke);
            context.DrawEllipse(null, trackPen, center, radius, radius);
        }

        if (accentBrush is null)
            return;

        if (isIndeterminate)
        {
            var dashedPen = new Pen(
                accentBrush,
                stroke,
                dashStyle: new DashStyle(new[] { 1.4d, 2.2d }, 0d),
                lineCap: PenLineCap.Round);
            context.DrawEllipse(null, dashedPen, center, radius, radius);
            return;
        }

        if (progress <= 0.05d)
            return;

        var accentPen = new Pen(accentBrush, stroke, lineCap: PenLineCap.Round);
        if (progress >= 99.95d)
        {
            context.DrawEllipse(null, accentPen, center, radius, radius);
            return;
        }

        var sweepDegrees = progress * 3.6d;
        var startRad = -Math.PI * 0.5d;
        var endRad = startRad + sweepDegrees * Math.PI / 180d;

        var startPoint = new Point(
            center.X + radius * Math.Cos(startRad),
            center.Y + radius * Math.Sin(startRad));
        var endPoint = new Point(
            center.X + radius * Math.Cos(endRad),
            center.Y + radius * Math.Sin(endRad));

        var geometry = new StreamGeometry();
        using (var gc = geometry.Open())
        {
            gc.BeginFigure(startPoint, isFilled: false);
            gc.ArcTo(
                endPoint,
                new Size(radius, radius),
                rotationAngle: 0d,
                isLargeArc: sweepDegrees > 180d,
                sweepDirection: SweepDirection.Clockwise);
            gc.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, accentPen, geometry);
    }
}
