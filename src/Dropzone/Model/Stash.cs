namespace Dropzone.Model;

/// <summary>
/// Folder for content that has no file of its own: pasted images, browser drags, generated ZIPs.
/// Dropped files are never copied here; the shelf only remembers where they are.
/// </summary>
public static class Stash
{
    public static string DataDir { get; private set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dropzone");

    public static string Root => Path.Combine(DataDir, "stash");

    public static void UseDataDir(string dir) => DataDir = Path.GetFullPath(dir);

    public static bool Owns(string path) =>
        path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns a fresh path that keeps the given display name.</summary>
    public static string NewFile(string name)
    {
        var dir = Path.Combine(Root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, SafeName(name));
    }

    public static string SafeName(string name, string fallback = "Item")
    {
        var bad = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => Array.IndexOf(bad, c) >= 0 ? '_' : c).ToArray();
        var clean = new string(chars).TrimEnd('.', ' ');
        if (clean.Length > 120)
        {
            var ext = Path.GetExtension(clean);
            if (ext.Length > 12) ext = "";
            clean = clean[..(120 - ext.Length)].TrimEnd('.', ' ') + ext;
        }
        return clean.Length == 0 ? fallback : clean;
    }

    /// <summary>Deletes stash folders that no saved item points to any more.</summary>
    public static void Sweep(IEnumerable<string> pathsInUse)
    {
        if (!Directory.Exists(Root)) return;
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pathsInUse)
            if (Owns(p)) keep.Add(p[(Root.Length + 1)..].Split(Path.DirectorySeparatorChar)[0]);

        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var name = Path.GetFileName(dir);
            if (keep.Contains(name) || !Guid.TryParseExact(name, "N", out _)) continue;
            try { Directory.Delete(dir, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* In use; next start. */ }
        }
    }
}
