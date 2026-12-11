param(
    [string]$Configuration = "Release",
    [string]$OutputRoot = "$PSScriptRoot\..\artifacts\release"
)

$ErrorActionPreference = "Stop"

foreach ($sub in @("service", "app", "cli")) {
    $dir = Join-Path $OutputRoot $sub
    if (Test-Path $dir) {
        Remove-Item -LiteralPath $dir -Recurse -Force
    }
}

dotnet publish "$PSScriptRoot\..\src\RedMonitor.Service\RedMonitor.Service.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\service"
if ($LASTEXITCODE -ne 0) { throw "Failed to publish RedMonitor.Service." }

dotnet publish "$PSScriptRoot\..\src\RedMonitor.App\RedMonitor.App.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\app"
if ($LASTEXITCODE -ne 0) { throw "Failed to publish RedMonitor.App." }

dotnet publish "$PSScriptRoot\..\src\RedMonitor.Cli\RedMonitor.Cli.csproj" -c $Configuration -r win-x64 --self-contained true -o "$OutputRoot\cli"
if ($LASTEXITCODE -ne 0) { throw "Failed to publish RedMonitor.Cli." }

# Remove non-x64 native binaries (e.g. arm64/x86 from TraceEvent) since the installer is x64-only.
foreach ($sub in @("service", "cli", "app")) {
    $dir = Join-Path $OutputRoot $sub
    Get-ChildItem -Path $dir -Directory -Recurse | Where-Object { $_.Name -in @("x86", "arm64", "arm") } | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Recurse -Force
    }
}

Write-Host "Published RedMonitor release binaries to $OutputRoot"
