# Run in a fresh process. No native Restart Manager or installed files.
param([string]$Library = (Join-Path $PSScriptRoot '../windows-app/installer/payload_transaction.ps1'))
$ErrorActionPreference = 'Stop'
class InstallerLocks {
    static [string]$Case
    static [int]$Ended
    static [int] RmStartSession([ref]$session,[int]$flags,[Text.StringBuilder]$key) {
        if ([InstallerLocks]::Case -eq 'start') { return 5 }
        $session.Value = 1
        return 0
    }
    static [int] RmRegisterResources($session,$count,$paths,$n,$apps,$m,$names) {
        if ([InstallerLocks]::Case -eq 'register') { return 5 }
        return 0
    }
    static [int] RmGetList($session,[ref]$needed,[ref]$count,$apps,[ref]$reasons) {
        if ([InstallerLocks]::Case -eq 'slow') { Start-Sleep -Milliseconds 100; return 5 }
        if ([InstallerLocks]::Case -eq 'pending') { return 234 }
        return 0
    }
    static [int] RmEndSession($session) { [InstallerLocks]::Ended++; return 0 }
}
. $Library -Mode Library
$file = [IO.Path]::GetTempFileName()
try {
    foreach ($case in 'start','register','slow','pending','locked','free') {
        [InstallerLocks]::Case = $case
        [InstallerLocks]::Ended = 0
        $log = @()
        $errorSeen = ''
        $handle = $null
        if ($case -eq 'locked') { $handle = [IO.File]::Open($file,'Open','Read','None') }
        try {
            Wait-PayloadRelease @($file) -TimeoutMs 30 -InspectionInitialized | ForEach-Object { $log += $_ }
        } catch { $errorSeen = $_.Exception.Message }
        finally { if ($handle) { $handle.Dispose() } }
        $summary = @($log | Where-Object { $_ -like 'INSTALLER_LOCK_TIMING *' })
        if ($summary.Count -ne 1 -or $summary[0].Contains($file)) { throw "Invalid timing record for $case" }
        $line = $summary[0]
        if ([InstallerLocks]::Ended -ne [int]($case -ne 'start')) { throw "Session cleanup: $case" }
        if ($case -eq 'free') {
            if ($errorSeen -or $line -notmatch 'result=released') { throw 'Free file blocked' }
        } elseif ($case -in 'locked','pending') {
            if ($errorSeen -notlike 'Installed payload is still in use*' -or $line -notmatch 'result=timeout') { throw "Timeout missing: $case" }
            if ($case -eq 'locked' -and $line -notmatch 'exclusiveBlocked=1 ') { throw 'Exclusive collision missing' }
            if ($case -eq 'pending' -and $line -notmatch 'liveOrPending=1 ') { throw 'Pending session missing' }
        } else {
            if ($errorSeen -notlike 'Cannot *file holders*' -or $line -notmatch 'result=error') { throw "Expected inspection failure: $case" }
            if ($case -eq 'slow' -and ($line -notmatch 'maxListMs=(\d+)' -or [int]$Matches[1] -lt 80)) { throw 'Slow query missing' }
        }
        "$case $line"
    }
} finally { [IO.File]::Delete($file) }
