# Label Bootstrap

Label Bootstrap is an Avalonia desktop app for applying a reusable GitHub label preset to a repository.

Install the .NET 10 SDK and GitHub CLI, then run `./start.ps1` from the checkout. The app can reuse your existing GitHub CLI session or start browser sign-in. Use **Save changes** to write grid edits to the local preset, or **Undo changes** to restore the grid to its state when the app opened.

**Apply Labels** saves the preset and makes the selected repository's labels match it. It deletes labels that are absent from the preset, removing them from issues and pull requests that use them.

Build with `dotnet build src/LabelBootstrap/LabelBootstrap.csproj -m:1`.
To relaunch an existing build, run `./start.ps1 -NoBuild`.
