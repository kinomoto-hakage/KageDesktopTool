#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('observe','suppress-erase','suppress-paint','early-suppress-native')][string]$Mode = 'observe',
    [string]$Styles = 'frosted-transparent',
    [string]$Directions = 'Bottom',
    [int]$Cycles = 12,
    [switch]$Large,
    [string]$PackageName = 'package-peak'
)
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
$env:KAGE_FLICKER_STYLES = $Styles
$env:KAGE_FLICKER_DIRECTIONS = $Directions
$env:KAGE_FLICKER_CYCLES = $Cycles.ToString()
$env:KAGE_FLICKER_LARGE = if ($Large) { '1' } else { '0' }
$env:KAGE_FLICKER_PROBE = $Mode
$package = Join-Path $PSScriptRoot $PackageName
$formalState = Join-Path $env:LOCALAPPDATA 'KageDesktopTool/workspace.json'
function Read-Scene {
    [pscustomobject]@{
        utc = [DateTime]::UtcNow.ToString('o')
        formalWorkspaceSha256 = if (Test-Path -LiteralPath $formalState) { (Get-FileHash -LiteralPath $formalState -Algorithm SHA256).Hash } else { $null }
        processes = @(Get-Process -Name explorer,KageDesktopTool -ErrorAction SilentlyContinue | ForEach-Object {
            [pscustomobject]@{id=$_.Id;path=$_.Path;started=$_.StartTime.ToUniversalTime().ToString('o')}
        })
    }
}
$before = Read-Scene
$resultCode = 0
try {
    & (Join-Path $repository 'verify-release.ps1') -PackageDirectory $package -OnlyCheck backdrop-flicker -TimeoutSeconds 180
} catch {
    # 退出码 1 是红色复现信号，2 或超时属于夹具问题；两者均保留执行器原始失败。
    Write-Output $_.Exception.Message
    $resultCode = 1
} finally {
    $latest = Get-Content -LiteralPath (Join-Path $repository '.scratch/check-runs/latest.json') -Raw | ConvertFrom-Json
    $record = Get-Content -LiteralPath $latest.record -Raw | ConvertFrom-Json
    $recordedMode = $record.checks[0].attempts[-1].evidence
    if ($record.executable -ne (Join-Path $package 'KageDesktopTool.exe')) { throw '最近运行不属于本诊断包，拒绝写入归属不明的记录。' }
    $after = Read-Scene
    [pscustomobject]@{ mode=$Mode; styles=$Styles; directions=$Directions; cycles=$Cycles; large=$Large.IsPresent;
        before=$before;after=$after;formalWorkspaceUnchanged=($before.formalWorkspaceSha256 -eq $after.formalWorkspaceSha256)
    } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $recordedMode 'scene-identity.json') -Encoding utf8
    Write-Output "实验 $Mode：$($latest.record)"
}
exit $resultCode
