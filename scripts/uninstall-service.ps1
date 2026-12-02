#Requires -RunAsAdministrator
$ErrorActionPreference = "Continue"

Write-Host "Stopping and removing RedMonitorService..."
sc.exe stop RedMonitorService | Out-Host
Start-Sleep -Seconds 2
sc.exe delete RedMonitorService | Out-Host
Write-Host "RedMonitorService removed. Note: Local SQLite data under %ProgramData%\RedMonitor is preserved unless manually deleted."
