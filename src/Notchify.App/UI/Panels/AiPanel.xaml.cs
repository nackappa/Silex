using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Notchify.App.ViewModels;

namespace Notchify.App.UI.Panels;

public partial class AiPanel : UserControl
{
    private AiViewModel? _vm;

    public AiPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.ContentGrew -= OnContentGrew;
            _vm = DataContext as AiViewModel;
            if (_vm is not null) _vm.ContentGrew += OnContentGrew;
        };
        // Enter sends; Shift+Enter adds a new line.
        InputBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || _vm is null) return;
            if (Keyboard.Modifiers == ModifierKeys.Shift)
            {
                var caret = InputBox.CaretIndex;
                InputBox.Text = InputBox.Text.Insert(caret, "\n");
                InputBox.CaretIndex = caret + 1;
            }
            else if (_vm.SendCommand.CanExecute(null))
            {
                _vm.SendCommand.Execute(null);
            }
            e.Handled = true;
        };
        IsVisibleChanged += (_, e) =>
        {
            if ((bool)e.NewValue) _vm?.OnShown();
        };
    }

    /// <summary>Raised before the input takes focus so the window can accept typing.</summary>
    public event EventHandler? TypingRequested;

    public void FocusInput()
    {
        TypingRequested?.Invoke(this, EventArgs.Empty);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(InputBox));
    }

    private void OnContentGrew(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Scroller.ScrollToEnd());
}
