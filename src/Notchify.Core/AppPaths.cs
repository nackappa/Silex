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
}
