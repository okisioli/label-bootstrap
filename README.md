# Label Bootstrap

Label Bootstrap is an Avalonia desktop app for managing reusable GitHub labels and applying them to other repositories.

Install the .NET 10 SDK and GitHub CLI, then run `./start.ps1` from the checkout. The app can reuse your existing GitHub CLI session or start browser sign-in.

Default labels load from your GitHub profile repository (`username/username`). The repository must exist and be writable. In **Default labels**, add or remove labels and edit their names, colors, and descriptions. Select **Apply Changes** to write the edits to your profile repository or **Discard** to revert them. Local JSON preset storage is deprecated.

Search for a writable target repository and select it, or enter its full `owner/repo` name and press Enter. The selected repository appears above the comparison, which shows the proposed operations based on your saved default labels. Use an operation dropdown to skip an addition or keep an existing label. Select **Apply Labels**, then **Confirm Apply** to update the target and return to your defaults. Use the **×** beside the repository name or **Cancel** to clear the target.

If you select a repository while default-label edits are pending, **Apply** saves them before opening the comparison, **Discard** compares using the saved defaults, and **Back** returns to the editor with your edits intact.

Build with `dotnet build src/LabelBootstrap/LabelBootstrap.csproj -m:1`.
To relaunch an existing build, run `./start.ps1 -NoBuild`.
