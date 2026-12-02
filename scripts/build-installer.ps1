param(
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"

if (-not $SkipPublish) {
    & "$PSScriptRoot\publish-release.ps1"
}

$iscc = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $iscc)) {
    throw "Inno Setup 6 (ISCC.exe) not found at $iscc."
}

& $iscc "$PSScriptRoot\..\installer\RedMonitor.iss"
if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe failed with exit code $LASTEXITCODE."
}
