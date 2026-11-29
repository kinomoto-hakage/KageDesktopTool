#requires -Version 7.0
param([switch]$RecoveryOnly)
$ErrorActionPreference = 'Stop'
$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $PSScriptRoot 'ReleasePackage.ps1')
. (Join-Path $PSScriptRoot 'RecoveryJournal.ps1')
$fixture = Join-Path $repository ('.scratch/check-runs/tools-fixture-' + [Guid]::NewGuid().ToString('N'))
$desktopFixture = Join-Path ([IO.Path]::GetTempPath()) ('Kage-desktop-recovery-' + [Guid]::NewGuid().ToString('N'))
$unifiedFixture = Join-Path ([IO.Path]::GetTempPath()) ('Kage-unified-task-probe-' + [Guid]::NewGuid().ToString('N'))
$child = $null
function Expect-ToolFailure([scriptblock]$Action, [string]$Pattern) {
    try { & $Action | Out-Null } catch { if ($_.Exception.Message -notmatch $Pattern) { throw }; return }
    throw "预期工具拒绝未发生：$Pattern"
}
try {
    New-Item -ItemType Directory -Path $fixture | Out-Null
    $journalPath = Join-Path $fixture 'recovery.json'
    $child = [Diagnostics.Process]::new()
    $child.StartInfo.FileName = Join-Path $repository 'tests/Kage.Workspace.Checks/bin/Release/net10.0/Kage.Workspace.Checks.exe'
    $child.StartInfo.UseShellExecute = $false; $child.StartInfo.CreateNoWindow = $true
    foreach ($argument in @('--recovery-journal-child',$journalPath,$desktopFixture)) { $child.StartInfo.ArgumentList.Add($argument) }
    if (-not $child.Start() -or -not $child.WaitForExit(10000) -or $child.ExitCode -ne 23) { throw '恢复清单子进程未按预期异常退出。' }
    $before = Read-PackageSha256 $journalPath
    $plan = Get-DesktopRecoveryPlan $journalPath
    if (-not $plan.readyForManualRecovery -or $plan.phase -ne 'ExplorerRestartPlanned' -or $plan.originalCursor.x -ne -42 -or $plan.originalCursor.y -ne 900 -or $plan.explorerPaths.Count -ne 1 -or $plan.systemState.transparencyValuePresent -ne $false -or $plan.systemState.highContrastFlags -ne 0) { throw '异常退出后的恢复信息不完整。' }
    if ((Read-PackageSha256 $journalPath) -ne $before -or -not (Test-Path -LiteralPath (Join-Path $desktopFixture '隔离内容.txt'))) { throw '只读核验修改了清单或夹具。' }
    if (-not (Test-Path -LiteralPath (Join-Path $desktopFixture '清单失败后仍继续.txt'))) { throw '清单写入失败阻止了后续清理。' }
    $ownerPath = Join-Path $desktopFixture '.kage-check-owner.json'
    $ownerBytes = [IO.File]::ReadAllBytes($ownerPath)
    Save-CheckJson $ownerPath ([pscustomobject]@{token=[Guid]::NewGuid().ToString('N');manifest=$journalPath})
    Expect-ToolFailure { Get-DesktopRecoveryPlan $journalPath } '归属不符'
    [IO.File]::WriteAllBytes($ownerPath,$ownerBytes)
    Write-Output '恢复清单契约通过：异常退出、入口光标、Explorer 路径、只读核验及外来归属拒绝。'

    New-Item -ItemType Directory -Path $unifiedFixture | Out-Null
    $unifiedJournal = Join-Path $fixture 'unified-recovery.json'
    $unifiedRecord = Get-Content -LiteralPath $journalPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $unifiedRecord.fixture = $unifiedFixture
    Save-CheckJson $unifiedJournal $unifiedRecord
    $unifiedOwner = Join-Path $unifiedFixture '.kage-check-owner.json'
    Save-CheckJson $unifiedOwner ([pscustomobject]@{token=$unifiedRecord.token;manifest=$unifiedJournal})
    $unifiedBefore = Read-PackageSha256 $unifiedJournal
    $unifiedPlan = Get-DesktopRecoveryPlan $unifiedJournal
    if (-not $unifiedPlan.readyForManualRecovery -or -not $unifiedPlan.fixtureExists -or $unifiedPlan.fixture -ne $unifiedFixture) { throw '统一任务恢复夹具未被既有只读入口正确核验。' }
    if ((Read-PackageSha256 $unifiedJournal) -ne $unifiedBefore) { throw '统一任务恢复核验修改了原清单。' }
    Save-CheckJson $unifiedOwner ([pscustomobject]@{token=[Guid]::NewGuid().ToString('N');manifest=$unifiedJournal})
    Expect-ToolFailure { Get-DesktopRecoveryPlan $unifiedJournal } '归属不符'
    $unifiedRecord.fixture = $unifiedFixture + '-other'
    Save-CheckJson $unifiedJournal $unifiedRecord
    Expect-ToolFailure { Get-DesktopRecoveryPlan $unifiedJournal } '非本检查夹具'
    Write-Output '统一任务恢复契约通过：合法夹具只读核验，仍拒绝外来归属与近似名称。'
    if ($RecoveryOnly) { return }

    $isolated = Join-Path $fixture '隔离仓库'
    New-Item -ItemType Directory -Path $isolated | Out-Null
    & git init -q -b codex/archive-integration $isolated
    if ($LASTEXITCODE -ne 0) { throw '无法创建隔离 Git 仓库。' }
    [IO.File]::WriteAllText((Join-Path $isolated '.gitignore'), ".scratch/check-runs/`n.scratch/worktrees/`n")
    & git -C $isolated add .gitignore
    & git -C $isolated -c user.name=验证契约 -c user.email=checks@example.invalid commit -qm '创建隔离基线'
    $tree = Join-Path $isolated '.scratch/worktrees/check-01'
    & git -C $isolated worktree add -qb codex/archive-check $tree
    & git -C $tree -c user.name=验证契约 -c user.email=checks@example.invalid commit --allow-empty -qm '隔离提交'
    $runs = Join-Path $tree '.scratch/check-runs'
    $package = Join-Path $runs 'build/含空格完整包'
    New-Item -ItemType Directory -Path $package -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $package 'KageDesktopTool.exe'),'隔离 apphost')
    [IO.File]::WriteAllText((Join-Path $package '依赖.dll'),'完整包字节')
    [IO.File]::WriteAllText((Join-Path $package 'checks.json'),'{}')
    $long = Join-Path $package (('长' * 70) + '/' + ('路径' * 35) + '/' + ('a' * 70))
    New-Item -ItemType Directory -Path $long -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $long '长路径.bin'),'长路径仍需归档')
    Save-CheckJson (Join-Path $runs 'run.json') ([pscustomobject]@{
        runId='隔离失败'; executable=(Join-Path $package 'KageDesktopTool.exe'); sha256=(Read-PackageSha256 (Join-Path $package 'KageDesktopTool.exe'))
        packageSha256=(Read-CheckPackageStamp $package); catalogSha256=(Read-PackageSha256 (Join-Path $package 'checks.json'))
        checks=@([pscustomobject]@{name='未启动'; attempts=@([pscustomobject]@{status='Failed';processId=$null})})
    })
    $archiveTool = Join-Path $PSScriptRoot 'archive-check-worktree.ps1'
    Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $isolated -ArchiveName evidence } '指定验证范围'
    Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence } '未完整合入'
    & git -C $isolated merge --ff-only -q codex/archive-check
    $result = & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence
    if ($result.phase -ne 'Verified' -or $result.runs -ne 1 -or $result.packages -ne 1) { throw '归档没有完整核验原记录与包。' }
    $indexPath = Join-Path $result.archive 'archive-index.json'
    $interrupted = Get-Content -LiteralPath $indexPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $interrupted.phase = 'Copying'; $interrupted.files[0].sha256 = $null
    Remove-Item -LiteralPath (Join-Path $result.archive $interrupted.files[0].path)
    Save-CheckJson $indexPath $interrupted
    $result = & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume
    if ($result.phase -ne 'Verified') { throw '复制检查点没有恢复到完整核验。' }
    $outside = Join-Path $fixture '外部目录'
    $junction = Join-Path $isolated '.scratch/worktrees/escape'
    New-Item -ItemType Directory -Path $outside | Out-Null
    [IO.File]::WriteAllText((Join-Path $outside '保留.txt'),'外部字节')
    New-Item -ItemType Junction -Path $junction -Target $outside | Out-Null
    try { Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $junction -ArchiveName escape } '重解析点' }
    finally { Remove-Item -LiteralPath $junction -Force }
    if ([IO.File]::ReadAllText((Join-Path $outside '保留.txt')) -ne '外部字节') { throw '拒绝重解析点时修改了外部内容。' }
    $archivedDependency = Join-Path $result.archive 'build/含空格完整包/依赖.dll'
    $saved = [IO.File]::ReadAllBytes($archivedDependency)
    [IO.File]::WriteAllText($archivedDependency,'被改动的字节')
    Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup } '归档文件摘要不符'
    if (-not (Test-Path -LiteralPath $tree)) { throw '损坏归档仍删除了工作树。' }
    [IO.File]::WriteAllBytes($archivedDependency,$saved)
    [IO.File]::WriteAllText((Join-Path $runs '新文件.txt'),'清理前新增证据')
    Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup } '文件集合变化'
    Remove-Item -LiteralPath (Join-Path $runs '新文件.txt')
    [IO.File]::WriteAllText((Join-Path $tree '.gitignore'),'修改尚未提交')
    Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup } '新改动'
    & git -C $tree restore -- .gitignore
    $nativeGit = @(Get-Command git -CommandType Application)[0].Source
    $interruptBeforeRemove = $true
    # 实际 Git 完成注销后模拟中断及残留；恢复不得假定目录与 Git 登记同时消失。
    function git {
        if ('remove' -in $args -and 'worktree' -in $args -and $interruptBeforeRemove) { throw '模拟移除前中断' }
        & $nativeGit @args
        if ('remove' -in $args -and 'worktree' -in $args -and $LASTEXITCODE -eq 0) {
            $residual = Join-Path $tree '.scratch/check-runs/build/含空格完整包/依赖.dll'
            New-Item -ItemType Directory -Path (Split-Path $residual -Parent) -Force | Out-Null
            [IO.File]::WriteAllBytes($residual,$saved)
            throw '模拟注销后中断'
        }
    }
    try {
        Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup } '模拟移除前中断'
        [IO.File]::WriteAllText((Join-Path $runs '新运行.json'),'清理中断后新证据')
        Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup } '文件集合变化'
        Remove-Item -LiteralPath (Join-Path $runs '新运行.json')
        $interruptBeforeRemove = $false
        Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup } '模拟注销后中断'
    }
    finally { Remove-Item Function:git }
    [IO.File]::WriteAllText((Join-Path $tree '新文件.txt'),'注销后不得删除新文件')
    Expect-ToolFailure { & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup } '超出清理快照'
    Remove-Item -LiteralPath (Join-Path $tree '新文件.txt')
    $result = & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup
    if ($result.phase -ne 'Complete' -or (Test-Path -LiteralPath $tree)) { throw '中断恢复没有完成指定工作树清理。' }
    $again = & $archiveTool -Repository $isolated -SourceWorktree $tree -ArchiveName evidence -Resume -Cleanup
    if ($again.phase -ne 'Complete' -or (Read-PackageSha256 $archivedDependency) -ne ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($saved)))) { throw '重复恢复不幂等或证据变化。' }
    Write-Output '归档清理契约通过：未合入、越界、归档损坏、新增证据、脏工作树、长路径、注销后中断与幂等恢复。'

    $html = Join-Path $fixture '检查.html'
    $htmlTool = Join-Path $PSScriptRoot '../html/check_html.py'
    foreach ($invalid in @('<div><span></div>','<div id="x"></div><p id="x"></p>','<a href="缺失.md">缺失</a>','<a href="#不存在">缺失锚点</a>')) {
        [IO.File]::WriteAllText($html,$invalid)
        & python $htmlTool --root $fixture $html 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { throw 'HTML 无效结构、重复 ID 或链接未被拦截。' }
    }
    [IO.File]::WriteAllText($html,'<!doctype html><html><head><title>合法</title></head><body><a href="#x">跳转</a><svg><path d="M0 0"/></svg><p id="x">完成</p></body></html>')
    & python $htmlTool --root $fixture $html | Out-Null
    if ($LASTEXITCODE -ne 0) { throw '合法 HTML / SVG 未通过。' }
    Write-Output 'HTML 契约通过：结构、重复 ID、缺失文件、缺失锚点及合法 SVG。'
} finally {
    if ($child) { if (-not $child.WaitForExit(1000)) { throw '隔离子进程仍运行，保留现场。' }; $child.Dispose() }
    if (Test-Path -LiteralPath $desktopFixture) {
        $null = Assert-VerificationPath $desktopFixture ([IO.Path]::GetTempPath())
        $null = @(Get-VerificationFiles $desktopFixture)
        Remove-Item -LiteralPath $desktopFixture -Recurse -Force
    }
    if (Test-Path -LiteralPath $unifiedFixture) {
        $null = Assert-VerificationPath $unifiedFixture ([IO.Path]::GetTempPath())
        $null = @(Get-VerificationFiles $unifiedFixture)
        Remove-Item -LiteralPath $unifiedFixture -Recurse -Force
    }
    $null = Assert-VerificationPath $fixture (Join-Path $repository '.scratch/check-runs')
    $null = @(Get-VerificationFiles $fixture)
    if (Test-Path -LiteralPath $fixture) { Remove-Item -LiteralPath $fixture -Recurse -Force }
}
