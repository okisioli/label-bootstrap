using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LabelBootstrap.Models;

namespace LabelBootstrap.ViewModels;

public sealed record LabelOperationChoice(string Name, IBrush Brush, bool AppliesChange);

public sealed class LabelRow : ObservableObject
{
    private static readonly IBrush AddBrush = new SolidColorBrush(Color.Parse("#008F45"));
    private static readonly IBrush RemoveBrush = new SolidColorBrush(Color.Parse("#E3424F"));
    private static readonly IBrush ModifyBrush = new SolidColorBrush(Color.Parse("#9C7900"));
    private static readonly IBrush UnchangedBrush = new SolidColorBrush(Color.Parse("#7E7E7E"));

    private LabelPresetEntry entry;
    private LabelOperationChoice? selectedOperation;

    internal LabelRow(LabelPresetEntry entry)
    {
        this.entry = entry;
        CanEdit = true;
    }

    internal LabelRow(LabelChange change, bool useProposedOperation = true)
    {
        entry = change.Desired ?? change.Current!;
        Change = change;
        OperationChoices = change.Operation switch
        {
            LabelOperation.Add => [new("Add", AddBrush, true), new("Skip", UnchangedBrush, false)],
            LabelOperation.Remove => [new("Remove", RemoveBrush, true), new("Keep", UnchangedBrush, false)],
            LabelOperation.Modify => [new("Modify", ModifyBrush, true), new("Keep", UnchangedBrush, false)],
            _ => []
        };
        if (HasOperationChoices)
            selectedOperation = OperationChoices[useProposedOperation ? 0 : 1];
    }

    internal LabelPresetEntry Entry => entry;
    internal LabelChange? Change { get; }
    internal LabelPresetEntry? SavedEntry { get; set; }
    internal bool IsNew => string.IsNullOrEmpty(Name);

    public bool CanEdit { get; }
    public string Name => Entry.Name;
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
    public IBrush UnchangedOperationBrush => UnchangedBrush;
    public IReadOnlyList<LabelOperationChoice> OperationChoices { get; } = [];
    public bool HasOperationChoices => OperationChoices.Count > 0;
    public LabelOperationChoice? SelectedOperation
    {
        get => selectedOperation;
        set
        {
            if (value is not null && OperationChoices.Contains(value))
                SetProperty(ref selectedOperation, value);
        }
    }

    private static double Linearize(byte channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    internal void Update(LabelPresetEntry entry)
    {
        this.entry = entry;
        OnPropertyChanged(new PropertyChangedEventArgs(null));
    }
}
