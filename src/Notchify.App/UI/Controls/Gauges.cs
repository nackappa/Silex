using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Notchify.Core.Animation;

namespace Notchify.App.UI.Controls;

/// <summary>Row of thin rounded bars driven by real audio band levels.</summary>
public sealed class VisualizerView : FrameworkElement
{
    private float[] _levels = Array.Empty<float>();

    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(
        nameof(BarBrush), typeof(Brush), typeof(VisualizerView),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush BarBrush
    {
        get => (Brush)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public double BarWidth { get; set; } = 3;
    public double Gap { get; set; } = 2.5;

    public VisualizerView()
    {
        IsHitTestVisible = false;
    }

    public void SetLevels(ReadOnlySpan<float> levels)
    {
        if (_levels.Length != levels.Length) _levels = new float[levels.Length];
        var changed = false;
        for (var i = 0; i < levels.Length; i++)
        {
            if (Math.Abs(_levels[i] - levels[i]) > 0.001f) changed = true;
            _levels[i] = levels[i];
        }
        if (changed) InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Math.Max(1, _levels.Length == 0 ? 18 : _levels.Length);
        return new Size(count * BarWidth + (count - 1) * Gap, double.IsInfinity(availableSize.Height) ? 24 : availableSize.Height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var count = _levels.Length == 0 ? 18 : _levels.Length;
        var h = ActualHeight;
        var minH = BarWidth;
        for (var i = 0; i < count; i++)
        {
            var level = i < _levels.Length ? Math.Clamp(_levels[i], 0, 1) : 0;
            var barH = minH + (h - minH) * level;
            var x = i * (BarWidth + Gap);
            var y = (h - barH) / 2;
            dc.PushOpacity(0.55 + 0.45 * level);
            dc.DrawRoundedRectangle(BarBrush, null, new Rect(x, y, BarWidth, barH), BarWidth / 2, BarWidth / 2);
            dc.Pop();
        }
    }
}

/// <summary>Tiny area chart for recent history.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AutoScaleProperty = DependencyProperty.Register(
        nameof(AutoScale), typeof(bool), typeof(Sparkline),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0 → 1 while the newest sample slides in from the right.</summary>
    private static readonly DependencyProperty ScrollProperty = DependencyProperty.Register(
        "Scroll", typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Pen LinePen;
    private static readonly Brush FillBrush;
    private double[]? _previous;

    static Sparkline()
    {
        LinePen = new Pen(new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)), 1.3) { LineJoin = PenLineJoin.Round };
        LinePen.Freeze();
        var fill = new LinearGradientBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90);
        fill.Freeze();
        FillBrush = fill;
    }

    public Sparkline()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != ValuesProperty) return;
        var old = e.OldValue as double[];
        var now = e.NewValue as double[];
        if (old is not null && now is not null && old.Length == now.Length && old.Length > 2 && IsLoaded && IsVisible)
        {
            // New sample appended: glide the chart left by one step instead of jumping.
            _previous = old;
            Motion.Set(this, ScrollProperty, 0);
            Motion.Animate(this, ScrollProperty, 1, MotionTokens.Chart, Motion.EaseInOut);
        }
        else
        {
            _previous = null;
            Motion.Set(this, ScrollProperty, 1);
        }
    }

    public double[]? Values
    {
        get => (double[]?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public bool AutoScale
    {
        get => (bool)GetValue(AutoScaleProperty);
        set => SetValue(AutoScaleProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var values = Values;
        if (values is null || values.Length < 2 || ActualWidth <= 0 || ActualHeight <= 0) return;
        var scroll = Math.Clamp((double)GetValue(ScrollProperty), 0, 1);
        var previous = scroll < 1 ? _previous : null;

        double max;
        if (AutoScale)
        {
            var newMax = Math.Max(values.Max() * 1.15, 1);
            max = previous is null ? newMax : Notchify.Core.MathX.Lerp(Math.Max(previous.Max() * 1.15, 1), newMax, scroll);
        }
        else max = Math.Max(Maximum, 1e-9);

        var w = ActualWidth;
        var h = ActualHeight;
        var step = w / (values.Length - 1);
        double Y(double v) => h - Math.Clamp(v / max, 0, 1) * (h - 1.5) - 0.75;

        // While scrolling, the oldest sample of the previous series leaves on the left.
        var points = new List<Point>(values.Length + 1);
        var offset = previous is null ? 0 : (1 - scroll) * step;
        if (previous is not null) points.Add(new Point(-scroll * step, Y(previous[0])));
        for (var i = 0; i < values.Length; i++) points.Add(new Point(i * step + offset, Y(values[i])));

        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var gl = line.Open())
        using (var ga = area.Open())
        {
            gl.BeginFigure(points[0], false, false);
            ga.BeginFigure(new Point(points[0].X, h), true, true);
            ga.LineTo(points[0], false, false);
            for (var i = 1; i < points.Count; i++)
            {
                gl.LineTo(points[i], true, true);
                ga.LineTo(points[i], false, false);
            }
            ga.LineTo(new Point(points[^1].X, h), false, false);
        }
        line.Freeze();
        area.Freeze();
        dc.DrawGeometry(FillBrush, null, area);
        dc.DrawGeometry(null, LinePen, line);
    }
}

/// <summary>Thin rounded progress bar (0..1). Optionally clickable to seek.</summary>
public sealed class MiniBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(MiniBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(MiniBar),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsSeekableProperty = DependencyProperty.Register(
        nameof(IsSeekable), typeof(bool), typeof(MiniBar), new PropertyMetadata(false));

    /// <summary>The value actually drawn; glides towards <see cref="Value"/>.</summary>
    private static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
        "DisplayValue", typeof(double), typeof(MiniBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush TrackBrush;

    static MiniBar()
    {
        TrackBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
        TrackBrush.Freeze();
    }

    public MiniBar()
    {
        Height = 4;
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Brush Fill
    {
        get => (Brush)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public bool IsSeekable
    {
        get => (bool)GetValue(IsSeekableProperty);
        set => SetValue(IsSeekableProperty, value);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != ValueProperty) return;
        var to = Math.Clamp((double)e.NewValue, 0, 1);
        var from = (double)GetValue(DisplayValueProperty);
        if (!IsLoaded || !IsVisible)
        {
            Motion.Set(this, DisplayValueProperty, to);
            return;
        }
        // Small steps (media progress ticking) move linearly so playback looks continuous;
        // bigger changes (seek, new reading) ease out.
        var small = Math.Abs(to - from) < 0.02;
        Motion.Animate(this, DisplayValueProperty, to, small ? 0.3 : MotionTokens.Slow + 0.1,
            small ? Motion.Linear : Motion.Decelerate);
    }

    /// <summary>Raised with the clicked fraction (0..1) when seekable.</summary>
    public event EventHandler<double>? SeekRequested;

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsSeekable || ActualWidth <= 0) return;
        var fraction = Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1);
        SeekRequested?.Invoke(this, fraction);
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var r = h / 2;
        // Transparent hit area so the whole bar is clickable.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, -6, w, h + 12));
        dc.DrawRoundedRectangle(TrackBrush, null, new Rect(0, 0, w, h), r, r);
        var fw = Math.Clamp((double)GetValue(DisplayValueProperty), 0, 1) * w;
        if (fw > 0.5) dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, Math.Max(fw, h), h), r, r);
    }
}
