# Windows release leases bind a worker group to a specific directory.
$ReleaseScratchMarker = 'AI-bot.Windows.ReleaseScratch.v2'
$ReleaseScratchIdPattern = '^w-[0-9a-f]{12}$'
if (!('AIBotReleaseScratchNative' -as [type])) {
    Add-Type -LiteralPath (Join-Path $PSScriptRoot 'release_scratch_native.cs')
}

function Get-ReleaseScratchExtendedPath([string]$Path) {
    if ($Path.StartsWith('\\')) { return '\\?\UNC\' + $Path.Substring(2) }
    return '\\?\' + $Path
}

function Get-ReleaseScratchWorkerGroup([string]$Path) {
    $name = [IO.Path]::GetFileName($Path)
    if ($name -notmatch $ReleaseScratchIdPattern) { throw "Invalid release scratch directory: $Path" }
    return 'Global\AI-bot.Windows.ReleaseScratch.' + $name
}

function Enter-ReleaseScratchWorker([string]$Path) {
    [AIBotReleaseScratchNative]::EnterWorkerGroup((Get-ReleaseScratchWorkerGroup $Path))
}

function Invoke-ReleaseScratchTask([string]$RepoPath, [string]$WorkerScript, [string[]]$WorkerArguments, [string]$SuccessMarker) {
    $task = New-ReleaseScratch $RepoPath
    $workerGroup = $null
    $successLine = $null
    try {
        $workerGroup = [AIBotReleaseScratchNative]::CreateWorkerGroup((Get-ReleaseScratchWorkerGroup $task.Path))
        $argumentFile = Join-Path $task.Path 'worker-arguments.json'
        ConvertTo-Json -InputObject $WorkerArguments -Compress | Set-Content -LiteralPath $argumentFile -Encoding utf8
        & powershell -NoProfile -File (Join-Path $PSScriptRoot 'run_release_scratch_worker.ps1') -ScratchDirectory $task.Path -WorkerScript $WorkerScript |
            ForEach-Object {
                if ($_ -like "$SuccessMarker *") { $successLine = $_ }
                else { Write-Output $_ }
            }
        if ($LASTEXITCODE -ne 0) { throw "Windows release worker failed (exit code $LASTEXITCODE)" }
        if (!$successLine) { throw "Windows release worker did not report $SuccessMarker" }
    } finally {
        if ($workerGroup) { $workerGroup.Dispose() }
        Clear-ReleaseScratch $task.Lease
    }
    Write-Output $successLine
}

function Clear-ReleaseScratch([IO.FileStream]$Lease) {
    $leasePath = $Lease.Name
    $jobName = [IO.Path]::GetFileNameWithoutExtension($leasePath)
    $scratchRoot = [IO.Path]::GetDirectoryName($leasePath)
    $jobPath = Join-Path $scratchRoot $jobName
    try {
        $Lease.Position = 0
        $prefix = $ReleaseScratchMarker + ' '
        $actual = New-Object byte[] ($prefix.Length + 49)
        if ($jobName -notmatch $ReleaseScratchIdPattern -or $Lease.Length -ne $actual.Length -or
            $Lease.Read($actual, 0, $actual.Length) -ne $actual.Length) {
            throw "Unrecognized release scratch lease: $leasePath"
        }
        $claim = [Text.Encoding]::ASCII.GetString($actual)
        if (!$claim.StartsWith($prefix, [StringComparison]::Ordinal) -or
            $claim.Substring($prefix.Length) -cnotmatch '^[0-9a-f]{16}:[0-9a-f]{32}$') {
            throw "Unrecognized release scratch lease: $leasePath"
        }
        if ([AIBotReleaseScratchNative]::WorkerGroupExists((Get-ReleaseScratchWorkerGroup $jobPath))) {
            throw "Release scratch worker group is still active: $jobPath"
        }
        if (Test-Path -LiteralPath $jobPath) {
            $folder = Get-Item -LiteralPath $jobPath -Force
            if (!$folder.PSIsContainer -or $folder.FullName -ne $jobPath -or
                ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Unexpected release scratch directory: $jobPath"
            }
            # Windows PowerShell's filesystem provider cannot enumerate deeply
            # nested self-test data. Use extended paths for the checked tree.
            $extendedPath = Get-ReleaseScratchExtendedPath $jobPath
            $directory = [AIBotReleaseScratchNative]::OpenDirectory($extendedPath, $true)
            try {
                $identity = [AIBotReleaseScratchNative]::Identity($directory)
                if ($claim -cne ($prefix + $identity)) { throw "Release scratch directory identity changed: $jobPath" }
                if ([IO.File]::GetAttributes($extendedPath) -band [IO.FileAttributes]::ReparsePoint) {
                    throw "Unexpected release scratch directory: $jobPath"
                }
                $directories = [Collections.Generic.Stack[string]]::new()
                $readonlyPaths = [Collections.Generic.List[string]]::new()
                $directories.Push($extendedPath)
                while ($directories.Count) {
                    foreach ($item in [IO.Directory]::GetFileSystemEntries($directories.Pop())) {
                        $attributes = [IO.File]::GetAttributes($item)
                        if ($attributes -band [IO.FileAttributes]::ReparsePoint) {
                            throw "Release scratch directory contains a link: $jobPath"
                        }
                        if ($attributes -band [IO.FileAttributes]::Directory) { $directories.Push($item) }
                        if ($attributes -band [IO.FileAttributes]::ReadOnly) { $readonlyPaths.Add($item) }
                    }
                }
                foreach ($item in $readonlyPaths) {
                    [IO.File]::SetAttributes($item, ([IO.File]::GetAttributes($item) -band (-bnot [IO.FileAttributes]::ReadOnly)))
                }
                foreach ($item in [IO.Directory]::GetFileSystemEntries($extendedPath)) {
                    if ([IO.File]::GetAttributes($item) -band [IO.FileAttributes]::Directory) {
                        [IO.Directory]::Delete($item, $true)
                    } else {
                        [IO.File]::Delete($item)
                    }
                }
                [AIBotReleaseScratchNative]::DeleteEmptyDirectory($directory)
            } finally {
                $directory.Dispose()
            }
        }
        if (Test-Path -LiteralPath $jobPath) { throw "Release scratch directory still exists: $jobPath" }
    } finally {
        $Lease.Dispose()
    }
    # Another invocation may briefly obtain the lease after the job is gone.
    # A leftover lease is safe to retry on the next run.
    try { [IO.File]::Delete($leasePath) }
    catch [IO.IOException] { Write-Warning "Release scratch lease remains: $leasePath" }
    Write-Output "RELEASE_SCRATCH_CLEAN_OK path=$jobPath"
}

function New-ReleaseScratch([string]$RepoPath) {
    $artifacts = Join-Path ([IO.Path]::GetFullPath($RepoPath)) 'artifacts'
    $scratchRoot = Join-Path $artifacts 'scratch'
    foreach ($directory in @($artifacts, $scratchRoot)) {
        [IO.Directory]::CreateDirectory($directory) | Out-Null
        $folder = Get-Item -LiteralPath $directory -Force
        if (!$folder.PSIsContainer -or ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected release scratch parent: $directory"
        }
    }
    foreach ($candidate in Get-ChildItem -LiteralPath $scratchRoot -Filter 'w-*.lease' -File) {
        if ($candidate.BaseName -notmatch $ReleaseScratchIdPattern -or
            ($candidate.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
        try {
            $previous = [IO.File]::Open($candidate.FullName, 'Open', 'ReadWrite', 'None')
        } catch [IO.IOException] {
            continue # The task is active, or another process already cleaned it.
        }
        try { Clear-ReleaseScratch $previous | Out-Host }
        catch { Write-Warning "Release scratch cleanup remains pending: $_" }
    }

    $jobName = 'w-' + [Guid]::NewGuid().ToString('N').Substring(0,12)
    $jobPath = Join-Path $scratchRoot $jobName
    if (Test-Path -LiteralPath $jobPath) { throw "Release scratch directory already exists: $jobPath" }
    $lease = [IO.File]::Open((Join-Path $scratchRoot ($jobName + '.lease')), 'CreateNew', 'ReadWrite', 'None')
    try {
        New-Item -ItemType Directory -Path $jobPath -ErrorAction Stop | Out-Null
        $directory = [AIBotReleaseScratchNative]::OpenDirectory((Get-ReleaseScratchExtendedPath $jobPath), $false)
        try {
            $identity = [AIBotReleaseScratchNative]::Identity($directory)
        } finally {
            $directory.Dispose()
        }
        $marker = [Text.Encoding]::ASCII.GetBytes($ReleaseScratchMarker + ' ' + $identity)
        $lease.Write($marker, 0, $marker.Length)
        $lease.Flush()
    } catch {
        $lease.Dispose()
        throw
    }
    [pscustomobject]@{ Path = $jobPath; Lease = $lease }
}
