using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Dropzone.Model;
using Dropzone.UI;

namespace Dropzone;

public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _summon, _quit;
    private ShelfWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int data = Array.IndexOf(e.Args, "--data");
        if (data >= 0 && data + 1 < e.Args.Length) Stash.UseDataDir(e.Args[data + 1]);

        // One instance per data folder. Starting the app again just brings the shelf forward.
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Stash.DataDir.ToUpperInvariant())))[..16];
        _single = new Mutex(true, $@"Local\Dropzone.{id}", out bool first);
        _summon = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\Dropzone.{id}.Summon");
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\Dropzone.{id}.Quit");
        bool quit = e.Args.Contains("--quit"); // The setup program uses this to close the app before replacing it.
        if (!first || quit)
        {
            if (!quit) _summon.Set();
            else if (!first)
            {
                _quit.Set();
                try { _single.WaitOne(8000); } // Free once the other one has saved and gone.
                catch (AbandonedMutexException) { }
            }
            Shutdown();
            return;
        }

        var library = new Library();
        Theme.Apply(library.Settings);
        _window = new ShelfWindow(library, background: e.Args.Contains("--background"));
        ThreadPool.RegisterWaitForSingleObject(_summon, (_, _) => Dispatcher.BeginInvoke(() => _window?.Summon()), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => Dispatcher.BeginInvoke(() => _window?.Quit()), null, -1, true);
        SessionEnding += (_, _) => library.Flush();
        DispatcherUnhandledException += (_, args) => LogCrash(args.Exception, library);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
        Native.PdfPages.EndProcess(e.ApplicationExitCode);
    }

    /// <summary>Saves the shelves before the process goes down, and leaves a log to look at.</summary>
    private static void LogCrash(Exception error, Library library)
    {
        library.Flush();
        try { File.AppendAllText(Path.Combine(Stash.DataDir, "error.log"), $"{DateTime.Now:s} {error}\n\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
