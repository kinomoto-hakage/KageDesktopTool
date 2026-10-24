#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
. (Join-Path $repository 'tools/windows/ReleasePackage.ps1')
. (Join-Path $repository 'tools/windows/CheckRun.ps1')
$runIds = @('20261023T203918-19d6a65d','20261023T204256-c48ca768','20261023T204505-2f281c13',
    '20261023T204627-5310ceb4','20261023T204715-d345aae0','20261023T205047-335ab887',
    '20261023T205120-5e0c4826','20261023T205217-dcb4cd9a')
$packages = @(foreach ($name in @('package-baseline','package-probe','package-peak','package-early')) {
    $directory = Join-Path $PSScriptRoot $name
    $files = @(Get-ChildItem -LiteralPath $directory -Recurse -File | Sort-Object FullName | ForEach-Object {
        [pscustomobject]@{path=[IO.Path]::GetRelativePath($directory,$_.FullName);sha256=(Read-PackageSha256 $_.FullName)}
    })
    [pscustomobject]@{name=$name;directory=$directory;packageSha256=(Read-CheckPackageStamp $directory);files=$files}
})
$runs = @(foreach ($id in $runIds) {
    $recordPath = Join-Path $repository ".scratch/check-runs/$id/run.json"
    $record = Get-Content -LiteralPath $recordPath -Raw -Encoding utf8 | ConvertFrom-Json
    $attempt = $record.checks[0].attempts[-1]
    $processState = Get-CheckProcessState $attempt
    if ($processState.state -ne 'Exited') { throw "检查尚未确认退出：$id" }
    $text = Get-Content -LiteralPath (Join-Path $attempt.evidence 'diagnostic.txt') -Raw -Encoding utf8
    $fixtureMatch = [regex]::Match($text,'夹具=([^\r\n]+)')
    $fixture = $fixtureMatch.Groups[1].Value
    if (-not $fixture -or (Test-Path -LiteralPath $fixture)) { throw "隔离目录尚未确认清理：$id" }
    $summary = @(($text -split '\r?\n') | Where-Object { $_.StartsWith('{"scenario":') } | ForEach-Object { $_ | ConvertFrom-Json })
    $package = $packages | Where-Object directory -EQ (Split-Path $record.executable -Parent)
    if ($package.packageSha256 -ne $record.packageSha256) { throw "完整包变化：$id" }
    $scenePath = Join-Path $attempt.evidence 'scene-identity.json'
    [pscustomobject]@{runId=$id;record=$recordPath;package=$package.name;sha256=$record.sha256;
        packageSha256=$record.packageSha256;catalogSha256=$record.catalogSha256;commit=$record.commit;
        processId=$attempt.processId;processStarted=$attempt.processStarted;exitCode=$attempt.exitCode;
        processState=$processState.state;fixtureRemoved=$true;recoveryLogged=$text.Contains('恢复完成');
        config=(($text -split '\r?\n') | Where-Object { $_.StartsWith('配置=') });scenarios=$summary;
        scene=if (Test-Path -LiteralPath $scenePath) {Get-Content -LiteralPath $scenePath -Raw | ConvertFrom-Json} else {$null}}
})
$sourceManifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'peak-source-manifest.json') -Raw | ConvertFrom-Json
$sourcePrefix = [IO.Path]::GetFullPath((Join-Path $repository 'src')) + [IO.Path]::DirectorySeparatorChar
$productSources = @($sourceManifest | Where-Object { $_.path.StartsWith($sourcePrefix,[StringComparison]::OrdinalIgnoreCase) })
if ($productSources.Count -lt 50) { throw '产品源码核对集合不完整。' }
foreach ($file in $productSources) {
    if ((Read-PackageSha256 $file.path) -ne $file.sha256) { throw "产品源码变化：$($file.path)" }
}
[pscustomobject]@{schemaVersion=1;collectedUtc=[DateTime]::UtcNow.ToString('o');runs=$runs;packages=$packages} |
    ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'evidence-index.json') -Encoding utf8
$runs | Select-Object runId,package,exitCode,processState,fixtureRemoved | Format-Table -AutoSize
Write-Output '已核对八次运行：原进程全部退出，隔离目录全部删除，完整包摘要均与原记录一致。'
