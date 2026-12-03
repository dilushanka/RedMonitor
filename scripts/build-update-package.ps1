param(
    [Parameter(Mandatory = $true)]
    [string]$FromVersion,

    [string]$ToVersion = "",
    [string]$PreviousReleaseRoot = "",
    [string]$CurrentReleaseRoot = "$PSScriptRoot\..\artifacts\release",
    [string]$OutputDir = "$PSScriptRoot\..\artifacts\updates",
    [string]$Repository = "dilushanka/RedMonitor",
    [string]$ManifestPath = ""
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Get-ProjectVersion {
    param([string]$PropsPath)
    [xml]$props = Get-Content $PropsPath
    return [string]$props.Project.PropertyGroup.Version
}

function Get-FileHashMap {
    param([string]$Root)

    $map = @{}
    if (-not (Test-Path $Root)) {
        return $map
    }

    $rootFull = (Resolve-Path -LiteralPath $Root).Path.TrimEnd('\')
    Get-ChildItem -Path $Root -Recurse -File | ForEach-Object {
        $relative = $_.FullName.Substring($rootFull.Length).TrimStart('\')
        $map[$relative] = (Get-FileHash -Path $_.FullName -Algorithm SHA256).Hash
    }
    return $map
}

if ([string]::IsNullOrWhiteSpace($ToVersion)) {
    $ToVersion = Get-ProjectVersion "$PSScriptRoot\..\Directory.Build.props"
}

if ([string]::IsNullOrWhiteSpace($PreviousReleaseRoot)) {
    throw "PreviousReleaseRoot is required. Point it at the extracted release folder for version $FromVersion (the folder containing app, service, and cli)."
}

if (-not (Test-Path $PreviousReleaseRoot)) {
    throw "Previous release root not found: $PreviousReleaseRoot"
}

if (-not (Test-Path $CurrentReleaseRoot)) {
    throw "Current release root not found: $CurrentReleaseRoot. Run scripts\publish-release.ps1 first."
}

$previous = Get-FileHashMap $PreviousReleaseRoot
$current = Get-FileHashMap $CurrentReleaseRoot

$changed = @()
$removed = @()
foreach ($relative in $current.Keys) {
    if (-not $previous.ContainsKey($relative) -or $previous[$relative] -ne $current[$relative]) {
        $changed += $relative
    }
}

foreach ($relative in $previous.Keys) {
    if (-not $current.ContainsKey($relative)) {
        $removed += $relative
    }
}

$changed = $changed | Sort-Object
$removed = $removed | Sort-Object

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$staging = Join-Path ([System.IO.Path]::GetTempPath()) ("RedMonitorDelta-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $staging | Out-Null

try {
    foreach ($relative in $changed) {
        $sourcePath = Join-Path $CurrentReleaseRoot $relative
        $targetPath = Join-Path $staging $relative
        $targetDir = Split-Path -Parent $targetPath
        if (-not [string]::IsNullOrEmpty($targetDir)) {
            New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
        }
        Copy-Item -LiteralPath $sourcePath -Destination $targetPath -Force
    }

    if ($removed.Count -gt 0) {
        [System.IO.File]::WriteAllLines(
            (Join-Path $staging "removed-files.txt"),
            $removed,
            [System.Text.UTF8Encoding]::new($false))
    }

    $zipName = "RedMonitor-$FromVersion-to-$ToVersion-delta.zip"
    $zipPath = Join-Path $OutputDir $zipName
    if (Test-Path $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }

    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $staging,
        $zipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)

    $deltaSize = (Get-Item $zipPath).Length
    $deltaHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash

    $tag = "v$ToVersion"
    $downloadBase = "https://github.com/$Repository/releases/download/$tag"
    $installerName = "RedMonitor-Setup-$ToVersion-x64.exe"
    $installerPath = "$PSScriptRoot\..\artifacts\installer\$installerName"

    $installerSize = 0
    $installerHash = ""
    if (Test-Path $installerPath) {
        $installerSize = (Get-Item $installerPath).Length
        $installerHash = (Get-FileHash -Path $installerPath -Algorithm SHA256).Hash
    }

    $delta = [ordered]@{
        fromVersion  = $FromVersion
        url          = "$downloadBase/$zipName"
        sha256       = $deltaHash
        size         = $deltaSize
        changedFiles = $changed.Count
    }

    if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
        $ManifestPath = Join-Path $OutputDir "update-manifest.json"
    }

    $manifest = $null
    if (Test-Path $ManifestPath) {
        $manifest = Get-Content $ManifestPath -Raw | ConvertFrom-Json
    }

    $deltas = @()
    if ($null -ne $manifest -and $null -ne $manifest.deltas) {
        $deltas = @($manifest.deltas | Where-Object { $_.fromVersion -ne $FromVersion })
    }
    $deltas += [pscustomobject]$delta

    $result = [ordered]@{
        version         = $ToVersion
        releaseUrl      = "https://github.com/$Repository/releases/tag/$tag"
        installerUrl    = "$downloadBase/$installerName"
        installerSha256 = $installerHash
        installerSize   = $installerSize
        deltas          = @($deltas | Sort-Object fromVersion)
    }

    $json = $result | ConvertTo-Json -Depth 6
    [System.IO.File]::WriteAllText($ManifestPath, $json, [System.Text.UTF8Encoding]::new($false))

    Write-Host "Delta package: $zipPath"
    Write-Host ("  changed files: {0}, size: {1:N0} bytes" -f $changed.Count, $deltaSize)
    if ($removed.Count -gt 0) {
        Write-Host ("  removed files: {0}" -f $removed.Count)
    }
    Write-Host "Manifest: $ManifestPath"
}
finally {
    if (Test-Path $staging) {
        Remove-Item -LiteralPath $staging -Recurse -Force
    }
}
