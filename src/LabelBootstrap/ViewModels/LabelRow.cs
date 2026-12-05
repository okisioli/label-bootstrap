using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LabelBootstrap.Models;

namespace LabelBootstrap.ViewModels;

public sealed class LabelRow : ObservableObject
{
    private static readonly IBrush AddBrush = new SolidColorBrush(Color.Parse("#008F45"));
    private static readonly IBrush RemoveBrush = new SolidColorBrush(Color.Parse("#E3424F"));
    private static readonly IBrush ModifyBrush = new SolidColorBrush(Color.Parse("#9C7900"));
    private static readonly IBrush UnchangedBrush = new SolidColorBrush(Color.Parse("#7E7E7E"));

    private LabelOperation? operation;

    internal LabelRow(LabelPresetEntry entry, bool fromRepository = false)
    {
        if (fromRepository)
            RepositoryEntry = entry;
        else
            PresetEntry = entry;
    }

    internal LabelPresetEntry? PresetEntry { get; private set; }
    internal LabelPresetEntry? RepositoryEntry { get; private set; }
    private LabelPresetEntry Entry => PresetEntry ?? RepositoryEntry!;
    internal bool IsNew => PresetEntry is { Name.Length: 0 };

    public bool CanEdit => PresetEntry is not null;
    public string Name => Entry.Name;
    public string DisplayName => CanEdit ? LabelName.Format(Name) : Name;
    public string Description => Entry.Description ?? "";
    public Color Color => Color.Parse(Hex);
    public IBrush Swatch => new SolidColorBrush(Color);
    public IBrush SelectionForeground
    {
        get
        {
            var color = Color;
            var luminance = 0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);
            // Black and white have equal WCAG contrast at this relative luminance.
            return luminance >= 0.1791287847 ? Brushes.Black : Brushes.White;
        }
    }

    public string Hex => $"#{Entry.Color.ToUpperInvariant()}";
    public string? Operation => operation?.ToString();
    public IBrush OperationBrush => operation switch
    {
        LabelOperation.Add => AddBrush,
        LabelOperation.Remove => RemoveBrush,
        LabelOperation.Modify => ModifyBrush,
        LabelOperation.Unchanged => UnchangedBrush,
        _ => Brushes.Transparent
    };

    private static double Linearize(byte channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    internal void Update(LabelPresetEntry entry)
    {
        PresetEntry = entry;
        OnPropertyChanged(new PropertyChangedEventArgs(null));
    }

    internal void SetPreview(LabelPresetEntry? repositoryEntry, LabelOperation? nextOperation)
    {
        RepositoryEntry = repositoryEntry;
        if (SetProperty(ref operation, nextOperation, nameof(Operation)))
            OnPropertyChanged(nameof(OperationBrush));
    }
}
