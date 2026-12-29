using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Dropzone.Model;

namespace Dropzone.Native;

/// <summary>Copy, move, ZIP and open. Copy and move use the Windows shell: native progress, conflict prompts and undo.</summary>
internal static class FileOps
{
    /// <summary>Gives every item a real file: links become .url files and text becomes .txt.</summary>
    public static string? Materialize(ShelfItem item)
    {
        switch (item.Kind)
        {
            case ItemKind.Text:
                var txt = Stash.NewFile(Stash.SafeName(item.Title, "Text") + ".txt");
                File.WriteAllText(txt, item.Text);
                return txt;
            case ItemKind.Link:
                var url = Stash.NewFile(Stash.SafeName(item.Title, "Link") + ".url");
                File.WriteAllText(url, $"[InternetShortcut]\r\nURL={item.Text}\r\n");
                return url;
            default:
                return item.Path is { } p && (File.Exists(p) || Directory.Exists(p)) ? p : null;
        }
    }

    /// <summary>Returns true when the shell finished everything and the user did not cancel.</summary>
    public static Task<bool> Transfer(IReadOnlyList<string> sources, string destination, bool move, nint owner)
    {
        var done = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            var op = new SHFILEOPSTRUCT
            {
                hwnd = owner,
                wFunc = move ? 1u : 2u,
                pFrom = string.Join('\0', sources.Select(Path.GetFullPath)) + "\0\0",
                pTo = Path.GetFullPath(destination) + "\0\0",
                fFlags = 0x0040 | 0x0200 // Allow undo; do not ask before creating folders.
            };
            int result = SHFileOperation(ref op);
            done.SetResult(result == 0 && op.fAnyOperationsAborted == 0);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>Compresses to <paramref name="target"/>. Unreadable files are skipped and counted, not fatal.</summary>
    public static int Zip(IReadOnlyList<string> sources, string target, IProgress<double>? progress, CancellationToken cancel)
    {
        var files = new List<(string Path, string Entry, long Size)>();
        var emptyFolders = new List<string>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint // Do not follow junctions into loops.
        };

        foreach (var source in sources)
        {
            var name = Path.GetFileName(source.TrimEnd('\\', '/'));
            if (name.Length == 0) name = "Drive";
            var root = Unique(name, used);
            if (Directory.Exists(source))
            {
                int before = files.Count;
                foreach (var file in new DirectoryInfo(source).EnumerateFiles("*", options))
                    files.Add((file.FullName, root + "/" + Path.GetRelativePath(source, file.FullName).Replace('\\', '/'), file.Length));
                if (files.Count == before) emptyFolders.Add(root + "/");
            }
            else if (File.Exists(source)) files.Add((source, root, new FileInfo(source).Length));
            else skipped++;
        }

        long total = Math.Max(1, files.Sum(f => f.Size)), written = 0;
        var buffer = new byte[256 * 1024];
        var clock = Stopwatch.StartNew();
        try
        {
            using var archive = new ZipArchive(File.Create(target), ZipArchiveMode.Create);
            foreach (var folder in emptyFolders) archive.CreateEntry(folder);
            foreach (var (path, entryName, _) in files)
            {
                cancel.ThrowIfCancellationRequested();
                FileStream input;
                try { input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; continue; }

                using (input)
                {
                    // Already-compressed formats gain nothing from a second pass.
                    var level = Categories.Of(ItemKind.File, path) is Category.Archives or Category.Media
                        ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                    var entry = archive.CreateEntry(entryName, level);
                    var time = File.GetLastWriteTime(path);
                    if (time.Year is >= 1980 and <= 2107) entry.LastWriteTime = time;
                    using var output = entry.Open();
                    int n;
                    while ((n = input.Read(buffer)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, n);
                        written += n;
                        if (clock.ElapsedMilliseconds < 33) continue;
                        clock.Restart();
                        progress?.Report(Math.Min(1, (double)written / total));
                    }
                }
            }
        }
        catch
        {
            try { File.Delete(target); } catch (IOException) { }
            throw;
        }
        progress?.Report(1);
        return skipped;
    }

    internal static string Unique(string name, HashSet<string> used)
    {
        if (used.Add(name)) return name;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int i = 2; ; i++)
        {
            var next = $"{stem} ({i}){ext}";
            if (used.Add(next)) return next;
        }
    }

    public static bool Open(string target)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException) { return false; }
    }

    public static void Reveal(string path)
    {
        using var p = Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public nint hwnd; public uint wFunc; public string pFrom, pTo; public ushort fFlags;
        public int fAnyOperationsAborted; public nint hNameMappings; public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}
