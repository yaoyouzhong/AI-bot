# Windows release tasks own only the directories named by their lease files.
$ReleaseScratchMarker = 'AI-bot.Windows.ReleaseScratch.v1'
$ReleaseScratchIdPattern = '^w-[0-9a-f]{12}$'

function Clear-ReleaseScratch([IO.FileStream]$Lease) {
    $leasePath = $Lease.Name
    $jobName = [IO.Path]::GetFileNameWithoutExtension($leasePath)
    $scratchRoot = [IO.Path]::GetDirectoryName($leasePath)
    $jobPath = Join-Path $scratchRoot $jobName
    try {
        $Lease.Position = 0
        $marker = [Text.Encoding]::ASCII.GetBytes($ReleaseScratchMarker)
        $actual = New-Object byte[] $marker.Length
        if ($jobName -notmatch $ReleaseScratchIdPattern -or $Lease.Length -ne $marker.Length -or
            $Lease.Read($actual, 0, $actual.Length) -ne $actual.Length -or
            [Text.Encoding]::ASCII.GetString($actual) -cne $ReleaseScratchMarker) {
            throw "Unrecognized release scratch lease: $leasePath"
        }
        if (Test-Path -LiteralPath $jobPath) {
            $folder = Get-Item -LiteralPath $jobPath -Force
            if (!$folder.PSIsContainer -or $folder.FullName -ne $jobPath -or
                ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Unexpected release scratch directory: $jobPath"
            }
            # Windows PowerShell's filesystem provider cannot enumerate deeply
            # nested self-test data. Use extended paths for the checked tree.
            $extendedPath = if ($jobPath.StartsWith('\\')) {
                '\\?\UNC\' + $jobPath.Substring(2)
            } else {
                '\\?\' + $jobPath
            }
            $directories = [Collections.Generic.Stack[string]]::new()
            $readonlyPaths = [Collections.Generic.List[string]]::new()
            $directories.Push($extendedPath)
            while ($directories.Count) {
                foreach ($item in [IO.Directory]::EnumerateFileSystemEntries($directories.Pop())) {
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
            [IO.Directory]::Delete($extendedPath, $true)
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
        $marker = [Text.Encoding]::ASCII.GetBytes($ReleaseScratchMarker)
        $lease.Write($marker, 0, $marker.Length)
        $lease.Flush()
        New-Item -ItemType Directory -Path $jobPath -ErrorAction Stop | Out-Null
    } catch {
        $lease.Dispose()
        throw
    }
    [pscustomobject]@{ Path = $jobPath; Lease = $lease }
}
