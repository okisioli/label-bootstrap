using Avalonia.Media;
using LabelBootstrap.Models;

namespace LabelBootstrap.ViewModels;

public sealed class LabelRow
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public Color Color { get; set; } = Colors.Gray;

    public IBrush Swatch => new SolidColorBrush(Color);
    public string Hex => $"#{Color.R:X2}{Color.G:X2}{Color.B:X2}";

    internal static LabelRow FromPreset(LabelPresetEntry label) => new()
    {
        Name = label.Name,
        Description = label.Description ?? "",
        Color = Avalonia.Media.Color.Parse("#" + label.Color)
    };

    internal LabelPresetEntry ToPreset() => new(Name.Trim(), Hex[1..], Description.Trim());
}
