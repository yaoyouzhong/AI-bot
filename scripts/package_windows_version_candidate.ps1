# Version-only candidate packaging after frozen bilingual native acceptance.
# No installation, tray launch, device access or broad regression rerun.
param([Parameter(Mandatory=$true)][string]$OutputDirectory, [string]$ScratchDirectory, [switch]$ScratchWorker)
$ErrorActionPreference = 'Stop'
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
    if ($OutputDirectory) { $workerArguments += @('-OutputDirectory', $OutputDirectory) }
    $successMarker = 'VERSION_WINDOWS_PACKAGE_OK'
    Invoke-ReleaseScratchTask $repoPath $PSCommandPath $workerArguments $successMarker
    return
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
    # Use the existing official pinned/hash/signature checks. This prepares only
    # task scratch/cache; the installer reuses/revalidates the same cache bytes.
    & (Join-Path $PSScriptRoot 'prepare_tightvnc_component.ps1') -StageDirectory (Join-Path $ScratchDirectory 'dependency-preflight') -CacheDirectory (Join-Path $repoPath 'artifacts/installer-tools/tightvnc')
    # This explicitly scoped entry reuses the accepted UI tests only when every
    # Windows input is identical to the accepted baseline, except its version.
    # It never changes the normal package_windows_local.ps1 validation path.
    $sourceRoot = Join-Path $ScratchDirectory 'src'
    python (Join-Path $PSScriptRoot 'snapshot_windows_version_candidate.py') --source $sourceCommit --output $sourceRoot
    if ($LASTEXITCODE -ne 0) { throw 'Accepted Windows source/version guard failed' }
    python (Join-Path $sourceRoot 'scripts/check_version.py') --component bridge
    if ($LASTEXITCODE -ne 0) { throw 'Candidate version mismatch' }
    $deliverableStage = Join-Path $ScratchDirectory 'out'
    function ArtifactName([string]$key,[string]$componentVersion) {
        $name = & python (Join-Path $sourceRoot 'scripts\artifact_names.py') $key $componentVersion
        if ($LASTEXITCODE -ne 0) { throw 'Artifact naming failed' }
        return $name
    }
    $stage = Join-Path $ScratchDirectory 'stage'
    dotnet publish (Join-Path $sourceRoot 'windows-app\AIBotBridge\AIBotBridge.csproj') -c Release -r win-x64 --self-contained false --disable-build-servers -o $stage
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    if (Test-Path -LiteralPath (Join-Path $stage 'Assets/DailyArt')) { throw 'Public package must not contain local artwork resources' }
    @{edition='standard';optionalArt=$true;bundledArt=$false;version=(Get-Content (Join-Path $sourceRoot 'VERSION') -Raw).Trim()} |
        ConvertTo-Json | Set-Content (Join-Path $stage 'EDITION.json') -Encoding utf8
    python (Join-Path $sourceRoot 'scripts\collect_distribution_materials.py') windows --stage $stage
    if ($LASTEXITCODE -ne 0) { throw 'Distribution materials failed validation' }
    & (Join-Path $sourceRoot 'scripts\build_windows_installer.ps1') -StageDirectory $stage -OutputDirectory $deliverableStage -CacheDirectory (Join-Path $repoPath 'artifacts\installer-tools') -ScratchDirectory $ScratchDirectory
    python -c "import pathlib,sys; sys.path.insert(0,sys.argv[1]); from collect_distribution_materials import manifest; manifest(pathlib.Path(sys.argv[2]))" $PSScriptRoot $stage
    if ($LASTEXITCODE -ne 0) { throw 'Windows file manifest failed' }
    $version = (Get-Content (Join-Path $sourceRoot 'VERSION') -Raw).Trim()
    $zip = Join-Path $deliverableStage (ArtifactName 'windows-zip' $version)
    # Python ZIP operations support long dependency-notice paths.
    python -c "import pathlib,sys,zipfile; sys.path.insert(0,sys.argv[1]); from collect_distribution_materials import filesystem_path; root=filesystem_path(pathlib.Path(sys.argv[2])); archive=zipfile.ZipFile(filesystem_path(pathlib.Path(sys.argv[3])), 'x', zipfile.ZIP_DEFLATED); [archive.write(p, p.relative_to(root).as_posix()) for p in sorted(root.rglob('*')) if p.is_file()]; archive.close()" $PSScriptRoot $stage $zip
    if ($LASTEXITCODE -ne 0) { throw 'Windows ZIP creation failed' }
    ((Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($zip)) | Set-Content -LiteralPath ($zip + '.sha256') -Encoding ascii
    # Keep the test profile and packaged Python tool beneath a short task path.
    $extracted = Join-Path $ScratchDirectory 'zip'
    python -c "import pathlib,sys,zipfile; sys.path.insert(0,sys.argv[1]); from collect_distribution_materials import filesystem_path; archive=zipfile.ZipFile(filesystem_path(pathlib.Path(sys.argv[2]))); archive.extractall(filesystem_path(pathlib.Path(sys.argv[3]))); archive.close()" $PSScriptRoot $zip $extracted
    if ($LASTEXITCODE -ne 0) { throw 'Windows ZIP extraction failed' }
    python -c "import hashlib,pathlib,sys; sys.path.insert(0,sys.argv[1]); from collect_distribution_materials import filesystem_path; root=filesystem_path(pathlib.Path(sys.argv[2])); entries=[line.split('  ',1) for line in (root/'FILES.sha256').read_text(encoding='ascii').splitlines()]; assert all(hashlib.sha256((root/name).read_bytes()).hexdigest()==expected for expected,name in entries), 'Extracted archive mismatch'; print('WINDOWS_ARCHIVE_BYTES_OK',len(entries))" $PSScriptRoot $extracted
    if ($LASTEXITCODE -ne 0) { throw 'Windows extracted archive verification failed' }
    Push-Location $extracted
    try {
        dotnet .\AIBotBridge.dll --self-test-ui-resources
        if ($LASTEXITCODE -ne 0) { throw 'Actual packaged language resources failed' }
        $actual = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $extracted 'AIBotBridge.dll')).ProductVersion.Split('+')[0]
        if ($actual -ne $version) { throw 'Actual packaged application version mismatch' }
    } finally { Pop-Location }
    Write-Output 'UNPACKED_CHECK_OK'
    python (Join-Path $sourceRoot 'scripts\collect_distribution_materials.py') source --stage (Join-Path $deliverableStage (ArtifactName 'bridge-source' $version))
    if ($LASTEXITCODE -ne 0) { throw 'Source archive failed validation' }
    $deliverables = @($zip, ($zip + '.sha256'),
        (Join-Path $deliverableStage (ArtifactName 'windows' $version)),
        (Join-Path $deliverableStage ((ArtifactName 'windows' $version) + '.sha256')),
        (Join-Path $deliverableStage (ArtifactName 'bridge-source' $version)),
        (Join-Path $deliverableStage ((ArtifactName 'bridge-source' $version) + '.sha256')))
    New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
    foreach ($file in $deliverables) {
        $outputFile = Join-Path $OutputDirectory (Split-Path $file -Leaf)
        Copy-Item -LiteralPath $file -Destination $outputFile
        if ((Get-FileHash -LiteralPath $outputFile).Hash -ne (Get-FileHash -LiteralPath $file).Hash) {
            throw "Windows package output byte mismatch: $outputFile"
        }
    }
    $manifestCount = @(Get-Content -LiteralPath (Join-Path $stage 'FILES.sha256') -Encoding ascii).Count
    $packageZip = Join-Path $OutputDirectory (Split-Path $zip -Leaf)
} finally { Pop-Location }
Write-Output "VERSION_WINDOWS_PACKAGE_OK zip=$packageZip files=$manifestCount"
