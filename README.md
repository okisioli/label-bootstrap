# Label Bootstrap

Label Bootstrap is an Avalonia desktop app for managing reusable GitHub labels and applying them to other repositories.

Install the .NET 10 SDK and GitHub CLI, then run `./start.ps1` from the checkout. The app can reuse your existing GitHub CLI session or start browser sign-in.

Default labels load from your GitHub profile repository (`username/username`). The repository must exist and be writable. In **Default labels**, add or remove labels and edit their names, colors, and descriptions. Select **Save changes** to write the edits to your profile repository. Local JSON preset storage is deprecated.

Search for a writable repository and select it or enter its full `owner/repo` name and press Enter. The read-only comparison uses the saved profile labels and shows which target labels will be added, modified, removed, or left unchanged. **Apply Labels** updates the target and returns to your defaults. **Cancel** clears the search and returns to your defaults.

Build with `dotnet build src/LabelBootstrap/LabelBootstrap.csproj -m:1`.
To relaunch an existing build, run `./start.ps1 -NoBuild`.
