# Label Bootstrap

Label Bootstrap is an Avalonia desktop app for applying a reusable GitHub label preset to a repository.

Install the .NET 10 SDK and GitHub CLI, then run `./start.ps1` from the checkout. The app can reuse your existing GitHub CLI session or start browser sign-in. Select a repository with write access to apply the preset. The grid saves preset edits locally as you make them.

**Apply Labels** makes the repository's labels match the preset. It deletes labels that are absent from the preset, removing them from issues and pull requests that use them.

Build with `dotnet build src/LabelBootstrap/LabelBootstrap.csproj -m:1`.
To relaunch an existing build, run `./start.ps1 -NoBuild`.
