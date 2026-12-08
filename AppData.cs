using System;
using System.IO;

namespace Amberpane;

/// <summary>
/// Where the app keeps its data. Nothing personal ever lives next to the exe: the
/// publish folder may be read-only (Program Files) and must stay disposable.
///
/// The legacy folder name is honoured once, by copying - never moving or deleting -
/// so a build of this app that follows an older installation starts with the same
/// preferences, pins, launcher sites and hidden items.
/// </summary>
public static class AppData
{
    public const string ProductName = "Amberpane";

    /// <summary>Folder name used by the app this one grew out of, if it exists.</summary>
    public const string LegacyProductName = "NectarWidget";

    private static string LocalAppData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>
    /// A data folder for this run only (`--fresh-profile &lt;dir&gt;`), so a test never touches
    /// the real preferences. Set before anything reads or writes the data folder.
    /// </summary>
    public static string? OverrideDir { get; set; }

    public static string Dir => OverrideDir is { Length: > 0 } custom
        ? Path.GetFullPath(custom)
        : Path.Combine(LocalAppData, ProductName);
    public static string LegacyDir => Path.Combine(LocalAppData, LegacyProductName);

    public static string PathOf(string fileName) => Path.Combine(Dir, fileName);

    /// <summary>
    /// Writes a file so a crash mid-write cannot leave a half file: the content lands in a
    /// temporary neighbour and is moved over the target in one step. Settings and
    /// preferences are small, so the cost is irrelevant and the guarantee is not.
    /// </summary>
    public static void WriteAtomic(string path, string content)
    {
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>
    /// First run only: if this app has no data folder yet but an older installation
    /// left one, copy its files across. The source is left untouched so the user can
    /// go back, and a marker file records where the data came from and when.
    /// </summary>
    public static bool MigrateLegacy()
    {
        if (Directory.Exists(Dir) || !Directory.Exists(LegacyDir)) return false;
        return Migrate(LegacyDir, Dir);
    }

    /// <summary>
    /// Copies every file from <paramref name="source"/> into <paramref name="target"/>,
    /// leaving the source untouched, then writes a marker that says where the data came
    /// from. Split out from <see cref="MigrateLegacy"/> so the behaviour can be tested
    /// against two throwaway folders instead of the user's real profile.
    /// </summary>
    public static bool Migrate(string source, string target)
    {
        try
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(source, file);
                var destination = Path.Combine(target, relative);
                var parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                try { File.Copy(file, destination, overwrite: false); } catch { }
            }

            File.WriteAllText(Path.Combine(target, "migrated-from.txt"),
                "Copied from " + source + " on " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "." +
                Environment.NewLine +
                "The original folder was left untouched. It can be deleted once this build looks right." +
                Environment.NewLine);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
