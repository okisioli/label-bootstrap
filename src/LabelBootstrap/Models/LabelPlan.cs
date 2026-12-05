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
    public static LabelPlan Create(IReadOnlyList<LabelPresetEntry> defaults, IReadOnlyList<LabelPresetEntry> existing)
    {
        var unmatched = existing.ToDictionary(label => label.Name, StringComparer.OrdinalIgnoreCase);
        var changes = new List<LabelChange>();
        var missing = new List<LabelPresetEntry>();
        foreach (var label in defaults)
        {
            if (unmatched.Remove(label.Name, out var current))
                changes.Add(new LabelChange(label, current));
            else
                missing.Add(label);
        }

        // Match legacy spelling variants after reserving exact names on both sides.
        var candidates = unmatched.Values.SelectMany(label => LabelName.MatchKeys(label.Name)
            .Select(key => (Key: key, Label: label)))
            .ToLookup(entry => entry.Key, entry => entry.Label, StringComparer.OrdinalIgnoreCase);
        foreach (var label in missing)
        {
            var matches = LabelName.MatchKeys(label.Name).SelectMany(key => candidates[key]).Distinct().ToArray();
            if (matches.Length > 1 || (matches.Length == 1 && !unmatched.Remove(matches[0].Name)))
                return new([], $"The label “{label.Name}” has an ambiguous spelling match.");

            changes.Add(new LabelChange(label, matches.SingleOrDefault()));
        }

        changes.AddRange(unmatched.Values.Select(label => new LabelChange(null, label)));
        return new(changes.ToArray());
    }

    public static LabelPlan ForProfile(IReadOnlyList<LabelPresetEntry> existing, IEnumerable<LabelChange> edits)
    {
        var pending = edits.ToList();
        var names = existing.Select(label => label.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<LabelChange>();
        while (pending.Count > 0)
        {
            var change = pending.FirstOrDefault(edit => edit.Desired is { } desired
                && (string.Equals(desired.Name, edit.Current?.Name, StringComparison.OrdinalIgnoreCase)
                    || !names.Contains(desired.Name)))
                ?? pending.FirstOrDefault(edit => edit.Operation == LabelOperation.Remove);
            if (change is null)
                return new([], "Two or more labels need each other's names. Save an intermediate name first.");

            pending.Remove(change);
            ordered.Add(change);
            if (change.Current is { } current)
                names.Remove(current.Name);
            if (change.Desired is { } next)
                names.Add(next.Name);
        }

        return new(ordered.ToArray());
    }
}
