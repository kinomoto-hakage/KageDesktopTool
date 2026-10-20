#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceWorktree,
    [Parameter(Mandatory)][ValidatePattern('^[a-z][a-z0-9-]{0,63}$')][string]$ArchiveName,
    [string]$Repository = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [switch]$Resume,
    [switch]$Cleanup
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'VerificationPaths.ps1')
. (Join-Path $PSScriptRoot 'ReleasePackage.ps1')
. (Join-Path $PSScriptRoot 'CheckRun.ps1')
$mutex = [Threading.Mutex]::new($false, ('Local\KageDesktopChecks-' + [Diagnostics.Process]::GetCurrentProcess().SessionId))
$ownsMutex = $false
try {
try { $ownsMutex = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $ownsMutex = $true }
if (-not $ownsMutex) { throw '本 Windows 会话已有检查在执行，归档清理已停止。' }
$Repository = [IO.Path]::GetFullPath($Repository)
$worktreeRoot = Join-Path $Repository '.scratch/worktrees'
$null = Assert-VerificationPath $worktreeRoot $Repository
$null = Assert-VerificationPath (Join-Path $Repository '.scratch/check-runs') $Repository
$sourceTree = Assert-VerificationPath ([IO.Path]::GetFullPath($SourceWorktree, $Repository)) $worktreeRoot
if ([IO.Path]::GetDirectoryName($sourceTree) -ne $worktreeRoot) { throw '只允许归档工作树根目录的直接子目录。' }
$source = Join-Path $sourceTree '.scratch/check-runs'
$null = Assert-VerificationPath $source $sourceTree
$archive = Assert-VerificationPath (Join-Path $Repository ('.scratch/check-runs/' + $ArchiveName)) (Join-Path $Repository '.scratch/check-runs')
$indexPath = Join-Path $archive 'archive-index.json'
$registered = @(& git -C $Repository worktree list --porcelain)
if ($LASTEXITCODE -ne 0) { throw '无法读取 Git 工作树。' }
$mainBranch = (& git -C $Repository branch --show-current).Trim()
function Save-ArchivePhase([string]$Phase) {
    $index.phase = $Phase; $index.updated = (Get-Date).ToUniversalTime().ToString('o')
    Save-CheckJson $indexPath $index
    Write-Host "归档阶段：$Phase；$($index.files.Count) 个文件；$archive"
}
function Assert-Merged {
    if ($index.tip -notmatch '^(?:[a-f0-9]{40}|[a-f0-9]{64})$') { throw '归档没有有效 Git 提交身份。' }
    if ($index.branch -notmatch '^codex/[a-zA-Z0-9/_-]+$' -or $index.branch -eq $mainBranch) { throw '拒绝清理集成分支或非临时分支。' }
    & git -C $Repository merge-base --is-ancestor $index.tip HEAD
    if ($LASTEXITCODE -ne 0) { throw '工作树提交尚未完整合入。' }
    $branchTip = & git -C $Repository rev-parse --verify --quiet ('refs/heads/' + $index.branch)
    if ($LASTEXITCODE -eq 0 -and $branchTip.Trim() -ne $index.tip) { throw '临时分支已变化。' }
}
if (Test-Path -LiteralPath $indexPath) {
    if (-not $Resume) { throw '归档已存在；核对后使用 -Resume，已有证据不会覆盖。' }
    $index = Get-Content -LiteralPath $indexPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($index.schemaVersion -ne 1 -or $index.sourceWorktree -ne $sourceTree -or $index.archive -ne $archive -or $index.phase -notin @('Copying','Verified','Removing','WorktreeRemoved','Complete')) { throw '归档清单身份或阶段不符。' }
} else {
    if ($Resume) { throw '没有可恢复的归档检查点。' }
    if (Test-Path -LiteralPath $archive) { throw '目标目录已存在且没有检查点，拒绝覆盖。' }
    if ($registered -notcontains ('worktree ' + $sourceTree.Replace('\','/'))) { throw '来源不是已登记的工作树。' }
    $tip = (& git -C $sourceTree rev-parse HEAD).Trim()
    $branch = (& git -C $sourceTree branch --show-current).Trim()
    $dirty = @(& git -C $sourceTree status --porcelain)
    if ($LASTEXITCODE -ne 0 -or $dirty.Count) { throw '来源工作树不干净。' }
    $files = @(Get-VerificationFiles $source | Sort-Object FullName | ForEach-Object { [pscustomobject]@{ path=[IO.Path]::GetRelativePath($source,$_.FullName); sha256=$null } })
    if (-not $files.Count) { throw '来源没有待归档证据。' }
    $index = [pscustomobject]@{ schemaVersion=1; sourceWorktree=$sourceTree; archive=$archive; tip=$tip; branch=$branch; phase='Copying'; updated=$null; files=$files; packages=@(); runCount=0; cleanupFiles=@() }
    Assert-Merged
    New-Item -ItemType Directory -Path $archive -Force | Out-Null
    Save-ArchivePhase 'Copying'
}
Assert-Merged
# 清理中断后仍先完整核验稳定归档；不依赖已经删除的来源文件。
$copying = $index.phase -eq 'Copying'
$sourceRequired = $index.phase -in @('Copying','Verified') -or ($index.phase -eq 'Removing' -and (Test-Path -LiteralPath (Join-Path $sourceTree '.git')))
if ($sourceRequired) {
    if (-not (Test-Path -LiteralPath (Join-Path $sourceTree '.git'))) { throw '来源工作树在清理开始前已失去 Git 登记。' }
    if ((& git -C $sourceTree rev-parse HEAD).Trim() -ne $index.tip -or (& git -C $sourceTree branch --show-current).Trim() -ne $index.branch) { throw '来源工作树版本或分支变化。' }
    $dirty = @(& git -C $sourceTree status --porcelain)
    if ($LASTEXITCODE -ne 0 -or $dirty.Count) { throw '来源工作树出现新改动。' }
    $inventory = @(Get-VerificationFiles $source | ForEach-Object { [IO.Path]::GetRelativePath($source,$_.FullName) } | Sort-Object)
    if (@(Compare-Object $inventory @($index.files.path | Sort-Object)).Count) { throw '来源证据文件集合变化。' }
}
$seen = @{}
$count = 0
foreach ($entry in $index.files) {
    $original = Assert-VerificationPath (Join-Path $source $entry.path) $source
    $target = Assert-VerificationPath (Join-Path $archive $entry.path) $archive
    if ($seen.ContainsKey($target) -or $target -eq $indexPath) { throw '归档清单包含重复或保留路径。' }
    $seen[$target] = $true
    if ($sourceRequired) {
        $hash = Read-PackageSha256 $original
        if ($entry.sha256 -and $entry.sha256 -ne $hash) { throw "来源文件摘要变化：$($entry.path)" }
        $entry.sha256 = $hash
    }
    if ($entry.sha256 -notmatch '^[A-Fa-f0-9]{64}$') { throw '归档没有有效逐文件摘要。' }
    if ($copying -and -not (Test-Path -LiteralPath $target)) {
        New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $original -Destination $target
    }
    if ((Read-PackageSha256 $target) -ne $entry.sha256) { throw "归档文件摘要不符：$($entry.path)" }
    $count++
    if ($count % 100 -eq 0) {
        Write-Host "逐文件核验：$count / $($index.files.Count)"
        if ($copying) { Save-CheckJson $indexPath $index }
    }
}
$packageCache = @{}
$packages = @()
$relocations = @()
$relocationPath = Join-Path $archive 'package-relocations.json'
if (Test-Path -LiteralPath $relocationPath) { $relocations = @((Get-Content -LiteralPath $relocationPath -Raw -Encoding UTF8 | ConvertFrom-Json).packages) }
foreach ($entry in @($index.files | Where-Object { [IO.Path]::GetFileName($_.path) -eq 'run.json' })) {
    $run = Get-Content -LiteralPath (Join-Path $archive $entry.path) -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($check in $run.checks) {
        foreach ($attempt in $check.attempts) {
            if ($attempt.status -eq 'Starting') { throw '启动中断需先核对身份与恢复状态。' }
            if (Test-CheckProcess $attempt) { throw "原检查进程仍运行：$($attempt.processId)" }
        }
    }
    $originalDirectory = Split-Path $run.executable -Parent
    $sourceDirectory = $originalDirectory
    $relocated = @($relocations | Where-Object { [IO.Path]::TrimEndingDirectorySeparator($_.originalDirectory) -eq [IO.Path]::TrimEndingDirectorySeparator($originalDirectory) })
    if ($relocated.Count -gt 1) { throw '受测包搬迁映射不唯一。' }
    if ($relocated.Count -eq 1) { $sourceDirectory = $relocated[0].relocatedDirectory }
    $sourceDirectory = Assert-VerificationPath $sourceDirectory $source
    $directory = Assert-VerificationPath (Join-Path $archive ([IO.Path]::GetRelativePath($source,$sourceDirectory))) $archive
    $archivedExe = Join-Path $directory ([IO.Path]::GetFileName($run.executable))
    if (-not $packageCache.ContainsKey($directory)) {
        $null = @(Get-VerificationFiles $directory)
        $packageCache[$directory] = Read-CheckPackageStamp $directory
    }
    if ($packageCache[$directory] -ne $run.packageSha256 -or (Read-PackageSha256 $archivedExe) -ne $run.sha256 -or (Read-PackageSha256 (Join-Path $directory 'checks.json')) -ne $run.catalogSha256) { throw "原运行与归档完整包不符：$($run.runId)" }
    $packages += [pscustomobject]@{ record=$entry.path; recordedExecutable=$run.executable; archivedExecutable=$archivedExe; packageSha256=$run.packageSha256 }
}
$index.packages = $packages; $index.runCount = $packages.Count
if ($copying) { Save-ArchivePhase 'Verified' }
if ($Cleanup -or $index.phase -in @('Removing','WorktreeRemoved','Complete')) {
    if ($index.phase -eq 'Verified') {
        $index.cleanupFiles = @(Get-VerificationFiles $sourceTree | Where-Object FullName -NE (Join-Path $sourceTree '.git') | ForEach-Object {
            [pscustomobject]@{ path=[IO.Path]::GetRelativePath($sourceTree,$_.FullName); sha256=(Read-PackageSha256 $_.FullName) }
        })
        Save-ArchivePhase 'Removing'
    }
    if ($index.phase -eq 'Removing') {
        Assert-Merged
        if (Test-Path -LiteralPath $sourceTree) {
            $null = Assert-VerificationPath $sourceTree $worktreeRoot
            if (-not $index.cleanupFiles.Count) { throw '缺少删除前完整工作树快照。' }
            $snapshot = @{}
            foreach ($entry in $index.cleanupFiles) {
                $file = Assert-VerificationPath (Join-Path $sourceTree $entry.path) $sourceTree
                if ($snapshot.ContainsKey($file) -or $entry.sha256 -notmatch '^[A-Fa-f0-9]{64}$') { throw '清理快照无效。' }
                $snapshot[$file] = $entry.sha256
            }
            if (Test-Path -LiteralPath (Join-Path $sourceTree '.git')) {
                $currentEvidence = @(Get-VerificationFiles $source | ForEach-Object { [IO.Path]::GetRelativePath($source,$_.FullName) } | Sort-Object)
                if (@(Compare-Object $currentEvidence @($index.files.path | Sort-Object)).Count) { throw '清理前来源证据集合变化。' }
                foreach ($entry in $index.files) {
                    if ($snapshot[(Join-Path $source $entry.path)] -ne $entry.sha256) { throw '清理前来源证据摘要变化。' }
                }
            }
            foreach ($file in @(Get-VerificationFiles $sourceTree | Where-Object FullName -NE (Join-Path $sourceTree '.git'))) {
                if (-not $snapshot.ContainsKey($file.FullName) -or (Read-PackageSha256 $file.FullName) -ne $snapshot[$file.FullName]) { throw '来源内容超出清理快照或摘要变化，保留现场。' }
            }
            if (Test-Path -LiteralPath (Join-Path $sourceTree '.git')) {
                $dirty = @(& git -C $sourceTree status --porcelain)
                if ($LASTEXITCODE -ne 0 -or $dirty.Count -or (& git -C $sourceTree rev-parse HEAD).Trim() -ne $index.tip) { throw '清理前工作树发生变化。' }
                & git -c core.longpaths=true -C $Repository worktree remove --force $sourceTree
                if ($LASTEXITCODE -ne 0) { throw 'Git 清理中断，保留 Removing 检查点；核对后 -Resume。' }
            } else {
                $registered = @(& git -C $Repository worktree list --porcelain)
                if ($LASTEXITCODE -ne 0 -or $registered -contains ('worktree ' + $sourceTree.Replace('\','/'))) { throw 'Git 登记仍存在，拒绝删除残留。' }
                $null = @(Get-VerificationFiles $sourceTree)
                Remove-Item -LiteralPath $sourceTree -Recurse -Force
            }
        }
        if (Test-Path -LiteralPath $sourceTree) { throw '工作树目录仍存在。' }
        Save-ArchivePhase 'WorktreeRemoved'
    }
    if ($index.phase -eq 'WorktreeRemoved') {
        Assert-Merged
        & git -C $Repository show-ref --verify --quiet ('refs/heads/' + $index.branch)
        if ($LASTEXITCODE -eq 0) {
            & git -C $Repository branch -d $index.branch | Out-Host
            if ($LASTEXITCODE -ne 0) { throw '已合入临时分支移除失败。' }
        }
        Save-ArchivePhase 'Complete'
    }
}
[pscustomobject]@{ phase=$index.phase; archive=$archive; files=$index.files.Count; runs=$index.runCount; packages=$packageCache.Count; sourceWorktree=$sourceTree }
} finally { if ($ownsMutex) { $mutex.ReleaseMutex() }; $mutex.Dispose() }
