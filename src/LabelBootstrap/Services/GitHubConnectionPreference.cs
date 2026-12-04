namespace LabelBootstrap.Services;

internal sealed class GitHubConnectionPreference(string path)
{
    public GitHubConnectionPreference() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LabelBootstrap", "github-signed-out")) { }

    public bool IsSignedOut => File.Exists(path);

    public void RememberSignOut()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var marker = File.Create(path);
    }

    public void ResumeSignIn()
    {
        if (IsSignedOut)
            File.Delete(path);
    }
}
