using Silex.Core;

namespace Silex.Tests;

public class MigrationTests
{
    private static string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "silex-mig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void Old_folder_is_moved_when_the_new_one_does_not_exist()
    {
        var root = NewDir();
        var from = Path.Combine(root, "Notchify");
        Directory.CreateDirectory(Path.Combine(from, "logs"));
        File.WriteAllText(Path.Combine(from, "notes.json"), "minhas notas");
        var to = Path.Combine(root, "Silex");
        var notes = new List<string>();

        AppPaths.MoveTree(from, to, notes);

        Assert.False(Directory.Exists(from));
        Assert.Equal("minhas notas", File.ReadAllText(Path.Combine(to, "notes.json")));
        Assert.True(Directory.Exists(Path.Combine(to, "logs")));
        Directory.Delete(root, true);
    }

    [Fact]
    public void Existing_new_folder_is_merged_without_overwriting()
    {
        var root = NewDir();
        var from = Path.Combine(root, "Notchify");
        var to = Path.Combine(root, "Silex");
        Directory.CreateDirectory(Path.Combine(from, "models", "voice"));
        File.WriteAllText(Path.Combine(from, "notes.json"), "antigas");
        File.WriteAllText(Path.Combine(from, "settings.json"), "config antiga");
        File.WriteAllText(Path.Combine(from, "models", "voice", "x.onnx"), "modelo");
        Directory.CreateDirectory(Path.Combine(to, "logs"));          // e.g. created by the log first
        File.WriteAllText(Path.Combine(to, "settings.json"), "config nova");

        AppPaths.MoveTree(from, to, new List<string>());

        Assert.Equal("antigas", File.ReadAllText(Path.Combine(to, "notes.json")));
        Assert.Equal("config nova", File.ReadAllText(Path.Combine(to, "settings.json"))); // newer wins
        Assert.Equal("modelo", File.ReadAllText(Path.Combine(to, "models", "voice", "x.onnx")));
        Directory.Delete(root, true);
    }

    [Fact]
    public void Missing_old_folder_is_a_no_op()
    {
        var root = NewDir();
        var notes = new List<string>();
        AppPaths.MoveTree(Path.Combine(root, "Notchify"), Path.Combine(root, "Silex"), notes);
        Assert.Empty(notes);
        Assert.False(Directory.Exists(Path.Combine(root, "Silex")));
        Directory.Delete(root, true);
    }
}
