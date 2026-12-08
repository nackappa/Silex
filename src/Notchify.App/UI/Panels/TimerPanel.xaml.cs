using System.Windows.Controls;
using System.Windows.Input;
using Notchify.App.ViewModels;

namespace Notchify.App.UI.Panels;

public partial class TimerPanel : UserControl
{
    public TimerPanel()
    {
        InitializeComponent();
        foreach (var box in new[] { MinutesBox, SecondsBox })
        {
            box.PreviewMouseWheel += OnDigitWheel;
            box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
            box.GotKeyboardFocus += (s, _) => ((TextBox)s!).SelectAll();
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    ((TextBox)s!).GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                    Keyboard.ClearFocus();
                }
            };
        }
    }

    /// <summary>Mouse wheel over minutes/seconds adjusts the duration.</summary>
    private void OnDigitWheel(object sender, MouseWheelEventArgs e)
    {
        if (DataContext is not TimerViewModel vm || sender is not TextBox box) return;
        var step = int.Parse((string)box.Tag);
        vm.AdjustCommand.Execute((e.Delta > 0 ? step : -step).ToString());
        e.Handled = true;
    }
}
