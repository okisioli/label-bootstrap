using System.Text.RegularExpressions;

namespace LabelBootstrap.Models;

internal static partial class LabelName
{
    public static string Hyphenate(string name) => Whitespace().Replace(name.Trim(), "-");

    public static string Format(string name, bool forceLowercase = true, bool forceHyphens = true)
    {
        if (forceHyphens)
            name = Hyphenate(name);
        return forceLowercase ? name.ToLowerInvariant() : name;
    }

    public static IEnumerable<string> MatchKeys(string name)
    {
        var separated = Hyphenate(name);
        yield return separated;

        var camelCase = CamelBoundary().Replace(separated, "-");
        if (camelCase != separated)
            yield return camelCase;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"(?<=[\p{Ll}\p{Nd}])(?=\p{Lu})|(?<=\p{Lu})(?=\p{Lu}\p{Ll})")]
    private static partial Regex CamelBoundary();
}
