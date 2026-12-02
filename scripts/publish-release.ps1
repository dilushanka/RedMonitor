param(
    [string]$Configuration = "Release",
    [string]$OutputRoot = "$PSScriptRoot\..\artifacts\release"
)

$ErrorActionPreference = "Stop"

dotnet publish "$PSScriptRoot\..\src\RedMonitor.Service\RedMonitor.Service.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\service"
if ($LASTEXITCODE -ne 0) { throw "Failed to publish RedMonitor.Service." }

dotnet publish "$PSScriptRoot\..\src\RedMonitor.App\RedMonitor.App.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\app"
if ($LASTEXITCODE -ne 0) { throw "Failed to publish RedMonitor.App." }

dotnet publish "$PSScriptRoot\..\src\RedMonitor.Cli\RedMonitor.Cli.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\cli"
if ($LASTEXITCODE -ne 0) { throw "Failed to publish RedMonitor.Cli." }

Write-Host "Published RedMonitor release binaries to $OutputRoot"
