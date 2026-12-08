using System.Windows;
using System.Windows.Media;
using Notchify.Core.Mascot;

namespace Notchify.App.UI.Controls;

/// <summary>
/// Draws the mascot: two solid white shapes on the black capsule, nothing else (no pupils,
/// irises, lids or outlines). Each eye is an ellipse whose upper and lower halves have
/// independent heights, so the same path morphs between a circle, the half-closed
/// half-moon of the reference, a happy dome and a thin sleeping sliver. Vector only,
/// sharp at any DPI.
/// </summary>
public sealed class MascotView : FrameworkElement
{
    /// <summary>Cubic Bézier constant for a quarter ellipse.</summary>
    private const double Kappa = 0.5522847498;

    /// <summary>Smallest drawn half-height: keeps corners soft and blinks visible as a sliver.</summary>
    private const double MinHalf = 0.35;

    private static readonly Brush EyeBrush;

    private MascotFrame _frame = MascotFrame.Default;

    static MascotView()
    {
        EyeBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        EyeBrush.Freeze();
    }

    public MascotView()
    {
        Width = MascotGeometry.ViewWidth;
        Height = MascotGeometry.ViewHeight;
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;
    }

    public MascotFrame Frame
    {
        get => _frame;
        set
        {
            if (_frame == value) return;
            _frame = value;
            InvalidateVisual();
        }
    }

    /// <summary>Eye anchors in local coordinates (used to aim the face at the cursor).</summary>
    public Point LeftEyeCenter => new(Width / 2 - MascotGeometry.EyeSpacing, Height / 2);
    public Point RightEyeCenter => new(Width / 2 + MascotGeometry.EyeSpacing, Height / 2);

    protected override void OnRender(DrawingContext dc)
    {
        var origin = new Point(Width / 2, Height / 2);
        DrawEye(dc, origin, _frame.Left);
        DrawEye(dc, origin, _frame.Right);
    }

    private static void DrawEye(DrawingContext dc, Point origin, in EyeFrame e)
    {
        var rx = Math.Max(0.5, e.Width / 2);
        var top = Math.Max(MinHalf, e.TopHeight);
        var bottom = Math.Max(MinHalf, e.BottomHeight);
        var geometry = BuildShape(rx, top, bottom);

        dc.PushTransform(new TranslateTransform(origin.X + e.X, origin.Y + e.Y));
        if (Math.Abs(e.Rotation) > 0.01) dc.PushTransform(new RotateTransform(e.Rotation));
        dc.DrawGeometry(EyeBrush, null, geometry);
        if (Math.Abs(e.Rotation) > 0.01) dc.Pop();
        dc.Pop();
    }

    /// <summary>Ellipse centred on its waist with separate upper (top) and lower (bottom) radii.</summary>
    internal static StreamGeometry BuildShape(double rx, double top, double bottom)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(-rx, 0), isFilled: true, isClosed: true);
            c.BezierTo(new Point(-rx, -Kappa * top), new Point(-Kappa * rx, -top), new Point(0, -top), true, true);
            c.BezierTo(new Point(Kappa * rx, -top), new Point(rx, -Kappa * top), new Point(rx, 0), true, true);
            c.BezierTo(new Point(rx, Kappa * bottom), new Point(Kappa * rx, bottom), new Point(0, bottom), true, true);
            c.BezierTo(new Point(-Kappa * rx, bottom), new Point(-rx, Kappa * bottom), new Point(-rx, 0), true, true);
        }
        g.Freeze();
        return g;
    }
}
