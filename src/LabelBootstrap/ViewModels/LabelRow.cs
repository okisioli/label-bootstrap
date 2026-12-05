using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LabelBootstrap.Models;

namespace LabelBootstrap.ViewModels;

public sealed class LabelRow : ObservableObject
{
    private static readonly IBrush AddBrush = new SolidColorBrush(Color.Parse("#ADE5BF"));
    private static readonly IBrush RemoveBrush = new SolidColorBrush(Color.Parse("#F5B4BA"));
    private static readonly IBrush ModifyBrush = new SolidColorBrush(Color.Parse("#F6D878"));
    private static readonly IBrush UnchangedBrush = new SolidColorBrush(Color.Parse("#E1E3E5"));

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
