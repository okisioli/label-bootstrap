namespace LabelBootstrap.Models;

internal sealed record LabelPreset(LabelPresetEntry[] Labels, bool ForceLowercase = true, bool ForceHyphens = true)
{
    public LabelPresetEntry[] EffectiveLabels() => Labels.Select(label =>
    {
        var name = ForceHyphens ? LabelName.Hyphenate(label.Name) : label.Name;
        return label with { Name = ForceLowercase ? name.ToLowerInvariant() : name };
    }).ToArray();
}
