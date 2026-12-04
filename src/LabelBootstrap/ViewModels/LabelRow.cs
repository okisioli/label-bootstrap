using System.ComponentModel;
using Avalonia.Media;
using LabelBootstrap.Models;

namespace LabelBootstrap.ViewModels;

public sealed class LabelRow : INotifyPropertyChanged
{
    internal LabelRow(LabelPresetEntry entry) => Entry = entry;

    public event PropertyChangedEventHandler? PropertyChanged;

    internal LabelPresetEntry Entry { get; private set; }
    internal bool IsNew => Entry.Name.Length == 0;

    public string Name => Entry.Name;
    public string DisplayName => LabelName.Format(Name);
    public string Description => Entry.Description ?? "";
    public Color Color => Color.Parse(Hex);
    public IBrush Swatch => new SolidColorBrush(Color);
    public string Hex => $"#{Entry.Color.ToUpperInvariant()}";

    internal void Update(LabelPresetEntry entry)
    {
        Entry = entry;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
