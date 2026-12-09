namespace Notchify.Core;

/// <summary>Where Notchify keeps its data (%APPDATA%\Notchify by default).</summary>
public static class AppPaths
{
    /// <summary>Set NOTCHIFY_DATA_DIR to relocate all data (portable mode / tests).</summary>
    public const string OverrideVariable = "NOTCHIFY_DATA_DIR";

    public static string DataDirectory
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable(OverrideVariable);
            var dir = !string.IsNullOrWhiteSpace(custom)
                ? custom
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Notchify");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string NotesFile => Path.Combine(DataDirectory, "notes.json");
    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>
    /// Large downloaded files (the local AI model). Kept in %LOCALAPPDATA% (not roaming) so they
    /// never sync across machines; follows NOTCHIFY_DATA_DIR when that override is set.
    /// </summary>
    public static string ModelsDirectory
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable(OverrideVariable);
            var dir = !string.IsNullOrWhiteSpace(custom)
                ? Path.Combine(custom, "models")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notchify", "models");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
