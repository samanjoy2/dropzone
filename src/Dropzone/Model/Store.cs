using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;

namespace Dropzone.Model;

public enum Dock { None, Left, Right }
public enum ThemeChoice { System, Dark, Light }

/// <summary>A record, so a snapshot for saving is just <c>settings with { }</c>.</summary>
public sealed record Settings
{
    // Position
    public Dock Dock { get; set; } = Dock.Right;
    /// <summary>Vertical middle of a docked shelf, as a fraction of the work area.</summary>
    public double DockY { get; set; } = 0.5;
    /// <summary>Top-left of the panel in physical pixels. Also tells which monitor a docked shelf is on.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    public double Width { get; set; } = 340;
    public double Height { get; set; } = 480;
    public bool OnTop { get; set; } = true;

    // Appearance
    public ThemeChoice Theme { get; set; } = ThemeChoice.Dark;
    public string DarkBackground { get; set; } = "#070708";
    public string LightBackground { get; set; } = "#FAF8F4";
    /// <summary>Null: the active shelf's colour. "windows": the system accent. Otherwise a hex colour.</summary>
    public string? Accent { get; set; }
    public double Glow { get; set; } = 0.35;
    public double Corner { get; set; } = 18;
    public double Opacity { get; set; } = 0.98;
    public double Scale { get; set; } = 1;
    public double RowHeight { get; set; } = 58;
    /// <summary>Animation speed; 0 turns motion off.</summary>
    public double Speed { get; set; } = 1;
    public bool GridView { get; set; }
    public bool ShowCategories { get; set; } = true;
    public bool ShowCount { get; set; } = true;

    // Behaviour
    public bool AutoHide { get; set; } = true;
    public int HideDelay { get; set; } = 650;
    /// <summary>Off: the tab opens on a click or when something is dragged to it, not when the pointer passes.</summary>
    public bool OpenOnHover { get; set; }
    public bool HideInFullscreen { get; set; } = true;
    public bool CaptureClipboard { get; set; }
    public bool RemoveAfterDrag { get; set; }
    public bool ShakeToSummon { get; set; } = true;
    /// <summary>Ctrl+Shift+Space.</summary>
    public int HotkeyModifiers { get; set; } = 0x0002 | 0x0004;
    public int HotkeyKey { get; set; } = 0x20;

    /// <summary>Pulls hand-edited or outdated values back into the range the app supports.</summary>
    public void Repair()
    {
        static double In(double v, double min, double max, double fallback) => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        DockY = In(DockY, 0, 1, 0.5);
        Width = In(Width, 300, 620, 340);
        Height = In(Height, 320, 900, 480);
        Glow = In(Glow, 0, 1, 0.35);
        Corner = In(Corner, 0, 28, 18);
        Opacity = In(Opacity, 0.7, 1, 0.98);
        Scale = In(Scale, 0.8, 1.5, 1);
        RowHeight = In(RowHeight, 44, 90, 58);
        Speed = In(Speed, 0, 3, 1);
        HideDelay = Math.Clamp(HideDelay, 100, 60_000);
    }
}

public sealed class ItemRecord
{
    public string Id { get; set; } = "";
    public ItemKind Kind { get; set; }
    public string? Path { get; set; }
    public string? Text { get; set; }
    public string Title { get; set; } = "";
    public DateTime AddedUtc { get; set; }
    public long Size { get; set; } = -1;
}

public sealed class ShelfRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";
    public List<ItemRecord> Items { get; set; } = [];
}

public sealed class StateFile
{
    public int Version { get; set; } = 1;
    public Settings Settings { get; set; } = new();
    public string? ActiveShelf { get; set; }
    public List<ShelfRecord> Shelves { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(StateFile))]
internal sealed partial class StateJson : JsonSerializerContext;

/// <summary>Loads and saves everything in one JSON file. Writes are debounced and atomic.</summary>
public sealed class Store
{
    private readonly Func<StateFile> _snapshot;
    private readonly DispatcherTimer _debounce;
    private readonly Lock _writeLock = new();
    private long _version, _written;

    public Store(Func<StateFile> snapshot)
    {
        _snapshot = snapshot;
        _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            var state = _snapshot();
            long version = ++_version;
            Task.Run(() => TryWrite(state, version));
        };
    }

    private static string FilePath => Path.Combine(Stash.DataDir, "state.json");

    /// <summary>Null when there is no usable file. <paramref name="damaged"/> is set if one existed but could not be read.</summary>
    public static StateFile? Load(out bool damaged)
    {
        damaged = false;
        if (!File.Exists(FilePath)) return null;
        try
        {
            using var stream = File.OpenRead(FilePath);
            var state = JsonSerializer.Deserialize(stream, StateJson.Default.StateFile);
            if (state is not null) return state;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }

        damaged = true;
        try { File.Copy(FilePath, FilePath + ".damaged", true); } catch (IOException) { }
        return null;
    }

    public void Touch()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    public void Flush()
    {
        _debounce.Stop();
        TryWrite(_snapshot(), ++_version);
    }

    private void TryWrite(StateFile state, long version)
    {
        lock (_writeLock)
        {
            if (version < _written) return; // A newer snapshot is already on disk.
            try
            {
                Directory.CreateDirectory(Stash.DataDir);
                var temp = FilePath + ".tmp";
                using (var stream = File.Create(temp))
                    JsonSerializer.Serialize(stream, state, StateJson.Default.StateFile);
                File.Move(temp, FilePath, true);
                _written = version;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.WriteLine($"Dropzone could not save: {ex.Message}");
            }
        }
    }
}
