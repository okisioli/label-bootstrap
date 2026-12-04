namespace LabelBootstrap.Models;

internal sealed record LabelPreset(LabelPresetEntry[] Labels, bool ForceLowercase = true)
{
    public LabelPresetEntry[] EffectiveLabels() => ForceLowercase
        ? Labels.Select(label => label with { Name = label.Name.ToLowerInvariant() }).ToArray()
        : Labels;
}
