. (Join-Path $PSScriptRoot 'VerificationPaths.ps1')
. (Join-Path $PSScriptRoot 'CheckRun.ps1')
. (Join-Path $PSScriptRoot 'ReleasePackage.ps1')

# 只读核验，不结束进程、不操作 Explorer、不删除夹具。
function Get-DesktopRecoveryPlan([string]$ManifestPath) {
    $manifest = [IO.Path]::GetFullPath($ManifestPath)
    $record = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($record.schemaVersion -ne 1 -or $record.kind -ne 'desktop-recovery' -or $record.token -notmatch '^[a-f0-9]{32}$') { throw '恢复清单版本或身份无效。' }
    $fixture = Assert-VerificationPath $record.fixture ([IO.Path]::GetTempPath())
    if ([IO.Path]::GetDirectoryName($fixture) -ne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -or [IO.Path]::GetFileName($fixture) -notmatch '^Kage-(desktop-recovery|desktop-visibility|frosted-combined|unified-task-probe)-[a-f0-9]{32}$') { throw '拒绝核验非本检查夹具。' }
    $exists = Test-Path -LiteralPath $fixture
    if ($exists) {
        $marker = Get-Content -LiteralPath (Join-Path $fixture '.kage-check-owner.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($marker.token -ne $record.token -or $marker.manifest -ne $manifest) { throw '夹具归属不符，拒绝使用他人夹具。' }
        $null = @(Get-VerificationFiles $fixture)
    }
    if ($null -eq $record.originalCursor.x -or $null -eq $record.originalCursor.y -or $null -eq $record.explorerPaths) { throw '恢复清单缺少入口光标或 Explorer 路径。' }
    $shortcutState = 'None'
    if ($record.shortcut) {
        $desktop = [Environment]::GetFolderPath('DesktopDirectory')
        $shortcut = Assert-VerificationPath $record.shortcut $desktop
        if ([IO.Path]::GetDirectoryName($shortcut) -ne $desktop -or [IO.Path]::GetFileName($shortcut) -notmatch '^Kage-recovery-[a-f0-9]{32}\.lnk$') { throw '快捷方式不属于检查命名范围。' }
        $shortcutState = if (-not (Test-Path -LiteralPath $shortcut)) { 'Absent' }
            elseif (-not $record.shortcutSha256) { 'Unknown' }
            elseif ((Read-PackageSha256 $shortcut) -eq $record.shortcutSha256) { 'Verified' } else { 'Changed' }
    }
    $process = Get-CheckProcessState $record.identity
    [pscustomobject]@{
        manifest=$manifest; phase=$record.phase; process=$process; fixture=$fixture; fixtureExists=$exists
        shortcut=$record.shortcut; shortcutState=$shortcutState; originalCursor=$record.originalCursor; explorerPaths=$record.explorerPaths; systemState=$record.systemState
        readyForManualRecovery=($process.state -eq 'Exited' -and $shortcutState -notin @('Unknown','Changed'))
    }
}
