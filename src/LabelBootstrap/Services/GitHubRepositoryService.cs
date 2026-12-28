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

    public async Task<string> GetLoginAsync(string token, CancellationToken cancellationToken)
    {
        if (token.Any(char.IsWhiteSpace))
            throw new InvalidDataException("A GitHub token cannot contain whitespace.");

        using var request = CreateRequest(HttpMethod.Get, "user", token);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var account = await response.Content.ReadFromJsonAsync<GitHubAccount>(cancellationToken);
        return account?.Login is { Length: > 0 } login
            ? login
            : throw new InvalidDataException("GitHub returned no account login.");
    }

    public async Task<GitHubRepository[]> ListWritableRepositoriesAsync(string token, CancellationToken cancellationToken)
    {
        var repositories = await LoadPagesAsync<GitHubRepository>(
            "user/repos?affiliation=owner,collaborator,organization_member", token, cancellationToken);
        return repositories.Where(repository => repository.CanWrite)
            .OrderBy(repository => repository.FullName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<List<LabelPresetEntry>> ListLabelsAsync(GitHubRepository repository, string token,
        CancellationToken cancellationToken)
    {
        var labels = await LoadPagesAsync<LabelPresetEntry>(LabelsEndpoint(repository), token, cancellationToken);
        if (labels.Any(label => label is null || string.IsNullOrEmpty(label.Name)
            || label.Color is not { Length: 6 } || !label.Color.All(Uri.IsHexDigit)))
            throw new InvalidDataException("GitHub returned an unreadable label list.");

        if (labels.Select(label => label.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != labels.Count)
            throw new InvalidDataException("GitHub returned duplicate label names.");

        return labels.Select(label => label with
        {
            Color = label.Color.ToLowerInvariant(),
            Description = label.Description ?? ""
        }).ToList();
    }

    public async Task<LabelApplyResult> ApplyAsync(GitHubRepository repository, LabelPlan plan,
        IReadOnlyList<LabelPresetEntry> preview, string token, CancellationToken cancellationToken)
    {
        if (!repository.CanWrite)
            throw new InvalidOperationException("Select a repository you can write to.");

        var root = LabelsEndpoint(repository);
        var existing = await ListLabelsAsync(repository, token, cancellationToken);
        if (!existing.ToHashSet().SetEquals(preview))
            return new LabelApplyResult([], "The repository labels changed. Refresh and review the current labels before saving or applying.");

        var completed = new List<LabelChange>();
        try
        {
            foreach (var change in plan.Changes)
            {
                switch (change.Operation)
                {
                    case LabelOperation.Add:
                        var label = change.Desired!;
                        await ChangeAsync(HttpMethod.Post, root, token,
                            new { label.Name, label.Color, Description = label.Description ?? "" }, cancellationToken);
                        completed.Add(change);
                        break;
                    case LabelOperation.Modify:
                        await ChangeAsync(HttpMethod.Patch, LabelEndpoint(root, change.Current!.Name),
                            token, change.Fields, cancellationToken);
                        completed.Add(change);
                        break;
                    case LabelOperation.Remove:
                        await ChangeAsync(HttpMethod.Delete, LabelEndpoint(root, change.Current!.Name),
                            token, null, cancellationToken);
                        completed.Add(change);
                        break;
                }
            }

            return new LabelApplyResult(completed, null);
        }
        catch (HttpRequestException error)
        {
            return new LabelApplyResult(completed, DescribeFailure(error));
        }
        catch (InvalidDataException error)
        {
            return new LabelApplyResult(completed, error.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new LabelApplyResult(completed, "GitHub took too long to respond.");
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

    private static string LabelsEndpoint(GitHubRepository repository) =>
        "repos/" + string.Join("/", repository.FullName.Split('/').Select(Uri.EscapeDataString)) + "/labels";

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

    private sealed record GitHubAccount(string Login);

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

internal sealed record LabelApplyResult(IReadOnlyList<LabelChange> Completed, string? Failure)
{
    public string Summary => $"Added {Count(LabelOperation.Add)}, updated {Count(LabelOperation.Modify)}, deleted {Count(LabelOperation.Remove)}.";

    private int Count(LabelOperation operation) => Completed.Count(change => change.Operation == operation);
}
