using System.Text.Json;
using System.Text.Json.Serialization;
using Notchify.Core.Diagnostics;

namespace Notchify.Core.Storage;

/// <summary>
/// Loads and saves a JSON document atomically (write to a temp file, then replace),
/// so a crash or power loss never leaves a half-written file. A corrupt file is moved
/// aside instead of being overwritten, preserving the user's data for recovery.
/// </summary>
public sealed class JsonFileStore<T> where T : class, new()
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();

    public JsonFileStore(string path)
    {
        FilePath = path;
    }

    public string FilePath { get; }

    public T Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(FilePath)) return new T();
                var json = File.ReadAllText(FilePath);
                if (string.IsNullOrWhiteSpace(json)) return new T();
                return JsonSerializer.Deserialize<T>(json, Options) ?? new T();
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                var backup = $"{FilePath}.corrupt-{DateTime.Now:yyyyMMddHHmmss}";
                Log.Error($"Corrupt data file '{FilePath}', moved to '{backup}'.", ex);
                try { File.Move(FilePath, backup, overwrite: true); } catch { /* ignore */ }
                return new T();
            }
        }
    }

    public void Save(T value)
    {
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = FilePath + ".tmp";
            var json = JsonSerializer.Serialize(value, Options);
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, overwrite: true);
        }
    }
}
