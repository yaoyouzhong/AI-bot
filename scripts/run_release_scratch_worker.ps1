param(
    [Parameter(Mandatory=$true)][string]$ScratchDirectory,
    [Parameter(Mandatory=$true)][string]$WorkerScript
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'release_scratch.ps1')

# Keep the name open independently of both the caller and its worker. Windows
# can retire the name when the last handle closes while the job still has members.
$group = [AIBotReleaseScratchNative]::HoldWorkerGroup((Get-ReleaseScratchWorkerGroup $ScratchDirectory))
try {
    $workerArguments = @(Get-Content -LiteralPath (Join-Path $ScratchDirectory 'worker-arguments.json') -Raw | ConvertFrom-Json)
    & powershell -NoProfile -File $WorkerScript -ScratchDirectory $ScratchDirectory -ScratchWorker @workerArguments
    $exitCode = $LASTEXITCODE
} finally {
    try {
        while ([AIBotReleaseScratchNative]::ActiveWorkers($group) -gt 0) {
            Start-Sleep -Milliseconds 100
        }
    } finally {
        $group.Dispose()
    }
}
exit $exitCode
