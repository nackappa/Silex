namespace Silex.Core;

/// <summary>Where Silex keeps its data (%APPDATA%\Silex by default).</summary>
public static class AppPaths
{
    /// <summary>Set SILEX_DATA_DIR to relocate all data (portable mode / tests).</summary>
    public const string OverrideVariable = "SILEX_DATA_DIR";

    /// <summary>The app was called Notchify up to version 1.4.2.</summary>
    public const string LegacyName = "Notchify";
    public const string LegacyOverrideVariable = "NOTCHIFY_DATA_DIR";

    private static string? Override
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable(OverrideVariable);
            if (string.IsNullOrWhiteSpace(custom)) custom = Environment.GetEnvironmentVariable(LegacyOverrideVariable);
            return string.IsNullOrWhiteSpace(custom) ? null : custom;
        }
    }

    public static string DataDirectory
    {
        get
        {
            var custom = Override;
            var dir = !string.IsNullOrWhiteSpace(custom)
                ? custom
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Silex");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string NotesFile => Path.Combine(DataDirectory, "notes.json");
    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>
    /// Large downloaded files (the local AI model). Kept in %LOCALAPPDATA% (not roaming) so they
    /// never sync across machines; follows SILEX_DATA_DIR when that override is set.
    /// </summary>
    public static string ModelsDirectory
    {
        get
        {
            var custom = Override;
            var dir = !string.IsNullOrWhiteSpace(custom)
                ? Path.Combine(custom, "models")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Silex", "models");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>
    /// One-time move of the folders used while the app was called Notchify:
    /// %APPDATA%\Notchify (settings, notes, logs) and %LOCALAPPDATA%\Notchify (AI and voice
    /// models). A move on the same disk is instant and needs no extra space. Must run before
    /// anything creates the new folders. Returns what happened, for the log.
    /// </summary>
    public static IReadOnlyList<string> MigrateFromLegacyName()
    {
        var notes = new List<string>();
        if (Override is not null) return notes;
        foreach (var root in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
        {
            var baseDir = Environment.GetFolderPath(root);
            var from = Path.Combine(baseDir, LegacyName);
            var to = Path.Combine(baseDir, "Silex");
            try
            {
                MoveTree(from, to, notes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notes.Add($"Could not move {from}: {ex.Message}");
            }
        }
        return notes;
    }

    /// <summary>Moves <paramref name="from"/> into <paramref name="to"/>, merging when the target already exists.</summary>
    public static void MoveTree(string from, string to, List<string> notes)
    {
        if (!Directory.Exists(from)) return;
        if (!Directory.Exists(to))
        {
            Directory.Move(from, to);
            notes.Add($"Moved {from} to {to}.");
            return;
        }
        // Target exists (e.g. created by a newer run): move over what it does not have yet.
        foreach (var file in Directory.GetFiles(from))
        {
            var dest = Path.Combine(to, Path.GetFileName(file));
            if (!File.Exists(dest)) File.Move(file, dest);
        }
        foreach (var dir in Directory.GetDirectories(from))
            MoveTree(dir, Path.Combine(to, Path.GetFileName(dir)), notes);
        if (!Directory.EnumerateFileSystemEntries(from).Any()) Directory.Delete(from);
        notes.Add($"Merged {from} into {to}.");
    }
}
