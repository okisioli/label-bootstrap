using System.Text.Json.Serialization;

namespace LabelBootstrap.Models;

internal sealed record GitHubRepository(
    [property: JsonPropertyName("full_name")] string FullName,
    bool Archived,
    RepositoryPermissions? Permissions)
{
    public bool CanWrite => !Archived && Permissions?.Push == true;
}

internal sealed record RepositoryPermissions(bool Push);
