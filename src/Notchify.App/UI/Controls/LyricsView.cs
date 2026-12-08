using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Notchify.Core.Animation;
using Notchify.Core.Lyrics;

namespace Notchify.App.UI.Controls;

/// <summary>
/// Apple-Music-style synced lyrics: the current line is bright and kept near the upper
/// third, other lines are dimmed, edges fade out, and the column glides from line to line
/// with the shared motion curves. Clicking a line asks to seek there.
/// </summary>
public sealed class LyricsView : Grid
{
    public static readonly DependencyProperty LinesProperty = DependencyProperty.Register(
        nameof(Lines), typeof(IReadOnlyList<LyricLine>), typeof(LyricsView),
        new PropertyMetadata(null, (d, _) => ((LyricsView)d).Rebuild()));

    public static readonly DependencyProperty CurrentIndexProperty = DependencyProperty.Register(
        nameof(CurrentIndex), typeof(int), typeof(LyricsView),
        new PropertyMetadata(-1, (d, _) => ((LyricsView)d).Highlight(animate: true)));

    private const double Dim = 0.32;
    private const double Past = 0.22;

    private readonly StackPanel _column = new();
    private readonly Canvas _host = new(); // no layout clipping, so the column can scroll freely
    private readonly TranslateTransform _scroll = new();
    private readonly List<TextBlock> _blocks = new();

    public LyricsView()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;
        _column.RenderTransform = _scroll;
        _host.Children.Add(_column);
        Children.Add(_host);

        // Soft fade at the top and bottom edges.
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.18));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), 0.72));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
        mask.Freeze();
        OpacityMask = mask;

        SizeChanged += (_, _) =>
        {
            _column.Width = ActualWidth;
            Dispatcher.BeginInvoke(() => Highlight(animate: false));
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) Dispatcher.BeginInvoke(() => Highlight(animate: false)); };
    }

    public IReadOnlyList<LyricLine>? Lines
    {
        get => (IReadOnlyList<LyricLine>?)GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    public int CurrentIndex
    {
        get => (int)GetValue(CurrentIndexProperty);
        set => SetValue(CurrentIndexProperty, value);
    }

    /// <summary>Raised with the start time of a clicked line.</summary>
    public event EventHandler<TimeSpan>? LineClicked;

    private void Rebuild()
    {
        _column.Children.Clear();
        _blocks.Clear();
        var lines = Lines;
        if (lines is null) return;
        var font = (FontFamily)FindResource("DisplayFont");
        var brush = (Brush)FindResource("TextPrimary");
        foreach (var line in lines)
        {
            var tb = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(line.Text) ? "♪" : line.Text,
                FontFamily = font,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = brush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 3),
                Opacity = Dim,
                Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0, 0.5),
                Tag = line.Time,
            };
            TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Ideal);
            tb.MouseLeftButtonUp += (s, e) =>
            {
                LineClicked?.Invoke(this, (TimeSpan)((FrameworkElement)s!).Tag);
                e.Handled = true;
            };
            _blocks.Add(tb);
            _column.Children.Add(tb);
        }
        Motion.Set(_scroll, TranslateTransform.YProperty, 0);
        Dispatcher.BeginInvoke(() => Highlight(animate: false));
    }

    private void Highlight(bool animate)
    {
        if (_blocks.Count == 0 || ActualHeight <= 0) return;
        _column.UpdateLayout();
        var current = CurrentIndex;
        for (var i = 0; i < _blocks.Count; i++)
        {
            var target = i == current ? 1.0 : i < current ? Past : Dim;
            if (animate) Motion.Animate(_blocks[i], OpacityProperty, target, MotionTokens.Slow, Motion.EaseOut);
            else Motion.Set(_blocks[i], OpacityProperty, target);
        }

        // Keep the current line around 38 % of the height (some context above, more below).
        var anchorIndex = Math.Max(0, current);
        var block = _blocks[anchorIndex];
        var top = block.TranslatePoint(new Point(0, 0), _column).Y;
        var centre = top + block.ActualHeight / 2;
        // Before the first line: show the start of the lyrics just below the anchor.
        var y = current < 0 ? ActualHeight * 0.38 : ActualHeight * 0.38 - centre;
        if (animate) Motion.Animate(_scroll, TranslateTransform.YProperty, y, MotionTokens.Slow + 0.12, Motion.Decelerate);
        else Motion.Set(_scroll, TranslateTransform.YProperty, y);

        if (animate && current >= 0) Motion.Pop(_blocks[current], from: 0.97);
    }
}
