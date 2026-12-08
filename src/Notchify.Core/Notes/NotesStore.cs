using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Notchify.Core.Storage;
using Notchify.Core.Timing;

namespace Notchify.Core.Notes;

public sealed class Note
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool Pinned { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Title shown in lists: explicit title, else first line of the body.</summary>
    [JsonIgnore]
    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) return Title.Trim();
            var firstLine = Body.Split('\n', 2)[0].Trim();
            if (firstLine.Length > 60) firstLine = firstLine[..60] + "…";
            return firstLine.Length > 0 ? firstLine : "Nova nota";
        }
    }

    [JsonIgnore]
    public string Preview
    {
        get
        {
            var text = string.IsNullOrWhiteSpace(Title) ? string.Join(' ', Body.Split('\n').Skip(1)) : Body;
            text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return text.Length > 80 ? text[..80] + "…" : text;
        }
    }

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Body);
}

public sealed class NotesDocument
{
    public int Version { get; set; } = 1;
    public List<Note> Notes { get; set; } = new();
}

/// <summary>
/// In-memory notes collection backed by a JSON file. Ordering: pinned first, then most
/// recently edited. Search ignores case and accents ("acao" finds "Ação").
/// </summary>
public sealed class NotesStore
{
    private readonly JsonFileStore<NotesDocument> _file;
    private readonly IClock _clock;
    private readonly List<Note> _notes = new();

    public NotesStore(string filePath, IClock? clock = null)
    {
        _file = new JsonFileStore<NotesDocument>(filePath);
        _clock = clock ?? SystemClock.Instance;
    }

    public event EventHandler? Changed;

    public bool IsDirty { get; private set; }

    public IReadOnlyList<Note> All => Sorted(_notes);

    public void Load()
    {
        var doc = _file.Load();
        _notes.Clear();
        _notes.AddRange(doc.Notes.Where(n => n is not null));
        IsDirty = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Save()
    {
        _file.Save(new NotesDocument { Notes = _notes.ToList() });
        IsDirty = false;
    }

    public void SaveIfDirty()
    {
        if (IsDirty) Save();
    }

    public Note? Find(Guid id) => _notes.FirstOrDefault(n => n.Id == id);

    public Note Create(string title = "", string body = "")
    {
        var now = _clock.Now;
        var note = new Note { Title = title, Body = body, CreatedAt = now, UpdatedAt = now };
        _notes.Add(note);
        MarkChanged();
        return note;
    }

    public bool Update(Guid id, string? title = null, string? body = null)
    {
        var note = Find(id);
        if (note is null) return false;
        var changed = false;
        if (title is not null && title != note.Title) { note.Title = title; changed = true; }
        if (body is not null && body != note.Body) { note.Body = body; changed = true; }
        if (!changed) return false;
        note.UpdatedAt = _clock.Now;
        MarkChanged();
        return true;
    }

    public bool SetPinned(Guid id, bool pinned)
    {
        var note = Find(id);
        if (note is null || note.Pinned == pinned) return false;
        note.Pinned = pinned;
        MarkChanged();
        return true;
    }

    public bool Delete(Guid id)
    {
        var removed = _notes.RemoveAll(n => n.Id == id) > 0;
        if (removed) MarkChanged();
        return removed;
    }

    public IReadOnlyList<Note> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return All;
        var terms = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Sorted(_notes.Where(n =>
        {
            var haystack = Normalize(n.Title + " " + n.Body);
            return terms.All(haystack.Contains);
        }));
    }

    public static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static IReadOnlyList<Note> Sorted(IEnumerable<Note> notes) =>
        notes.OrderByDescending(n => n.Pinned).ThenByDescending(n => n.UpdatedAt).ToList();

    private void MarkChanged()
    {
        IsDirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
