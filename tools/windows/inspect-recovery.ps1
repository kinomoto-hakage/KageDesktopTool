#requires -Version 7.0
param([Parameter(Mandatory)][string]$ManifestPath)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'RecoveryJournal.ps1')
Get-DesktopRecoveryPlan $ManifestPath | ConvertTo-Json -Depth 8
