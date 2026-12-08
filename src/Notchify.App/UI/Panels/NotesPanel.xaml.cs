using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Notchify.App.ViewModels;

namespace Notchify.App.UI.Panels;

public partial class NotesPanel : UserControl
{
    private NotesViewModel? _vm;

    public NotesPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.FocusEditorRequested -= OnFocusEditorRequested;
                _vm.Saved -= OnSaved;
            }
            _vm = DataContext as NotesViewModel;
            if (_vm is not null)
            {
                _vm.FocusEditorRequested += OnFocusEditorRequested;
                _vm.Saved += OnSaved;
            }
        };
        PreviewKeyDown += OnPreviewKeyDown;
        DeleteButton.Click += OnDeleteClicked;

        // Switching notes: the editor content settles in instead of snapping.
        Editor.DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not null && e.OldValue is not null && Editor.IsVisible) Motion.Refresh(Editor, dy: 4, fromOpacity: 0.2);
            Motion.Set(SavedBadge, OpacityProperty, 0);
        };
        Editor.IsVisibleChanged += (_, e) =>
        {
            if ((bool)e.NewValue && IsVisible) Motion.Enter(Editor, dy: 6);
        };
    }

    /// <summary>Second click on "Confirmar?": the note slides out of the list, then is deleted.</summary>
    private void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_vm?.Selected is not { } item) return;
        var confirming = item.DeleteArmed || item.Note.IsEmpty;
        if (!confirming)
        {
            _vm.DeleteCommand.Execute(null); // arms the button
            return;
        }
        var container = NotesList.ItemContainerGenerator.ContainerFromItem(item) as UIElement;
        Motion.Exit(Editor, dy: 0, toScale: 0.985);
        if (container is null)
        {
            _vm.DeleteCommand.Execute(null);
            Motion.Reset(Editor);
            return;
        }
        Motion.Exit(container, () =>
        {
            _vm.DeleteCommand.Execute(null);
            Motion.Reset(container);
            if (_vm.HasSelection) Motion.Enter(Editor, dy: 6);
            else Motion.Reset(Editor);
        }, dy: 0, dx: -14);
    }

    private void OnSaved(object? sender, EventArgs e)
    {
        if (!Editor.IsVisible) return;
        Motion.Set(SavedBadge, OpacityProperty, 0);
        Motion.Animate(SavedBadge, OpacityProperty, 1, Notchify.Core.Animation.MotionTokens.Normal, Motion.EaseOut,
            completed: () => Motion.Animate(SavedBadge, OpacityProperty, 0, Notchify.Core.Animation.MotionTokens.Slow, Motion.EaseInOut, delay: 1.2));
    }

    /// <summary>Raised before a text box takes focus so the window can activate itself for typing.</summary>
    public event EventHandler? TypingRequested;

    public void FocusBody() => FocusLater(BodyBox);

    public void FocusSearch() => FocusLater(SearchBox);

    private void OnFocusEditorRequested(object? sender, EventArgs e) => FocusLater(BodyBox);

    private void FocusLater(UIElement element)
    {
        TypingRequested?.Invoke(this, EventArgs.Empty);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            element.Focus();
            Keyboard.Focus(element);
            if (element is TextBox tb) tb.CaretIndex = tb.Text.Length;
        });
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _vm.NewNoteCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement == TitleBox)
        {
            FocusBody();
            e.Handled = true;
        }
    }
}
