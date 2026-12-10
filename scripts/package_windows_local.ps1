param([switch]$Firmware, [string]$OutputDirectory, [string]$ScratchDirectory, [switch]$ScratchWorker, [switch]$PreflightOnly, [switch]$InstallerOnly, [string]$DependencyCacheDirectory)
$ErrorActionPreference = 'Stop'
if ($InstallerOnly -and $Firmware) { throw 'InstallerOnly is for bridge-only direct release packaging' }
$repoPath = Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'release_scratch.ps1')
if ($ScratchWorker) { Enter-ReleaseScratchWorker $ScratchDirectory }
$scratchRoot = Join-Path $repoPath 'artifacts\scratch'
if ($OutputDirectory) {
    $OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
    if ($OutputDirectory.TrimEnd('\') -eq $scratchRoot -or
        $OutputDirectory.StartsWith($scratchRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Package output must be outside release scratch'
    }
    if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new output directory' }
}
if (!$ScratchWorker) {
    $workerArguments = @()
    if ($Firmware) { $workerArguments += '-Firmware' }
    if ($InstallerOnly) { $workerArguments += '-InstallerOnly' }
    if ($OutputDirectory) { $workerArguments += @('-OutputDirectory', $OutputDirectory) }
    if ($PreflightOnly) { $workerArguments += '-PreflightOnly' }
    if ($DependencyCacheDirectory) { $workerArguments += @('-DependencyCacheDirectory', [IO.Path]::GetFullPath($DependencyCacheDirectory)) }
    $successMarker = if ($PreflightOnly) { 'LOCAL_WINDOWS_PREFLIGHT_OK' } else { 'LOCAL_WINDOWS_PACKAGE_OK' }
    Invoke-ReleaseScratchTask $repoPath $PSCommandPath $workerArguments $successMarker
    return
}
$cacheDirectory = if ($DependencyCacheDirectory) { [IO.Path]::GetFullPath($DependencyCacheDirectory) } else { Join-Path $repoPath 'artifacts\installer-tools' }
if ($cacheDirectory.TrimEnd('\') -eq $scratchRoot -or $cacheDirectory.StartsWith($scratchRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Dependency cache must be outside release scratch'
}
$phaseClock = [Diagnostics.Stopwatch]::StartNew()
function Complete-ReleasePhase([string]$Name) {
    Write-Output "WINDOWS_RELEASE_PHASE phase=$Name elapsedMs=$($phaseClock.ElapsedMilliseconds)"
    $phaseClock.Restart()
}
Push-Location $repoPath
try {
    if (!$OutputDirectory) {
        $OutputDirectory = Join-Path $repoPath ('artifacts\windows-package-' + (Split-Path $ScratchDirectory -Leaf))
    }
    $sourceCommit = if ($env:AIBOT_RELEASE_SOURCE) { $env:AIBOT_RELEASE_SOURCE } elseif ($env:GITHUB_SHA) { $env:GITHUB_SHA } else { (git rev-parse HEAD).Trim() }
    python (Join-Path $PSScriptRoot 'native_release_preflight.py') native-probe --repo $repoPath --source $sourceCommit --platform windows
    if ($LASTEXITCODE -ne 0) { throw 'Native checkout/write preflight failed' }
    # Fail before the long native build on known launch-path/dependency blockers.
    python (Join-Path $PSScriptRoot 'native_release_preflight.py') windows-path --scratch $ScratchDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Native path budget exceeded; use a shorter isolated checkout' }
    Complete-ReleasePhase 'checkout-path-preflight'
    # Use the existing official pinned/hash/signature checks. This prepares only
    # task scratch/cache; the installer reuses/revalidates the same cache bytes.
    & (Join-Path $PSScriptRoot 'prepare_tightvnc_component.ps1') -StageDirectory (Join-Path $ScratchDirectory 'dependency-preflight') -CacheDirectory (Join-Path $cacheDirectory 'tightvnc')
    Complete-ReleasePhase 'tightvnc-verified-cache-preflight'
    # Both modes consume the fresh checks in this same worker. An earlier
    # preflight-only receipt never skips rechecking the current scratch/cache.
    Write-Output "LOCAL_WINDOWS_PREFLIGHT_OK source=$sourceCommit; buildStarted=false; nativeAcceptance=false"
    if ($PreflightOnly) { return }
    # Copy and audit source without compiling a second pre-publish app.
    # Only the final published payload receives the isolated public self-test.
    $verifyArguments = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'verify_release_local.ps1'), '-ScratchDirectory', $ScratchDirectory, '-SnapshotOnly')
    if ($Firmware) { $verifyArguments += '-Firmware' }
    & powershell @verifyArguments
    if ($LASTEXITCODE -ne 0) { throw 'Local verification failed' }
    Complete-ReleasePhase 'snapshot-and-source-audit'
    $sourceRoot = Join-Path $ScratchDirectory 'src'
    $deliverableStage = Join-Path $ScratchDirectory 'out'
    function ArtifactName([string]$key,[string]$componentVersion) {
        $name = & python (Join-Path $sourceRoot 'scripts\artifact_names.py') $key $componentVersion
        if ($LASTEXITCODE -ne 0) { throw 'Artifact naming failed' }
        return $name
    }
    $stage = Join-Path $ScratchDirectory 'stage'
    dotnet publish (Join-Path $sourceRoot 'windows-app\AIBotBridge\AIBotBridge.csproj') -c Release -r win-x64 --self-contained false --disable-build-servers -o $stage
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    Complete-ReleasePhase 'dotnet-publish'
    if (Test-Path -LiteralPath (Join-Path $stage 'Assets/DailyArt')) { throw 'Public package must not contain local artwork resources' }
    @{edition='standard';optionalArt=$true;bundledArt=$false;version=(Get-Content (Join-Path $sourceRoot 'VERSION') -Raw).Trim()} |
        ConvertTo-Json | Set-Content (Join-Path $stage 'EDITION.json') -Encoding utf8
    python (Join-Path $sourceRoot 'scripts\collect_distribution_materials.py') windows --stage $stage
    if ($LASTEXITCODE -ne 0) { throw 'Distribution materials failed validation' }
    & (Join-Path $sourceRoot 'scripts\build_windows_installer.ps1') -StageDirectory $stage -OutputDirectory $deliverableStage -CacheDirectory $cacheDirectory -ScratchDirectory $ScratchDirectory
    Complete-ReleasePhase 'installer-and-distribution'
    $version = (Get-Content (Join-Path $sourceRoot 'VERSION') -Raw).Trim()
    $firmwareVersion = (Get-Content (Join-Path $sourceRoot 'esp8266\VERSION') -Raw).Trim()
    $zip = Join-Path $deliverableStage (ArtifactName 'windows-zip' $version)
    # Python ZIP operations support long dependency-notice paths.
    python -c "import pathlib,sys,zipfile; sys.path.insert(0,sys.argv[1]); from collect_distribution_materials import filesystem_path; root=filesystem_path(pathlib.Path(sys.argv[2])); archive=zipfile.ZipFile(filesystem_path(pathlib.Path(sys.argv[3])), 'x', zipfile.ZIP_DEFLATED); [archive.write(p, p.relative_to(root).as_posix()) for p in sorted(root.rglob('*')) if p.is_file()]; archive.close()" $PSScriptRoot $stage $zip
    if ($LASTEXITCODE -ne 0) { throw 'Windows ZIP creation failed' }
    ((Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($zip)) | Set-Content -LiteralPath ($zip + '.sha256') -Encoding ascii
    # Keep the test profile and packaged Python tool beneath a short task path.
    $extracted = Join-Path $ScratchDirectory 'zip'
    python -c "import pathlib,sys,zipfile; sys.path.insert(0,sys.argv[1]); from collect_distribution_materials import filesystem_path; archive=zipfile.ZipFile(filesystem_path(pathlib.Path(sys.argv[2]))); archive.extractall(filesystem_path(pathlib.Path(sys.argv[3]))); archive.close()" $PSScriptRoot $zip $extracted
    if ($LASTEXITCODE -ne 0) { throw 'Windows ZIP extraction failed' }
    python -c "import pathlib,sys; sys.path.insert(0,sys.argv[1]); from collect_distribution_materials import verify_manifest; print('WINDOWS_ARCHIVE_BYTES_OK',verify_manifest(pathlib.Path(sys.argv[2])))" $PSScriptRoot $extracted
    if ($LASTEXITCODE -ne 0) { throw 'Windows extracted archive verification failed' }
    Complete-ReleasePhase 'zip-extract-manifest'
    Push-Location $extracted
    try {
        powershell -NoProfile -File (Join-Path $sourceRoot 'scripts\run_public_self_test.ps1') -BridgeDll .\AIBotBridge.dll
        if ($LASTEXITCODE -ne 0) { throw 'Extracted package regression failed' }
        dotnet .\AIBotBridge.dll --self-test-flash-tool
        if ($LASTEXITCODE -ne 0) { throw 'Offline bundled flashing tool failed' }
    } finally { Pop-Location }
    Write-Output 'UNPACKED_CHECK_OK'
    Complete-ReleasePhase 'public-and-flash-self-tests'
    if (!$InstallerOnly) {
        python (Join-Path $sourceRoot 'scripts\collect_distribution_materials.py') source --stage (Join-Path $deliverableStage (ArtifactName 'bridge-source' $version))
        if ($LASTEXITCODE -ne 0) { throw 'Source archive failed validation' }
    }
    if ($Firmware) {
        python (Join-Path $sourceRoot 'scripts\collect_distribution_materials.py') firmware --stage (Join-Path $deliverableStage ([IO.Path]::GetFileNameWithoutExtension((ArtifactName 'esp8266' $firmwareVersion))))
        if ($LASTEXITCODE -ne 0) { throw 'Firmware materials failed validation' }
    }
    $setup = Join-Path $deliverableStage (ArtifactName 'windows' $version)
    $deliverables = @($setup, ($setup + '.sha256'))
    if ($InstallerOnly) {
        # Keep exact payload/source inventories for native acceptance and handoff.
        # They are internal evidence, not additional public release assets.
        $deliverables += (Join-Path $stage 'FILES.sha256'), (Join-Path $sourceRoot 'SOURCE_FILES.sha256')
    } else {
        $deliverables += $zip, ($zip + '.sha256'),
            (Join-Path $deliverableStage (ArtifactName 'bridge-source' $version)),
            (Join-Path $deliverableStage ((ArtifactName 'bridge-source' $version) + '.sha256'))
    }
    if ($Firmware) {
        $deliverables += (Join-Path $deliverableStage (ArtifactName 'esp8266' $firmwareVersion)),
            (Join-Path $deliverableStage ((ArtifactName 'esp8266' $firmwareVersion) + '.sha256'))
    }
    New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
    foreach ($file in $deliverables) {
        $outputFile = Join-Path $OutputDirectory (Split-Path $file -Leaf)
        Copy-Item -LiteralPath $file -Destination $outputFile
        if ((Get-FileHash -LiteralPath $outputFile).Hash -ne (Get-FileHash -LiteralPath $file).Hash) {
            throw "Windows package output byte mismatch: $outputFile"
        }
    }
    Complete-ReleasePhase 'archive-and-output-copy'
    $manifestCount = @(Get-Content -LiteralPath (Join-Path $stage 'FILES.sha256') -Encoding ascii).Count
    $packageSetup = Join-Path $OutputDirectory (Split-Path $setup -Leaf)
    if (!$InstallerOnly) { $packageZip = Join-Path $OutputDirectory (Split-Path $zip -Leaf) }
} finally { Pop-Location }
if ($InstallerOnly) {
    Write-Output "LOCAL_WINDOWS_PACKAGE_OK setup=$packageSetup files=$manifestCount; internal inventories retained; nativeAcceptance=false"
} else {
    Write-Output "LOCAL_WINDOWS_PACKAGE_OK zip=$packageZip files=$manifestCount"
}
