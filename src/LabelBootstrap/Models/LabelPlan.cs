namespace LabelBootstrap.Models;

internal enum LabelOperation
{
    Add,
    Remove,
    Modify,
    Unchanged
}

internal sealed class LabelChange(LabelPresetEntry? desired, LabelPresetEntry? current)
{
    public LabelPresetEntry? Desired { get; } = desired;
    public LabelPresetEntry? Current { get; } = current;
    public Dictionary<string, string> Fields { get; } = Compare(desired, current);

    public LabelOperation Operation => Desired is null ? LabelOperation.Remove
        : Current is null ? LabelOperation.Add
        : Fields.Count > 0 ? LabelOperation.Modify
        : LabelOperation.Unchanged;

    private static Dictionary<string, string> Compare(LabelPresetEntry? desired, LabelPresetEntry? current)
    {
        var changes = new Dictionary<string, string>();
        if (desired is null || current is null)
            return changes;

        if (current.Name != desired.Name)
            changes.Add("new_name", desired.Name);
        if (!string.Equals(current.Color, desired.Color, StringComparison.OrdinalIgnoreCase))
            changes.Add("color", desired.Color);
        if ((current.Description ?? "") != (desired.Description ?? ""))
            changes.Add("description", desired.Description ?? "");

        return changes;
    }
}

internal sealed record LabelPlan(LabelChange[] Changes, string? Failure = null)
{
    public static LabelPlan Create(LabelPreset preset, IReadOnlyList<LabelPresetEntry> existing)
    {
        var desired = preset.EffectiveLabels();
        var desiredByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < desired.Length; index++)
        {
            // Match the entered name because lowercasing can hide camel-case word boundaries.
            foreach (var name in LabelName.MatchKeys(preset.Labels[index].Name))
            {
                if (!desiredByName.TryAdd(name, index))
                    return new([], $"The preset names “{desired[desiredByName[name]].Name}” and “{preset.Labels[index].Name}” are equivalent.");
            }
        }

        var matches = new LabelPresetEntry?[desired.Length];
        var extraLabels = new List<LabelChange>();
        foreach (var label in existing)
        {
            int? match = null;
            foreach (var name in LabelName.MatchKeys(label.Name))
            {
                if (!desiredByName.TryGetValue(name, out var candidate))
                    continue;

                if (match is { } previous && previous != candidate)
                    return new([], $"GitHub label “{label.Name}” matches both “{desired[previous].Name}” and “{desired[candidate].Name}” in the preset.");

                match = candidate;
            }

            if (match is not { } index)
                extraLabels.Add(new LabelChange(null, label));
            else if (matches[index] is { } previous)
                return new([], $"GitHub labels “{previous.Name}” and “{label.Name}” both match “{desired[index].Name}”.");
            else
                matches[index] = label;
        }

        // Add and update preset labels before deleting any repository-only labels.
        return new(desired.Select((label, index) => new LabelChange(label, matches[index]))
            .Concat(extraLabels).ToArray());
    }
}
