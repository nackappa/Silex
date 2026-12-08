using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Notchify.Core.Animation;

namespace Notchify.App.UI;

/// <summary>
/// Central animation system for the WPF side. Timings come from <see cref="MotionTokens"/>;
/// curves are shared frozen easing functions; everything respects the user's animation
/// speed setting. Exposes imperative helpers (Enter, Exit, Pop, Animate) and attached
/// behaviours usable from XAML:
///   ui:Motion.Interactive  hover fade + press squash for buttons
///   ui:Motion.Appear       fade/slide in the first time an item appears
///   ui:Motion.TweenText    numeric text that counts smoothly to its new value
///   ui:Motion.ChangeFade   text that cross-fades when it changes
/// All animations are composition-friendly (opacity and render transforms only).
/// </summary>
public static class Motion
{
    private static double _speed = 1;

    public static readonly IEasingFunction EaseOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    public static readonly IEasingFunction EaseInOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseInOut });
    public static readonly IEasingFunction Decelerate = Freeze(new QuinticEase { EasingMode = EasingMode.EaseOut });
    public static readonly IEasingFunction Linear = Freeze(new PowerEase { EasingMode = EasingMode.EaseIn, Power = 1 });
    public static readonly IEasingFunction Overshoot = Freeze(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.32 });

    /// <summary>User preference: 0.5 (slow) .. 2 (fast).</summary>
    public static double Speed
    {
        get => _speed;
        set => _speed = Math.Clamp(double.IsFinite(value) ? value : 1, 0.25, 4);
    }

    private static T Freeze<T>(T e) where T : Freezable
    {
        e.Freeze();
        return e;
    }

    private static Duration D(double seconds) => new(TimeSpan.FromSeconds(Math.Max(0.001, seconds / _speed)));

    // ───────────────────────────── primitives ─────────────────────────────

    /// <summary>Animates a property from its current (possibly animated) value to <paramref name="to"/>.</summary>
    public static void Animate(IAnimatable target, DependencyProperty property, double to, double seconds,
        IEasingFunction? ease = null, double delay = 0, Action? completed = null)
    {
        var animation = new DoubleAnimation(to, D(seconds))
        {
            EasingFunction = ease ?? EaseOut,
            BeginTime = TimeSpan.FromSeconds(delay / _speed),
        };
        if (completed is not null) animation.Completed += (_, _) => completed();
        animation.Freeze();
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Cancels running animations of a property and sets it immediately.</summary>
    public static void Set(IAnimatable target, DependencyProperty property, double value)
    {
        target.BeginAnimation(property, null);
        ((DependencyObject)target).SetValue(property, value);
    }

    /// <summary>Returns the element's (scale, translate) transforms, creating them once.</summary>
    public static (ScaleTransform Scale, TranslateTransform Shift) Transforms(UIElement element)
    {
        if (element.RenderTransform is TransformGroup { Children.Count: 2 } g
            && g.Children[0] is ScaleTransform s && g.Children[1] is TranslateTransform t && !g.IsFrozen)
            return (s, t);

        var scale = new ScaleTransform(1, 1);
        var shift = new TranslateTransform();
        element.RenderTransform = new TransformGroup { Children = { scale, shift } };
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        return (scale, shift);
    }

    // ───────────────────────────── choreography ─────────────────────────────

    /// <summary>Fade in while gliding up from <paramref name="dy"/> (and optionally from a smaller scale).</summary>
    public static void Enter(UIElement element, double dy = MotionTokens.EnterOffset, double delay = 0, double fromScale = 1, double dx = 0)
    {
        var (scale, shift) = Transforms(element);
        Set(element, UIElement.OpacityProperty, 0);
        Set(shift, TranslateTransform.YProperty, dy);
        Set(shift, TranslateTransform.XProperty, dx);
        Animate(element, UIElement.OpacityProperty, 1, MotionTokens.Normal, EaseOut, delay);
        Animate(shift, TranslateTransform.YProperty, 0, MotionTokens.Slow, Decelerate, delay);
        Animate(shift, TranslateTransform.XProperty, 0, MotionTokens.Slow, Decelerate, delay);
        if (Math.Abs(fromScale - 1) > 1e-3)
        {
            Set(scale, ScaleTransform.ScaleXProperty, fromScale);
            Set(scale, ScaleTransform.ScaleYProperty, fromScale);
            Animate(scale, ScaleTransform.ScaleXProperty, 1, MotionTokens.Slow, Decelerate, delay);
            Animate(scale, ScaleTransform.ScaleYProperty, 1, MotionTokens.Slow, Decelerate, delay);
        }
    }

    /// <summary>Fade out while drifting by <paramref name="dy"/>, then run <paramref name="done"/>.</summary>
    public static void Exit(UIElement element, Action? done = null, double dy = -4, double toScale = 1, double dx = 0)
    {
        var (scale, shift) = Transforms(element);
        Animate(shift, TranslateTransform.YProperty, dy, MotionTokens.Fast, EaseInOut);
        Animate(shift, TranslateTransform.XProperty, dx, MotionTokens.Fast, EaseInOut);
        if (Math.Abs(toScale - 1) > 1e-3)
        {
            Animate(scale, ScaleTransform.ScaleXProperty, toScale, MotionTokens.Fast, EaseInOut);
            Animate(scale, ScaleTransform.ScaleYProperty, toScale, MotionTokens.Fast, EaseInOut);
        }
        Animate(element, UIElement.OpacityProperty, 0, MotionTokens.Fast, EaseInOut, completed: done);
    }

    /// <summary>Stops any choreography and shows the element at rest.</summary>
    public static void Reset(UIElement element)
    {
        Set(element, UIElement.OpacityProperty, 1);
        if (element.RenderTransform is TransformGroup { Children.Count: 2 } g
            && g.Children[0] is ScaleTransform scale && g.Children[1] is TranslateTransform shift)
        {
            Set(scale, ScaleTransform.ScaleXProperty, 1);
            Set(scale, ScaleTransform.ScaleYProperty, 1);
            Set(shift, TranslateTransform.XProperty, 0);
            Set(shift, TranslateTransform.YProperty, 0);
        }
    }

    /// <summary>A small elastic "pop" (for artwork changes, toggled states...).</summary>
    public static void Pop(UIElement element, double from = 0.94)
    {
        var (scale, _) = Transforms(element);
        Set(scale, ScaleTransform.ScaleXProperty, from);
        Set(scale, ScaleTransform.ScaleYProperty, from);
        Animate(scale, ScaleTransform.ScaleXProperty, 1, MotionTokens.Slow, Overshoot);
        Animate(scale, ScaleTransform.ScaleYProperty, 1, MotionTokens.Slow, Overshoot);
    }

    /// <summary>Cross-fade: dim slightly and come back (used when content swaps in place).</summary>
    public static void Refresh(UIElement element, double dy = 3, double fromOpacity = 0.25)
    {
        var (_, shift) = Transforms(element);
        Set(element, UIElement.OpacityProperty, fromOpacity);
        Set(shift, TranslateTransform.YProperty, dy);
        Animate(element, UIElement.OpacityProperty, 1, MotionTokens.Normal, EaseOut);
        Animate(shift, TranslateTransform.YProperty, 0, MotionTokens.Normal, Decelerate);
    }

    // ───────────────────────────── Interactive (buttons) ─────────────────────────────

    public static readonly DependencyProperty InteractiveProperty = DependencyProperty.RegisterAttached(
        "Interactive", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnInteractiveChanged));

    public static bool GetInteractive(DependencyObject d) => (bool)d.GetValue(InteractiveProperty);
    public static void SetInteractive(DependencyObject d, bool value) => d.SetValue(InteractiveProperty, value);

    /// <summary>Name of the template part that fades in on hover.</summary>
    public const string HoverPart = "Hover";

    private static void OnInteractiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control control) return;
        if ((bool)e.NewValue)
        {
            control.MouseEnter += OnHoverChanged;
            control.MouseLeave += OnHoverChanged;
            control.PreviewMouseLeftButtonDown += OnPressed;
            control.PreviewMouseLeftButtonUp += OnReleased;
            control.LostMouseCapture += OnReleased;
            control.IsEnabledChanged += OnEnabledChanged;
        }
        else
        {
            control.MouseEnter -= OnHoverChanged;
            control.MouseLeave -= OnHoverChanged;
            control.PreviewMouseLeftButtonDown -= OnPressed;
            control.PreviewMouseLeftButtonUp -= OnReleased;
            control.LostMouseCapture -= OnReleased;
            control.IsEnabledChanged -= OnEnabledChanged;
        }
    }

    private static void OnHoverChanged(object sender, MouseEventArgs e)
    {
        if (sender is not Control c) return;
        if (c.Template?.FindName(HoverPart, c) is UIElement hover)
            Animate(hover, UIElement.OpacityProperty, c.IsMouseOver ? 1 : 0, c.IsMouseOver ? MotionTokens.Fast : MotionTokens.Normal, EaseOut);
        if (!c.IsMouseOver) Release(c);
    }

    private static void OnPressed(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Control { IsEnabled: true } c) return;
        var (scale, _) = Transforms(c);
        Animate(scale, ScaleTransform.ScaleXProperty, MotionTokens.PressScale, MotionTokens.Instant, EaseOut);
        Animate(scale, ScaleTransform.ScaleYProperty, MotionTokens.PressScale, MotionTokens.Instant, EaseOut);
    }

    private static void OnReleased(object sender, RoutedEventArgs e)
    {
        if (sender is Control c) Release(c);
    }

    private static void Release(Control c)
    {
        var (scale, _) = Transforms(c);
        if (Math.Abs(scale.ScaleX - 1) < 1e-3 && !scale.HasAnimatedProperties) return;
        Animate(scale, ScaleTransform.ScaleXProperty, 1, MotionTokens.Slow, Overshoot);
        Animate(scale, ScaleTransform.ScaleYProperty, 1, MotionTokens.Slow, Overshoot);
    }

    private static void OnEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is UIElement el) Animate(el, UIElement.OpacityProperty, (bool)e.NewValue ? 1 : 0.32, MotionTokens.Normal, EaseOut);
    }

    // ───────────────────────────── Appear (list items, cards) ─────────────────────────────

    private static readonly ConditionalWeakTable<object, object> Seen = new();

    public static readonly DependencyProperty AppearProperty = DependencyProperty.RegisterAttached(
        "Appear", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnAppearChanged));

    public static bool GetAppear(DependencyObject d) => (bool)d.GetValue(AppearProperty);
    public static void SetAppear(DependencyObject d, bool value) => d.SetValue(AppearProperty, value);

    private static void OnAppearChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement fe && (bool)e.NewValue) fe.Loaded += OnAppearLoaded;
    }

    /// <summary>
    /// Animates only the first time a given data item is shown, so list rebuilds (search,
    /// autosave, re-sorting) and virtualisation don't replay the entrance.
    /// </summary>
    private static void OnAppearLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        var key = fe.DataContext ?? fe;
        if (Seen.TryGetValue(key, out _)) return;
        Seen.Add(key, true);
        var index = fe is ListBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) is { } owner
            ? owner.ItemContainerGenerator.IndexFromContainer(item)
            : 0;
        Enter(fe, dy: 6, delay: Math.Clamp(index, 0, 8) * 0.025);
    }

    /// <summary>Marks a data item as already shown (e.g. items present before the panel opened).</summary>
    public static void MarkSeen(object item)
    {
        if (!Seen.TryGetValue(item, out _)) Seen.Add(item, true);
    }

    // ───────────────────────────── ChangeFade (text that swaps) ─────────────────────────────

    public static readonly DependencyProperty ChangeFadeProperty = DependencyProperty.RegisterAttached(
        "ChangeFade", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnChangeFadeChanged));

    public static bool GetChangeFade(DependencyObject d) => (bool)d.GetValue(ChangeFadeProperty);
    public static void SetChangeFade(DependencyObject d, bool value) => d.SetValue(ChangeFadeProperty, value);

    private static void OnChangeFadeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb || !(bool)e.NewValue) return;
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(tb, (_, _) =>
            {
                if (tb.IsLoaded && tb.IsVisible) Refresh(tb);
            });
    }

    // ───────────────────────────── Tick (digits that change every second) ─────────────────────────────

    public static readonly DependencyProperty TickProperty = DependencyProperty.RegisterAttached(
        "Tick", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnTickChanged));

    public static bool GetTick(DependencyObject d) => (bool)d.GetValue(TickProperty);
    public static void SetTick(DependencyObject d, bool value) => d.SetValue(TickProperty, value);

    private static void OnTickChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb || !(bool)e.NewValue) return;
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(tb, (_, _) =>
            {
                // Very light: a 2 px settle and a soft brightness dip, never a flicker.
                if (tb.IsLoaded && tb.IsVisible) Refresh(tb, dy: 2, fromOpacity: 0.72);
            });
    }

    // ───────────────────────────── ShowFade (state swaps) ─────────────────────────────

    public static readonly DependencyProperty ShowFadeProperty = DependencyProperty.RegisterAttached(
        "ShowFade", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnShowFadeChanged));

    public static bool GetShowFade(DependencyObject d) => (bool)d.GetValue(ShowFadeProperty);
    public static void SetShowFade(DependencyObject d, bool value) => d.SetValue(ShowFadeProperty, value);

    private static void OnShowFadeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement el || !(bool)e.NewValue) return;
        el.IsVisibleChanged += (_, args) =>
        {
            // Only when the element itself becomes visible (not when the whole panel opens).
            if ((bool)args.NewValue && el.Visibility == Visibility.Visible && VisualTreeHelper.GetParent(el) is UIElement { IsVisible: true })
                Enter(el, dy: 6);
        };
    }

    // ───────────────────────────── TweenText (numbers) ─────────────────────────────

    public static readonly DependencyProperty TweenTextProperty = DependencyProperty.RegisterAttached(
        "TweenText", typeof(string), typeof(Motion), new PropertyMetadata(null, OnTweenTextChanged));

    public static string? GetTweenText(DependencyObject d) => (string?)d.GetValue(TweenTextProperty);
    public static void SetTweenText(DependencyObject d, string? value) => d.SetValue(TweenTextProperty, value);

    /// <summary>The number currently displayed (animated).</summary>
    private static readonly DependencyProperty TweenValueProperty = DependencyProperty.RegisterAttached(
        "TweenValue", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnTweenValueChanged));

    private static readonly DependencyProperty TweenFormatProperty = DependencyProperty.RegisterAttached(
        "TweenFormat", typeof(NumberFormat), typeof(Motion), new PropertyMetadata(null));

    private static readonly Regex NumberPattern = new(@"^(?<pre>[^\d\-]*)(?<num>-?\d+(?:[.,]\d+)?)(?<post>.*)$", RegexOptions.Compiled);

    private sealed record NumberFormat(string Prefix, string Suffix, int Decimals, char Separator);

    private static void OnTweenTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        var text = e.NewValue as string ?? string.Empty;
        if (!TryParse(text, out var value, out var format))
        {
            tb.BeginAnimation(TweenValueProperty, null);
            tb.SetValue(TweenFormatProperty, null);
            tb.Text = text;
            return;
        }

        var previous = tb.GetValue(TweenFormatProperty) as NumberFormat;
        var comparable = previous is not null && previous.Prefix == format.Prefix && previous.Suffix == format.Suffix;
        tb.SetValue(TweenFormatProperty, format);
        if (!comparable || !tb.IsLoaded || !tb.IsVisible)
        {
            Set(tb, TweenValueProperty, value);
            tb.Text = text;
            return;
        }
        Animate(tb, TweenValueProperty, value, MotionTokens.Number, Decelerate);
    }

    private static void OnTweenValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb || tb.GetValue(TweenFormatProperty) is not NumberFormat f) return;
        var number = ((double)e.NewValue).ToString("F" + f.Decimals, CultureInfo.InvariantCulture);
        if (f.Separator != '.') number = number.Replace('.', f.Separator);
        tb.Text = f.Prefix + number + f.Suffix;
    }

    private static bool TryParse(string text, out double value, out NumberFormat format)
    {
        value = 0;
        format = null!;
        var m = NumberPattern.Match(text);
        if (!m.Success) return false;
        var num = m.Groups["num"].Value;
        var sep = num.Contains(',') ? ',' : '.';
        var decimals = num.Contains(sep) ? num.Length - num.IndexOf(sep) - 1 : 0;
        if (!double.TryParse(num.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
        format = new NumberFormat(m.Groups["pre"].Value, m.Groups["post"].Value, decimals, sep);
        return true;
    }
}
