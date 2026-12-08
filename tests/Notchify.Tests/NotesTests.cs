using Notchify.Core.Notes;
using Notchify.Core.Timing;

namespace Notchify.Tests;

public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "notchify-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }
    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { /* ignore */ }
    }
}

public class NotesTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ManualClock _clock = new();

    public void Dispose() => _dir.Dispose();

    private NotesStore NewStore() => new(_dir.File("notes.json"), _clock);

    [Fact]
    public void Create_edit_delete()
    {
        var store = NewStore();
        var note = store.Create("Compras", "leite");
        Assert.Single(store.All);
        Assert.True(store.Update(note.Id, body: "leite\npão"));
        Assert.Equal("leite\npão", store.Find(note.Id)!.Body);
        Assert.True(store.Delete(note.Id));
        Assert.Empty(store.All);
        Assert.False(store.Delete(note.Id));
    }

    [Fact]
    public void Notes_persist_across_restarts()
    {
        var store = NewStore();
        var a = store.Create("Senha do Wi-Fi", "na geladeira");
        store.SetPinned(a.Id, true);
        store.Create(body: "Ligar para o João");
        store.Save();

        var reopened = NewStore();
        reopened.Load();
        Assert.Equal(2, reopened.All.Count);
        var loaded = reopened.Find(a.Id)!;
        Assert.Equal("Senha do Wi-Fi", loaded.Title);
        Assert.True(loaded.Pinned);
    }

    [Fact]
    public void Editing_updates_the_last_edited_time_and_order()
    {
        var store = NewStore();
        var first = store.Create("primeira");
        _clock.Advance(TimeSpan.FromMinutes(5));
        var second = store.Create("segunda");
        Assert.Equal(second.Id, store.All[0].Id);

        _clock.Advance(TimeSpan.FromMinutes(5));
        store.Update(first.Id, body: "editada");
        Assert.Equal(first.Id, store.All[0].Id);
        Assert.Equal(_clock.Now, store.Find(first.Id)!.UpdatedAt);
    }

    [Fact]
    public void Unchanged_update_does_not_touch_timestamp()
    {
        var store = NewStore();
        var note = store.Create("x", "y");
        var stamp = note.UpdatedAt;
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.False(store.Update(note.Id, title: "x", body: "y"));
        Assert.Equal(stamp, note.UpdatedAt);
    }

    [Fact]
    public void Pinned_notes_come_first()
    {
        var store = NewStore();
        var old = store.Create("antiga");
        _clock.Advance(TimeSpan.FromMinutes(1));
        store.Create("nova");
        store.SetPinned(old.Id, true);
        Assert.Equal(old.Id, store.All[0].Id);
    }

    [Fact]
    public void Search_ignores_case_and_accents_and_matches_all_terms()
    {
        var store = NewStore();
        store.Create("Reunião", "Discutir orçamento do projeto");
        store.Create("Mercado", "Comprar maçã e café");

        Assert.Single(store.Search("REUNIAO"));
        Assert.Single(store.Search("orcamento projeto"));
        Assert.Single(store.Search("maca cafe"));
        Assert.Empty(store.Search("maca reuniao"));
        Assert.Equal(2, store.Search("  ").Count);
    }

    [Fact]
    public void Display_title_falls_back_to_first_line()
    {
        var note = new Note { Body = "Primeira linha\nsegunda" };
        Assert.Equal("Primeira linha", note.DisplayTitle);
        Assert.Equal("Nova nota", new Note().DisplayTitle);
        Assert.True(new Note().IsEmpty);
    }

    [Fact]
    public void Corrupt_file_is_preserved_and_store_starts_empty()
    {
        var path = _dir.File("notes.json");
        File.WriteAllText(path, "{ this is not json");
        var store = new NotesStore(path, _clock);
        store.Load();
        Assert.Empty(store.All);
        Assert.Contains(Directory.GetFiles(_dir.Path), f => f.Contains(".corrupt-"));
    }

    [Fact]
    public void Dirty_flag_tracks_unsaved_changes()
    {
        var store = NewStore();
        Assert.False(store.IsDirty);
        store.Create("a");
        Assert.True(store.IsDirty);
        store.SaveIfDirty();
        Assert.False(store.IsDirty);
        Assert.True(File.Exists(_dir.File("notes.json")));
    }
}
