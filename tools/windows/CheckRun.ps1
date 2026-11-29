# 原子写入运行记录；中断前一份有效 JSON 仍保留。
function Save-CheckJson([string]$Path, [object]$Value) {
    $temporary = $Path + '.tmp'
    [IO.File]::WriteAllText($temporary, ($Value | ConvertTo-Json -Depth 16), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($temporary, $Path, $true)
}

# EXE 是 .NET apphost，源码变化通常只改变 DLL；恢复必须核对完整包，而非只核对 EXE。
function Read-CheckPackageStamp([string]$Directory) {
    $lines = @(Get-ChildItem -LiteralPath $Directory -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
        (Read-PackageSha256 $_.FullName) + '  ' + [IO.Path]::GetRelativePath($Directory, $_.FullName).Replace('\', '/')
    })
    $bytes = [Text.Encoding]::UTF8.GetBytes(($lines -join "`n"))
    $hash = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($hash.ComputeHash($bytes)).Replace('-', '') }
    finally { $hash.Dispose() }
}

# 查询失败属于未知；只有原生查询确认退出或 PID 已复用时，才允许继续。
function Get-CheckProcessState([object]$Attempt, [scriptblock]$Query) {
    $result = [pscustomobject]@{ state = 'Unknown'; reason = ''; processId = $Attempt.processId }
    if (-not $Attempt.processId) {
        if ($Attempt.status -eq 'Failed') { $result.state = 'Exited'; $result.reason = '记录确认启动失败且没有子进程身份' }
        else { $result.reason = '缺少待核对的进程身份' }
        return $result
    }
    try {
        if (-not $Query) {
            if (-not ('Kage.Verification.ProcessSnapshot' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'CheckProcess.cs') }
            $Query = { param($processId) [Kage.Verification.ProcessSnapshot]::Read($processId) }
        }
        $snapshot = & $Query ([int]$Attempt.processId)
        if ($null -eq $snapshot -or $snapshot.State -notin @('Alive','Exited','Unknown')) { throw '进程查询没有返回有效状态' }
        $result.state = $snapshot.State; $result.reason = $snapshot.Reason
        if ($snapshot.State -eq 'Unknown' -and $Attempt.evidence -and $Attempt.processStarted -and $Attempt.executable) {
            $manualPath = Join-Path $Attempt.evidence 'manual-recovery.json'
            if (Test-Path -LiteralPath $manualPath -PathType Leaf) {
                $manual = Get-Content -LiteralPath $manualPath -Raw -Encoding UTF8 | ConvertFrom-Json
                if ($manual.status -eq 'ManuallyRecovered' -and $manual.normalMessageLoopExit -eq $true `
                    -and $manual.fixtureRemoved -eq $true -and $manual.processId -eq $Attempt.processId `
                    -and $manual.executable -eq $Attempt.executable -and $manual.processStarted `
                    -and [DateTimeOffset]$manual.processStarted -eq [DateTimeOffset]$Attempt.processStarted `
                    -and $manual.ended -and [DateTimeOffset]$manual.ended -ge [DateTimeOffset]$Attempt.processStarted) {
                    $result.state = 'Exited'; $result.reason = '逐项匹配的原检查进程已由人工恢复记录确认退出'
                }
            }
        }
        if ($snapshot.State -ne 'Alive') { return $result }
        if (-not $Attempt.processStarted -or -not $Attempt.executable -or -not $snapshot.Executable -or -not $snapshot.StartedTicks) { throw '无法读取完整进程身份' }
        $started = [DateTimeOffset]$Attempt.processStarted
        if ($snapshot.StartedTicks -ne $started.UtcDateTime.Ticks -or -not [string]::Equals($snapshot.Executable, $Attempt.executable, [StringComparison]::OrdinalIgnoreCase)) {
            $result.state = 'Exited'; $result.reason = 'PID 已复用或当前进程不是原检查'
        }
    } catch { $result.state = 'Unknown'; $result.reason = $_.Exception.Message }
    return $result
}

function Test-CheckProcess([object]$Attempt) {
    $state = Get-CheckProcessState $Attempt
    if ($state.state -eq 'Unknown') { throw "无法核对检查进程身份：PID=$($Attempt.processId)，状态未知，后续执行与清理已停止。$($state.reason)" }
    return $state.state -eq 'Alive'
}
