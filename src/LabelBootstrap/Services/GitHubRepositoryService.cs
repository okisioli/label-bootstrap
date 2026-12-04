using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LabelBootstrap.Models;

namespace LabelBootstrap.Services;

internal sealed class GitHubRepositoryService(HttpClient http)
{
    private static readonly HttpClient GitHubApi = new()
    {
        BaseAddress = new Uri("https://api.github.com/"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    public GitHubRepositoryService() : this(GitHubApi) { }

    public async Task<GitHubRepository[]> ListWritableRepositoriesAsync(string token, CancellationToken cancellationToken)
    {
        var repositories = await LoadPagesAsync<GitHubRepository>(
            "user/repos?affiliation=owner,collaborator,organization_member", token, cancellationToken);
        return repositories.Where(repository => repository.CanWrite)
            .OrderBy(repository => repository.FullName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<LabelApplyResult> ApplyAsync(GitHubRepository repository, LabelPreset preset,
        string token, CancellationToken cancellationToken)
    {
        if (!repository.CanWrite)
            throw new InvalidOperationException("Select a repository you can write to.");

        var desired = preset.EffectiveLabels();
        var desiredByName = new Dictionary<string, LabelPresetEntry>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < desired.Length; index++)
        {
            // Use the entered name for matching because lowercasing can hide camel-case word boundaries.
            foreach (var name in LabelName.MatchKeys(preset.Labels[index].Name))
            {
                if (!desiredByName.TryAdd(name, desired[index]))
                    return new LabelApplyResult(0, 0, 0,
                        $"The preset names “{desiredByName[name].Name}” and “{preset.Labels[index].Name}” are equivalent.");
            }
        }

        var root = "repos/" + string.Join("/", repository.FullName.Split('/').Select(Uri.EscapeDataString)) + "/labels";
        var existing = await LoadPagesAsync<LabelPresetEntry>(root, token, cancellationToken);
        var matchedByName = new Dictionary<string, LabelPresetEntry>(StringComparer.OrdinalIgnoreCase);
        var extraLabels = new List<LabelPresetEntry>();
        foreach (var label in existing)
        {
            LabelPresetEntry? match = null;
            foreach (var name in LabelName.MatchKeys(label.Name))
            {
                if (!desiredByName.TryGetValue(name, out var candidate))
                    continue;

                if (match is not null && match != candidate)
                    return new LabelApplyResult(0, 0, 0,
                        $"GitHub label “{label.Name}” matches both “{match.Name}” and “{candidate.Name}” in the preset.");

                match = candidate;
            }

            if (match is null)
                extraLabels.Add(label);
            else if (!matchedByName.TryAdd(match.Name, label))
                return new LabelApplyResult(0, 0, 0,
                    $"GitHub labels “{matchedByName[match.Name].Name}” and “{label.Name}” both match “{match.Name}”.");
        }

        var created = 0;
        var updated = 0;
        var deleted = 0;

        try
        {
            foreach (var label in desired)
            {
                if (!matchedByName.TryGetValue(label.Name, out var current))
                {
                    await ChangeAsync(HttpMethod.Post, root, token,
                        new { label.Name, label.Color, Description = label.Description ?? "" }, cancellationToken);
                    created++;
                    continue;
                }

                var changes = new Dictionary<string, string>();
                if (current.Name != label.Name)
                    changes.Add("new_name", label.Name);
                if (!current.Color.Equals(label.Color, StringComparison.OrdinalIgnoreCase))
                    changes.Add("color", label.Color);
                if ((current.Description ?? "") != (label.Description ?? ""))
                    changes.Add("description", label.Description ?? "");

                if (changes.Count == 0)
                    continue;

                await ChangeAsync(HttpMethod.Patch, LabelEndpoint(root, current.Name), token, changes, cancellationToken);
                updated++;
            }

            // Keep existing labels if adding or updating the desired labels failed.
            foreach (var label in extraLabels)
            {
                await ChangeAsync(HttpMethod.Delete, LabelEndpoint(root, label.Name), token,
                    null, cancellationToken);
                deleted++;
            }

            return new LabelApplyResult(created, updated, deleted, null);
        }
        catch (HttpRequestException error)
        {
            return new LabelApplyResult(created, updated, deleted, DescribeFailure(error));
        }
        catch (InvalidDataException error)
        {
            return new LabelApplyResult(created, updated, deleted, error.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new LabelApplyResult(created, updated, deleted, "GitHub took too long to respond.");
        }
    }

    public static string DescribeFailure(HttpRequestException error) => error.StatusCode switch
    {
        HttpStatusCode.Unauthorized => "GitHub sign-in has expired. Sign in again.",
        HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
            "GitHub denied access or the repository is unavailable. Check your account and repository permissions.",
        HttpStatusCode.UnprocessableEntity => "GitHub rejected a label. Check the names, colors, and descriptions.",
        null => "Could not connect to GitHub.",
        _ => $"GitHub returned HTTP {(int)error.StatusCode.Value}."
    };

    private static string LabelEndpoint(string root, string name)
    {
        // HTTP clients normalize dot segments before sending the request.
        if (name is "." or "..")
            throw new InvalidDataException($"The label “{name}” cannot be addressed as a GitHub API path.");

        return $"{root}/{Uri.EscapeDataString(name)}";
    }

    private async Task<List<T>> LoadPagesAsync<T>(
        string endpoint, string token, CancellationToken cancellationToken)
    {
        var items = new List<T>();
        var separator = endpoint.Contains('?') ? '&' : '?';
        for (var page = 1; ; page++)
        {
            using var request = CreateRequest(HttpMethod.Get, $"{endpoint}{separator}per_page=100&page={page}", token);
            using var response = await http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var results = await response.Content.ReadFromJsonAsync<T[]>(cancellationToken)
                ?? throw new HttpRequestException("GitHub returned no response data.");
            items.AddRange(results);
            if (results.Length < 100)
                return items;
        }
    }

    private async Task ChangeAsync(HttpMethod method, string endpoint, string token, object? data,
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(method, endpoint, token);
        if (data is not null)
            request.Content = JsonContent.Create(data);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string endpoint, string token)
    {
        var request = new HttpRequestMessage(method, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.UserAgent.ParseAdd("LabelBootstrap");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        return request;
    }
}

internal sealed record LabelApplyResult(int Created, int Updated, int Deleted, string? Failure);
