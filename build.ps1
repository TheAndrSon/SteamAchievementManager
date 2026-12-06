param(
    [string]$Configuration = "Release",
    [string]$Output = "artifacts/win-x86"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

dotnet publish SAM.Worker/SAM.Worker.csproj `
    -c $Configuration `
    -r win-x86 `
    --self-contained true `
    -o "$Output/worker"

dotnet publish SAM.Desktop/SAM.Desktop.csproj `
    -c $Configuration `
    -r win-x86 `
    --self-contained true `
    -o $Output

Write-Host "Published to $Output"
