#requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][ValidatePattern('^[a-z0-9-]+$')][string]$Name)

$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
Push-Location $repository
try {
    . ./tools/windows/CheckRun.ps1
    . ./tools/windows/ReleasePackage.ps1
    $evidence = Join-Path $repository ".scratch/check-runs/backdrop-restart-20261031/$Name"
    if (Test-Path -LiteralPath $evidence) { throw '构建身份目录已存在，请使用新名称。' }
    New-Item -ItemType Directory -Path $evidence | Out-Null
    $commit = (& git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw '无法读取源码提交。' }
    & git diff --binary HEAD -- src tests tools | Set-Content -LiteralPath (Join-Path $evidence 'source.diff') -Encoding utf8
    $paths = @(& rg --files src tests tools | Sort-Object)
    if ($LASTEXITCODE -ne 0) { throw '无法枚举源码和资源。' }
    $sources = @($paths | ForEach-Object { [pscustomobject]@{ path = $_; sha256 = Read-PackageSha256 $_ } })
    # 快照包含新增而尚未提交的检查文件，不能只记录 git status 中的路径。
    $archive = [IO.Compression.ZipFile]::Open((Join-Path $evidence 'source.zip'), [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $paths) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $repository $path), $path.Replace('\','/')) | Out-Null
        }
    } finally { $archive.Dispose() }
    Save-CheckJson (Join-Path $evidence 'source.json') ([pscustomobject]@{
        commit = $commit; created = [DateTime]::UtcNow.ToString('o')
        workingTree = @(& git status --short); files = $sources
    })
    $package = Join-Path $repository ".scratch/manual-review/$Name"
    & ./tools/windows/prepare-manual-review.ps1 -OutputDirectory $package *> (Join-Path $evidence 'build.log')
    foreach ($source in $sources) {
        if ((Read-PackageSha256 $source.path) -ne $source.sha256) { throw "构建期间源码变化：$($source.path)" }
    }
    Save-CheckJson (Join-Path $evidence 'package.json') ([pscustomobject]@{
        commit = $commit; package = $package; packageSha256 = Read-CheckPackageStamp $package
        exeSha256 = Read-PackageSha256 (Join-Path $package 'KageDesktopTool.exe')
        dllSha256 = Read-PackageSha256 (Join-Path $package 'KageDesktopTool.dll')
        source = Join-Path $evidence 'source.json'; sourceArchiveSha256 = Read-PackageSha256 (Join-Path $evidence 'source.zip')
    })
    Write-Output "完整包：$package；源码与包身份：$evidence"
} finally { Pop-Location }
