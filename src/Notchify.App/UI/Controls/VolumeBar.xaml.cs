using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Notchify.App.ViewModels;

namespace Notchify.App.UI.Controls;

public partial class VolumeBar : UserControl
{
    public static readonly DependencyProperty BarWidthProperty = DependencyProperty.Register(
        nameof(BarWidth), typeof(double), typeof(VolumeBar), new PropertyMetadata(88.0));

    public VolumeBar()
    {
        InitializeComponent();
        // Scrolling over the control nudges the volume in 2 % steps.
        PreviewMouseWheel += (_, e) =>
        {
            if (DataContext is not VolumeViewModel vm) return;
            vm.Wheel(Math.Sign(e.Delta) * Math.Max(1, Math.Abs(e.Delta) / Mouse.MouseWheelDeltaForOneLine));
            e.Handled = true;
        };
    }

    public double BarWidth
    {
        get => (double)GetValue(BarWidthProperty);
        set => SetValue(BarWidthProperty, value);
    }
}
