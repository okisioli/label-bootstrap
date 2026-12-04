namespace LabelBootstrap.Models;

internal sealed record LabelPreset(LabelPresetEntry[] Labels, bool ForceLowercase = true, bool ForceHyphens = true)
{
    public LabelPresetEntry[] EffectiveLabels() => Labels.Select(label =>
        label with { Name = LabelName.Format(label.Name, ForceLowercase, ForceHyphens) }).ToArray();
}
