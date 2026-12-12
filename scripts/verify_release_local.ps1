param([switch]$Firmware, [string]$ScratchDirectory, [switch]$ScratchWorker, [switch]$SnapshotOnly, [switch]$LegacySnapshotOnly)
$ErrorActionPreference = 'Stop'
$repoPath = Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'release_scratch.ps1')
if ($LegacySnapshotOnly -and (!$SnapshotOnly -or $Firmware)) { throw 'LegacySnapshotOnly is exclusively a bridge snapshot benchmark' }
if ($SnapshotOnly -and (!$ScratchDirectory -or $ScratchWorker)) { throw 'SnapshotOnly is for the isolated package worker only' }
if ($ScratchWorker) { Enter-ReleaseScratchWorker $ScratchDirectory }
if (!$ScratchDirectory) {
    $workerArguments = @()
    if ($Firmware) { $workerArguments += '-Firmware' }
    Invoke-ReleaseScratchTask $repoPath $PSCommandPath $workerArguments 'LOCAL_RELEASE_CHECK_OK'
    return
}
$auditPath = Join-Path $ScratchDirectory 'src'
if ($SnapshotOnly -and !$Firmware -and !$LegacySnapshotOnly) {
    # Clean bridge package worker: same audits, one batched snapshot/manifest.
    # No package can proceed until every parallel check actually exits 0.
    python (Join-Path $PSScriptRoot 'snapshot_release_source.py') --repo $repoPath --output $auditPath
    if ($LASTEXITCODE -ne 0) { throw 'Isolated source audit or snapshot failed' }
    Write-Output "LOCAL_RELEASE_SNAPSHOT_OK snapshot=$auditPath firmware=$Firmware; nativeAcceptance=false"
    return
}

# Never build over the resident bridge's files or send it an exit signal.
Push-Location $repoPath
try {
    python scripts/download_catalog.py check
    if ($LASTEXITCODE -ne 0) { throw 'Complete download index is stale or incomplete' }
    python scripts/test_download_catalog.py
    if ($LASTEXITCODE -ne 0) { throw 'Download index boundary tests failed' }
    python scripts/check_version.py --component bridge
    if ($LASTEXITCODE -ne 0) { throw 'Version check failed' }
    if ($Firmware) {
        python scripts/check_version.py --component esp8266
        if ($LASTEXITCODE -ne 0) { throw 'ESP8266 version check failed' }
    }
    python scripts/check_public_content.py
    if ($LASTEXITCODE -ne 0) { throw 'Public content guard failed' }
    python scripts/collect_distribution_materials.py verify
    if ($LASTEXITCODE -ne 0) { throw 'Distribution evidence failed' }
    python scripts/test_release_packaging.py
    if ($LASTEXITCODE -ne 0) { throw 'Packaging boundary tests failed' }
    $files = git -c "safe.directory=$($repoPath.Replace('\','/'))" ls-files --cached --others --exclude-standard
    if ($LASTEXITCODE -ne 0) { throw 'Source inventory failed' }
    # Optional gallery data and the standalone TAB5 source are packaged separately.
    $files = @($files | Where-Object {
        $_ -notlike 'tab5/*' -and
        # Match the bridge benchmark inventory. Keep the full source audits above.
        (!$SnapshotOnly -or $_ -notmatch '^docs/development/(?:tab5-\d+(?:-r\d+)?-source/.+|tab5-[\d.]+-ui-source)\.zip$') -and
        $_ -notlike 'windows-app/AIBotBridge/Assets/DailyArt/*' -and
        $_ -notlike 'docs/art-guides/*' -and
        $_ -notmatch '^docs/development/(?:CALLIGRAPHY-ORIGINALS|ART-LOOKING-AUDIT|TAB5-CALLIGRAPHY-ORIGINALS)' -and
        $_ -notmatch '^docs/TAB5-(?:CALLIGRAPHY|PAINTING|CHINESE-ART)-' -and
        $_ -notmatch '^scripts/(?:prepare_daily_art|verify_daily_art_year)\.py$'
    })
    New-Item -ItemType Directory -Path $auditPath | Out-Null
    foreach ($file in ($files | Sort-Object -Unique)) {
        $source = Join-Path $repoPath $file
        if (!(Test-Path -LiteralPath $source -PathType Leaf)) { continue }
        $target = [IO.Path]::GetFullPath((Join-Path $auditPath $file))
        if (!$target.StartsWith($auditPath + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Source path escaped audit directory' }
        New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
        Copy-Item -LiteralPath $source -Destination $target
    }
    Push-Location $auditPath
    try {
        if (!$SnapshotOnly) {
            dotnet build windows-app/AIBotBridge/AIBotBridge.csproj -c Release --nologo --disable-build-servers
            if ($LASTEXITCODE -ne 0) { throw 'Isolated Windows build failed' }
            # Use the console host so PowerShell waits and preserves output/exit codes.
            powershell -NoProfile -File scripts/run_public_self_test.ps1 -BridgeDll .\windows-app\AIBotBridge\bin\Release\net8.0-windows10.0.19041.0\AIBotBridge.dll
            if ($LASTEXITCODE -ne 0) { throw 'Public self-test failed' }
        }
        if ($Firmware) {
            python -m platformio run -d esp8266
            if ($LASTEXITCODE -ne 0) { throw 'Isolated firmware build failed' }
        }
        $sourceManifest = @($files | Sort-Object -Unique | ForEach-Object {
            $copy = Join-Path $auditPath $_
            if (Test-Path -LiteralPath $copy -PathType Leaf) {
                (Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Replace('\','/')
            }
        })
        $sourceManifest | Set-Content -LiteralPath (Join-Path $auditPath 'SOURCE_FILES.sha256') -Encoding utf8
    } finally { Pop-Location }
    if ($ScratchWorker) {
        $evidence = Join-Path $repoPath ('artifacts\release-verification-' + (Split-Path $ScratchDirectory -Leaf))
        New-Item -ItemType Directory -Path $evidence | Out-Null
        Copy-Item -LiteralPath (Join-Path $auditPath 'SOURCE_FILES.sha256') -Destination $evidence
    }
} finally { Pop-Location }
if ($ScratchWorker) {
    Write-Output "LOCAL_RELEASE_CHECK_OK evidence=$evidence firmware=$Firmware"
} elseif ($SnapshotOnly) {
    Write-Output "LOCAL_RELEASE_SNAPSHOT_OK snapshot=$auditPath firmware=$Firmware; nativeAcceptance=false"
} else {
    Write-Output "LOCAL_RELEASE_CHECK_OK snapshot=$auditPath firmware=$Firmware"
}
