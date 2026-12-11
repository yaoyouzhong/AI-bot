# Windows narrow source-audit comparison; never compiles/publishes/installs the app.
param(
    [Parameter(Mandatory=$true)][string]$Source,
    [Parameter(Mandatory=$true)][string]$OutputRoot,
    [ValidateSet('legacy-first','batched-first')][string]$Order='legacy-first'
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$root=[IO.Path]::GetFullPath($OutputRoot)
if ($Source -cnotmatch '^[0-9a-f]{40}$') { throw 'Exact source SHA required' }
if ((git -C $repo rev-parse HEAD).Trim() -ne $Source -or @(git -C $repo status --porcelain).Count -gt 0) { throw 'Use clean exact isolated checkout' }
if (Test-Path -LiteralPath $root) { throw 'Use new benchmark output' }
New-Item -ItemType Directory -Path $root|Out-Null
$rows=@()
$names=if($Order -eq 'legacy-first'){@('legacy','batched')}else{@('batched','legacy')}
foreach($name in $names) {
    $dir=Join-Path $root $name
    New-Item -ItemType Directory -Path $dir|Out-Null
    $stdout=Join-Path $root ($name+'.stdout.log')
    $stderr=Join-Path $root ($name+'.stderr.log')
    $entry=Join-Path $PSScriptRoot 'verify_release_local.ps1'
    $arguments=@('-NoProfile','-File',('"{0}"' -f $entry),'-SnapshotOnly','-ScratchDirectory',('"{0}"' -f $dir))
    if($name -eq 'legacy'){$arguments+='-LegacySnapshotOnly'}
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $process=Start-Process powershell -ArgumentList $arguments -Wait -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    $clock.Stop()
    $lines=@(Get-Content -LiteralPath $stdout -Encoding UTF8)
    $marker=@($lines|Where-Object {$_ -like 'LOCAL_RELEASE_SNAPSHOT_OK *'}).Count
    $rows+=@{mode=$name;exitCode=$process.ExitCode;durationSeconds=$clock.Elapsed.TotalSeconds;markerCount=$marker}
    [ordered]@{source=$Source;order=$Order;phases=$rows;packageBuilt=$false;installed=$false}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $root 'benchmark.json') -Encoding utf8
    if($process.ExitCode -ne 0 -or $marker -ne 1){throw "Snapshot benchmark failed: $name exit=$($process.ExitCode)"}
}
# Compare the actual manifest/destination contents and selected inventory, not
# just a reported count or success string. No second native product build.
python (Join-Path $PSScriptRoot 'verify_snapshot_benchmark.py') $root
if($LASTEXITCODE -ne 0){throw 'Snapshot equivalence failed'}
Write-Output "WINDOWS_SOURCE_AUDIT_BENCHMARK_OK source=$Source evidence=$root"
