using System.Collections.ObjectModel;
using System.Windows.Threading;
using Notchify.App.Mvvm;
using Notchify.Core.Diagnostics;
using Notchify.Core.Formatting;
using Notchify.Core.Notes;

namespace Notchify.App.ViewModels;

public sealed class NoteItemViewModel : ObservableObject
{
    private readonly NotesViewModel _owner;
    private bool _deleteArmed;

    public NoteItemViewModel(NotesViewModel owner, Note note)
    {
        _owner = owner;
        Note = note;
    }

    public Note Note { get; }
    public Guid Id => Note.Id;

    public string Title
    {
        get => Note.Title;
        set
        {
            if (_owner.Store.Update(Id, title: value ?? string.Empty)) Touch();
        }
    }

    public string Body
    {
        get => Note.Body;
        set
        {
            if (_owner.Store.Update(Id, body: value ?? string.Empty)) Touch();
        }
    }

    public bool Pinned => Note.Pinned;
    public string PinGlyph => Note.Pinned ? "" : "";
    public string PinTooltip => Note.Pinned ? "Desafixar nota" : "Fixar nota";
    public string DisplayTitle => Note.DisplayTitle;
    public string Preview => Note.Preview;
    public string EditedText => "Editada " + Format.RelativeTime(Note.UpdatedAt, DateTimeOffset.Now);
    public string ShortDate => Format.RelativeTime(Note.UpdatedAt, DateTimeOffset.Now);

    public bool DeleteArmed
    {
        get => _deleteArmed;
        set => Set(ref _deleteArmed, value);
    }

    public void RefreshDisplay()
    {
        Raise(nameof(Pinned));
        Raise(nameof(PinGlyph));
        Raise(nameof(PinTooltip));
        Raise(nameof(DisplayTitle));
        Raise(nameof(Preview));
        Raise(nameof(EditedText));
        Raise(nameof(ShortDate));
    }

    private void Touch()
    {
        RefreshDisplay();
        _owner.ScheduleSave();
    }
}

/// <summary>Quick notes: list + search on the left, editor on the right, autosaved.</summary>
public sealed class NotesViewModel : ObservableObject
{
    private readonly Dictionary<Guid, NoteItemViewModel> _cache = new();
    private readonly Debouncer _saveDebouncer = new(TimeSpan.FromMilliseconds(600));
    private readonly DispatcherTimer _disarmTimer;
    private NoteItemViewModel? _selected;
    private string _searchText = string.Empty;
    private bool _refreshing;

    public NotesViewModel(NotesStore store)
    {
        Store = store;
        NewNoteCommand = new RelayCommand(() => CreateNote());
        DeleteCommand = new RelayCommand(DeleteSelected, () => Selected is not null);
        TogglePinCommand = new RelayCommand(TogglePin, () => Selected is not null);
        ClearSearchCommand = new RelayCommand(() => SearchText = string.Empty);
        _disarmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _disarmTimer.Tick += (_, _) =>
        {
            _disarmTimer.Stop();
            if (Selected is not null) Selected.DeleteArmed = false;
        };
        Refresh();
        Selected = Notes.FirstOrDefault();
    }

    public NotesStore Store { get; }
    public ObservableCollection<NoteItemViewModel> Notes { get; } = new();

    public RelayCommand NewNoteCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand TogglePinCommand { get; }
    public RelayCommand ClearSearchCommand { get; }

    /// <summary>Asks the view to put the caret in the editor.</summary>
    public event EventHandler? FocusEditorRequested;

    public bool HasNotes => Notes.Count > 0;
    public bool IsEmptyState => Notes.Count == 0;
    public bool HasSelection => Selected is not null;
    public bool HasSearch => !string.IsNullOrEmpty(_searchText);
    public string EmptyText => HasSearch ? "Nenhuma nota encontrada" : "Nenhuma nota ainda";

    public NoteItemViewModel? Selected
    {
        get => _selected;
        set
        {
            if (_refreshing) return; // the list is being rebuilt; keep the current selection
            var previous = _selected;
            if (!Set(ref _selected, value)) return;
            if (previous is not null)
            {
                previous.DeleteArmed = false;
                DiscardIfEmpty(previous);
            }
            Raise(nameof(HasSelection));
            DeleteCommand.RaiseCanExecuteChanged();
            TogglePinCommand.RaiseCanExecuteChanged();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value ?? string.Empty)) return;
            Raise(nameof(HasSearch));
            Refresh();
        }
    }

    public NoteItemViewModel CreateNote(string body = "")
    {
        if (HasSearch) _searchText = string.Empty;
        Raise(nameof(SearchText));
        Raise(nameof(HasSearch));
        var note = Store.Create(body: body);
        ScheduleSave();
        Refresh();
        Selected = Get(note);
        FocusEditorRequested?.Invoke(this, EventArgs.Empty);
        return Selected!;
    }

    public void Refresh()
    {
        var keep = _selected;
        var list = Store.Search(_searchText);
        _refreshing = true;
        try
        {
            Notes.Clear();
            foreach (var note in list)
            {
                var vm = Get(note);
                vm.RefreshDisplay();
                Notes.Add(vm);
            }
        }
        finally
        {
            _refreshing = false;
        }
        _selected = keep is not null && Store.Find(keep.Id) is not null ? keep : null;
        Raise(nameof(Selected));
        Raise(nameof(HasNotes));
        Raise(nameof(IsEmptyState));
        Raise(nameof(EmptyText));
        Raise(nameof(HasSelection));
    }

    public void ScheduleSave() => _saveDebouncer.Run(SaveNow);

    /// <summary>Raised after pending edits were written to disk (drives the "Salvo" badge).</summary>
    public event EventHandler? Saved;

    public void SaveNow()
    {
        try
        {
            if (!Store.IsDirty) return;
            Store.Save();
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Log.Error("Failed to save notes.", ex);
        }
    }

    /// <summary>Called when the panel closes: drop empty drafts and persist.</summary>
    public void OnPanelClosed()
    {
        if (_selected is not null && _selected.Note.IsEmpty)
        {
            var empty = _selected;
            _selected = null;
            DiscardIfEmpty(empty);
            Raise(nameof(Selected));
        }
        _saveDebouncer.Flush();
        SaveNow();
    }

    private void DeleteSelected()
    {
        var item = Selected;
        if (item is null) return;
        if (!item.DeleteArmed && !item.Note.IsEmpty)
        {
            item.DeleteArmed = true; // first click arms, second click confirms
            _disarmTimer.Stop();
            _disarmTimer.Start();
            return;
        }
        var index = Notes.IndexOf(item);
        Store.Delete(item.Id);
        _cache.Remove(item.Id);
        _selected = null;
        ScheduleSave();
        Refresh();
        Selected = Notes.Count == 0 ? null : Notes[Math.Clamp(index, 0, Notes.Count - 1)];
    }

    private void TogglePin()
    {
        if (Selected is null) return;
        Store.SetPinned(Selected.Id, !Selected.Pinned);
        ScheduleSave();
        Refresh();
    }

    private void DiscardIfEmpty(NoteItemViewModel item)
    {
        if (!item.Note.IsEmpty || Store.Find(item.Id) is null) return;
        Store.Delete(item.Id);
        _cache.Remove(item.Id);
        ScheduleSave();
        Notes.Remove(item);
        Raise(nameof(HasNotes));
        Raise(nameof(IsEmptyState));
    }

    private NoteItemViewModel Get(Note note)
    {
        if (!_cache.TryGetValue(note.Id, out var vm))
        {
            vm = new NoteItemViewModel(this, note);
            _cache[note.Id] = vm;
        }
        return vm;
    }
}
