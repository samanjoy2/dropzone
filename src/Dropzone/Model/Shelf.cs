using System.Collections.ObjectModel;
using System.Windows.Media;

namespace Dropzone.Model;

public sealed class Shelf : Observable
{
    private string _name = "";
    private string _color = UI.Theme.Accents[0].Hex;
    private bool _active, _renaming;

    public Shelf() => Items.CollectionChanged += (_, _) => Raise(nameof(Count));

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get => _name; set => Set(ref _name, value); }
    /// <summary>Hex colour. Anything unreadable falls back to the first ready-made one.</summary>
    public string Color { get => _color; set { if (Set(ref _color, UI.Theme.TryParse(value) is null ? UI.Theme.Accents[0].Hex : value)) Raise(nameof(Brush)); } }
    public ObservableCollection<ShelfItem> Items { get; } = [];
    public int Count => Items.Count;
    public Brush Brush => UI.Theme.BrushOf(Color);

    public bool IsActive { get => _active; set => Set(ref _active, value); }
    public bool IsRenaming { get => _renaming; set => Set(ref _renaming, value); }
}
