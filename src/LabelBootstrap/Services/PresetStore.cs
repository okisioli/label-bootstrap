using System.Text.Json;
using LabelBootstrap.Models;

namespace LabelBootstrap.Services;

internal sealed class PresetStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LabelBootstrap", "labels.json");

    public async Task<LabelPresetEntry[]> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            var labels = await JsonSerializer.DeserializeAsync<LabelPresetEntry[]>(stream, JsonOptions, cancellationToken)
                ?? throw new JsonException("The saved preset is empty.");
            Validate(labels);
            return labels;
        }
        catch (FileNotFoundException)
        {
            return DefaultLabels();
        }
        catch (DirectoryNotFoundException)
        {
            return DefaultLabels();
        }
    }

    public async Task SaveAsync(LabelPresetEntry[] labels, CancellationToken cancellationToken)
    {
        Validate(labels);
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = File.Create(temporaryPath))
                await JsonSerializer.SerializeAsync(stream, labels, JsonOptions, cancellationToken);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static void Validate(IEnumerable<LabelPresetEntry> labels)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var label in labels)
        {
            if (label is null || string.IsNullOrWhiteSpace(label.Name) || label.Name.Length > 50)
                throw new InvalidDataException("Each label name must have between 1 and 50 characters.");
            if (!names.Add(label.Name))
                throw new InvalidDataException($"The name “{label.Name}” appears more than once.");
            if (label.Color is not { Length: 6 } || !label.Color.All(Uri.IsHexDigit))
                throw new InvalidDataException($"The color for “{label.Name}” must be six hex digits.");
            if (label.Description?.Length > 100)
                throw new InvalidDataException($"The description for “{label.Name}” is longer than 100 characters.");
        }
    }

    private static LabelPresetEntry[] DefaultLabels() =>
    [
        new("brainstorm", "8aae38", "To be refined and researched before any implementation"),
        new("docs", "b2918b", "Improvements or additions to documentation"),
        new("performance", "a71e90", "Debug or improvements to speed or responsiveness"),
        new("refactor", "6f97bd", "Refactoring work"),
        new("third-party", "0638ed", "Involves, or is affected by, 3rd party dependencies"),
        new("ux-ui", "fef2c0", "Concerns the user interface, experience or accessibility")
    ];
}
