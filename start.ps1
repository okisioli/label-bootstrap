param([switch]$NoBuild)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src/LabelBootstrap/LabelBootstrap.csproj'
if (-not $NoBuild) {
    dotnet build $project -m:1
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
dotnet run --project $project --no-build
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
