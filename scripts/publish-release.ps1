param(
    [string]$Configuration = "Release",
    [string]$OutputRoot = "$PSScriptRoot\..\artifacts\release"
)

$ErrorActionPreference = "Stop"

dotnet publish "$PSScriptRoot\..\src\RedMonitor.Service\RedMonitor.Service.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\service"
dotnet publish "$PSScriptRoot\..\src\RedMonitor.App\RedMonitor.App.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\app"
dotnet publish "$PSScriptRoot\..\src\RedMonitor.Cli\RedMonitor.Cli.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\cli"

Write-Host "Published RedMonitor release binaries to $OutputRoot"
