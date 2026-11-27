using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ClassIsland.QuotaPlugin.Controls;

/// <summary>
/// 极简抗锯齿圆角胶囊进度条，用于顶栏能量条、双行微排版及详情卡片。
/// </summary>
public sealed class BarProgressControl : Control
{
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<BarProgressControl, double>(
            nameof(Progress),
            defaultValue: 0d,
            coerce: static (_, value) => double.IsFinite(value) ? Math.Clamp(value, 0d, 100d) : 0d);

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<BarProgressControl, IBrush?>(
            nameof(TrackBrush),
            new SolidColorBrush(Color.FromArgb(44, 148, 163, 184)));

    public static readonly StyledProperty<IBrush?> FillBrushProperty =
        AvaloniaProperty.Register<BarProgressControl, IBrush?>(
            nameof(FillBrush),
            new SolidColorBrush(Color.Parse("#10B981")));

    static BarProgressControl()
    {
        AffectsRender<BarProgressControl>(ProgressProperty, TrackBrushProperty, FillBrushProperty);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? FillBrush
    {
        get => GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var w = double.IsInfinity(availableSize.Width) ? 36d : availableSize.Width;
        var h = double.IsInfinity(availableSize.Height) ? 5d : availableSize.Height;
        return new Size(Math.Max(12d, w), Math.Max(2d, h));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0.5d || height <= 0.5d)
            return;

        var radius = height * 0.5d;
        var trackRect = new RoundedRect(new Rect(0d, 0d, width, height), radius);
        if (TrackBrush is { } trackBrush)
        {
            context.DrawRectangle(trackBrush, null, trackRect);
        }

        if (FillBrush is { } fillBrush && Progress > 0.05d)
        {
            var rawWidth = width * (Progress / 100d);
            // 极低比例时仍保持清晰圆点可见
            var fillWidth = Math.Clamp(rawWidth, Math.Min(height, width), width);
            var fillRect = new RoundedRect(new Rect(0d, 0d, fillWidth, height), radius);
            context.DrawRectangle(fillBrush, null, fillRect);
        }
    }
}
