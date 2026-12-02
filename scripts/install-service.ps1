#Requires -RunAsAdministrator
param(
    [string]$ServiceBinaryPath = "$PSScriptRoot\..\artifacts\release\service\RedMonitor.Service.exe"
)

$ErrorActionPreference = "Stop"
$resolvedPath = (Resolve-Path $ServiceBinaryPath).Path

Write-Host "Installing RedMonitorService from $resolvedPath..."
sc.exe create RedMonitorService binPath= "`"$resolvedPath`"" start= auto DisplayName= "RedMonitor Network Monitoring Service" | Out-Host
sc.exe description RedMonitorService "Collects local ETW and IP Helper network statistics and manages RedMonitor WFP firewall rules." | Out-Host
sc.exe failure RedMonitorService reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Host
sc.exe start RedMonitorService | Out-Host
Write-Host "RedMonitorService installed and started."
