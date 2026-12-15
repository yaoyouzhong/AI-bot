# Runs only from the elevated setup. The core functions are also exercised with
# isolated fixtures; the command entry point always fixes the Program Files root.
param([ValidateSet('Library','Preflight','Begin','Rollback','Commit')][string]$Mode = 'Library',
    [string]$NextInventory, [string]$LegacyInventory, [string]$TransactionDirectory,
    [string]$ProgramsDirectory, [string]$DesktopDirectory, [string]$InstalledUninstaller)
$ErrorActionPreference = 'Stop'

function Resolve-PayloadPath([string]$Root, [string]$Name) {
    if (!$Name -or $Name -match '[:\\<>"|?*\x00-\x1f]' -or $Name.StartsWith('/')) {
        throw 'Invalid payload path'
    }
    foreach ($part in $Name.Split('/')) {
        if ($part -in '', '.', '..' -or $part.EndsWith('.') -or $part.EndsWith(' ') -or $part -match '^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)') {
            throw 'Invalid payload path'
        }
    }
    $path = [IO.Path]::GetFullPath([IO.Path]::Combine($Root,$Name))
    # Avoid provider/pipeline setup for each ancestor, but still inspect every
    # component on every call. Only a genuinely missing component is allowed;
    # a link (even a dangling one), access denial or other IO error fails closed.
    $parent = $path
    while ($parent -and $parent -ne $Root) {
        try { $attributes = [IO.File]::GetAttributes($parent) }
        catch [IO.FileNotFoundException] { $parent = [IO.Path]::GetDirectoryName($parent); continue }
        catch [IO.DirectoryNotFoundException] { $parent = [IO.Path]::GetDirectoryName($parent); continue }
        if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Payload link refused' }
        $parent = [IO.Path]::GetDirectoryName($parent)
    }
    if ($parent -ne $Root) { throw 'Payload path escaped root' }
    return $path
}
# Use a fresh native attribute query *after* Resolve-PayloadPath. This retains
# the independent existence/type check without PowerShell provider setup or
# caching any verdict between transaction stages. Unexpected IO errors fail.
function Get-PayloadPathKind([string]$Path) {
    try { $attributes = [IO.File]::GetAttributes($Path) }
    catch [IO.FileNotFoundException] { return 'Missing' }
    catch [IO.DirectoryNotFoundException] { return 'Missing' }
    if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Payload link refused' }
    if ($attributes -band [IO.FileAttributes]::Directory) { return 'Directory' }
    return 'File'
}
function Read-PayloadInventory([string]$Path) {
    $files = @{}
    if ((Get-Item -LiteralPath $Path).Length -gt 2MB) { throw 'Inventory too large' }
    foreach ($line in [IO.File]::ReadAllLines($Path)) {
        if ($line -cnotmatch '^([a-fA-F0-9]{64})  (.+)$') { throw 'Invalid inventory' }
        $hash = $Matches[1]; $name = $Matches[2]
        $null = Resolve-PayloadPath ([IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)) $name
        if ($files.ContainsKey($name)) { throw 'Duplicate inventory member' }
        $files[$name] = $hash.ToLowerInvariant()
        if ($files.Count -gt 10000) { throw 'Inventory too large' }
    }
    return $files
}
function Get-PayloadHash([string]$Path) {
    # Use the framework directly: a nested Windows PowerShell can inherit a
    # PowerShell 7 module path in which the Get-FileHash script is unavailable.
    $stream=[IO.File]::OpenRead($Path); $sha=$null
    try {
        $sha=[Security.Cryptography.SHA256]::Create()
        return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant()
    } finally { if ($sha) { $sha.Dispose() }; $stream.Dispose() }
}
function Test-RetiredProgramFile([string]$Name) {
    # Only shipped paths are eligible, never an entire user-writable tree.
    # Both an inventory entry and an exact digest are required by the caller.
    if ($Name -match '(^|/)(settings\.json|devices\.json|(?:tab5-)?pairing\.dat|codex-quota-history\.jsonl?)(\.|$)' -or
        $Name -match '(^|/)(gallery|galleries|user|profiles|drafts|backups)/') { return $false }
    return $Name -match '^(runtimes|LoginHelper|licenses|components/tightvnc|flash-tools|TestFixtures)/' -or
        $Name -match '^(docs/[^/]+\.md|docs/assets/screens/[^/]+\.png|Assets/[^/]+\.ico)$' -or
        $Name -match '^[a-z]{2,3}(-[a-z0-9]+)*/AIBotBridge\.resources\.dll$' -or
        $Name -match '^(AIBot(Bridge|LoginHelper)\.(exe|pdb|deps\.json|runtimeconfig\.json)|[^/]+\.dll|Microsoft\.Web\.WebView2\.[^/]+\.xml)$' -or
        $Name -match '^((EDITION|DEPENDENCIES|INSTALLER_DEPENDENCIES)\.json|ordinary-tray\.required|LICENSE|README\.md|DISTRIBUTION_TERMS\.md|THIRD_PARTY_NOTICES\.md)$'
}
function New-PayloadPlan([string]$Root, $Old, $Next, $Legacy) {
    $backup = @{}; $retire = @{}
    foreach ($name in $Next.Keys) {
        $path = Resolve-PayloadPath $Root $name
        $kind = Get-PayloadPathKind $path
        if ($kind -ne 'Missing') {
            if ($kind -ne 'File') { throw "Unrecognized destination retained: $name" }
            $actual = Get-PayloadHash $path
            # An interrupted overlay can leave exact new bytes outside the old
            # inventory. Preserve them in the snapshot, too.
            if ($actual -ne $Next[$name] -and $actual -ne $Old[$name]) {
                # Only the verified R20 standard metadata was missing from
                # its inventory. Never infer ownership from a filename alone.
                $r20 = $name -ceq 'EDITION.json' -and !$Old.ContainsKey($name) -and
                    $Old.ContainsKey('AIBotBridge.exe') -and $Old.ContainsKey('AIBotBridge.dll') -and
                    $actual -eq 'fbcb1da134f3948e35e10367a8d1134e756831907a2dff6271c3982c884d50fc'
                if (!$r20) { throw "Unrecognized destination retained: $name" }
            }
            $backup[$name] = $actual
        }
    }
    foreach ($source in @($Old,$Legacy)) {
        foreach ($name in $source.Keys) {
            # The protected installed inventory is authoritative. The pinned
            # migration list is only a fallback for members it no longer lists.
            if ([object]::ReferenceEquals($source,$Legacy) -and $Old.ContainsKey($name)) { continue }
            if ($Next.ContainsKey($name) -or !(Test-RetiredProgramFile $name)) { continue }
            $path = Resolve-PayloadPath $Root $name
            $kind = Get-PayloadPathKind $path
            if ($kind -eq 'Missing') { continue }
            if ($kind -ne 'File' -or (Get-PayloadHash $path) -ne $source[$name]) {
                # A locally edited retired document is not an upgrade conflict.
                if ($name -match '^(docs/|README\.md$|DISTRIBUTION_TERMS\.md$|THIRD_PARTY_NOTICES\.md$|LICENSE$)') { continue }
                throw "Changed obsolete candidate retained: $name"
            }
            $backup[$name] = $source[$name]; $retire[$name] = $source[$name]
        }
    }
    return @{ Backup=$backup; Retire=$retire; Next=$Next }
}
function Test-PayloadUpgrade($Root, $Old, $Next, $Legacy) {
    # A short-lived exclusive reader should not break an otherwise valid upgrade.
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try {
            $plan = New-PayloadPlan $Root $Old $Next $Legacy
            # Leave unrelated libraries alone. Catch an extra DLL shadowing
            # a nested product dependency or a system library before shutdown.
            $reserved = @{}
            foreach ($entry in $Next.Keys) { $reserved[[IO.Path]::GetFileName($entry)] = $true }
            foreach ($file in [IO.Directory]::EnumerateFiles($Root)) {
                $name = [IO.Path]::GetFileName($file)
                if ([IO.Path]::GetExtension($file) -eq '.dll' -and
                    !$Next.ContainsKey($name) -and !$plan.Retire.ContainsKey($name) -and
                    ($reserved.ContainsKey($name) -or [IO.File]::Exists([IO.Path]::Combine([Environment]::SystemDirectory,$name)))) {
                    throw "Conflicting library retained: $name"
                }
            }
            return
        } catch {
            $cause = $_.Exception.GetBaseException()
            if ($cause -isnot [IO.IOException] -or ($cause.HResult -band 65535) -notin 32,33 -or
                $timer.ElapsedMilliseconds -ge 5000) { throw }
            Start-Sleep -Milliseconds 200
        }
    }
}
function Save-PayloadSnapshot([string]$Root, [string]$Backup, $Plan) {
    $payload = Join-Path $Backup 'payload'
    $null = New-Item -ItemType Directory -Path $payload
    foreach ($name in $Plan.Backup.Keys) {
        $from = Resolve-PayloadPath $Root $name; $to = Resolve-PayloadPath $payload $name
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        [IO.File]::Copy($from,$to,$false)
        if ((Get-PayloadHash $to) -ne $Plan.Backup[$name]) { throw 'Snapshot hash mismatch' }
    }
    # Flush the recovery description before the first removal. A failed or
    # interrupted transaction keeps this protected directory for recovery.
    $Plan | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $Backup 'plan.json') -Encoding UTF8
}
function Remove-RetiredPayload([string]$Root, $Plan) {
    foreach ($name in $Plan.Retire.Keys) {
        $path = Resolve-PayloadPath $Root $name
        if ((Get-PayloadHash $path) -ne $Plan.Retire[$name]) { throw 'Obsolete file changed before removal' }
        [IO.File]::Delete($path)
    }
}
function Restore-PayloadSnapshot([string]$Root, [string]$Backup, $Plan) {
    # Validate the whole recovery set before changing anything. Never delete or
    # overwrite a file that has changed independently since installation.
    foreach ($name in $Plan.Backup.Keys) {
        if ((Get-PayloadHash (Resolve-PayloadPath (Join-Path $Backup 'payload') $name)) -ne $Plan.Backup[$name]) { throw 'Recovery snapshot changed' }
    }
    foreach ($name in @($Plan.Next.Keys) + @($Plan.Retire.Keys) | Select-Object -Unique) {
        $path = Resolve-PayloadPath $Root $name
        if (Test-Path -LiteralPath $path) {
            $hash = Get-PayloadHash $path
            if ($hash -ne $Plan.Next[$name] -and $hash -ne $Plan.Backup[$name]) { throw "Changed file retained during recovery: $name" }
        }
    }
    foreach ($name in $Plan.Next.Keys) {
        $path = Resolve-PayloadPath $Root $name
        if (!$Plan.Backup.ContainsKey($name) -and (Test-Path -LiteralPath $path)) { [IO.File]::Delete($path) }
    }
    foreach ($name in $Plan.Backup.Keys) {
        $to = Resolve-PayloadPath $Root $name
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        [IO.File]::Copy((Resolve-PayloadPath (Join-Path $Backup 'payload') $name),$to,$true)
        if ((Get-PayloadHash $to) -ne $Plan.Backup[$name]) { throw 'Recovery verification failed' }
    }
}
function Assert-InstallerAcl($Acl) {
    $admins = @('S-1-5-18','S-1-5-32-544')
    if ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $admins) { throw 'Untrusted installer owner' }
    $write = [Security.AccessControl.FileSystemRights]'Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership'
    foreach ($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq 'Allow' -and ($rule.FileSystemRights -band $write) -and $rule.IdentityReference.Value -notin $admins) { throw 'Untrusted installer ACL' }
    }
}
function Get-InstallerProtectedAcl($Item) {
    if (!$Item.Exists -or ($Item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Untrusted installer path' }
    $acl = $Item.GetAccessControl()
    Assert-InstallerAcl $acl
    return $acl
}
function Assert-InstallerProtected($Item) {
    $null = Get-InstallerProtectedAcl $Item
}
function Protect-InstallerSnapshot([string]$Directory) {
    $admins=[Security.Principal.SecurityIdentifier]'S-1-5-32-544'
    # Inspect and protect each directory before enumerating its children; do
    # not recursively walk an unverified link. The fresh ACL descriptor is
    # checked against the same full owner/write policy in both branches.
    $pending = New-Object 'System.Collections.Generic.Stack[System.IO.FileSystemInfo]'
    $pending.Push([IO.DirectoryInfo]$Directory)
    while ($pending.Count) {
        $item = $pending.Pop()
        if (!$item.Exists -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Snapshot link refused' }
        $acl = $item.GetAccessControl()
        if ($acl.GetOwner([Security.Principal.SecurityIdentifier]) -eq $admins) {
            # No ACL write took place: validate the actual descriptor we just
            # read instead of taking another unrelated descriptor snapshot.
            Assert-InstallerAcl $acl
        } else {
            $acl.SetOwner($admins); $item.SetAccessControl($acl)
            # After any mutation always read back and verify the full policy.
            Assert-InstallerProtected $item
        }
        if ($item -is [IO.DirectoryInfo]) {
            foreach ($child in $item.GetFileSystemInfos()) { $pending.Push($child) }
        }
    }
}
function Initialize-PayloadLockInspection {
    # Compile this read-only interop while the old process/guard may still be
    # releasing resources. The actual RM session is opened only afterwards.
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
[StructLayout(LayoutKind.Sequential)] public struct InstallerProcess {
 public uint Id; public System.Runtime.InteropServices.ComTypes.FILETIME Started;
}
[StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct InstallerProcessInfo {
 public InstallerProcess Process;
 [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Application;
 [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string Service;
 public int Type; public uint Status; public uint Session;
 [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
}
public static class InstallerLocks {
 [DllImport("rstrtmgr.dll", CharSet=CharSet.Unicode)] public static extern int RmStartSession(out uint session, int flags, StringBuilder key);
 [DllImport("rstrtmgr.dll", CharSet=CharSet.Unicode)] public static extern int RmRegisterResources(uint session, uint count, string[] files, uint processes, IntPtr apps, uint services, IntPtr names);
 [DllImport("rstrtmgr.dll")] public static extern int RmGetList(uint session, out uint needed, ref uint count, IntPtr apps, ref uint reasons);
 [DllImport("rstrtmgr.dll", EntryPoint="RmGetList", CharSet=CharSet.Unicode)] public static extern int ReadOwners(uint session, out uint needed, ref uint count, [Out] InstallerProcessInfo[] apps, ref uint reasons);
 [DllImport("rstrtmgr.dll")] public static extern int RmEndSession(uint session);
}
'@
}
function Wait-PayloadRelease([string[]]$Paths, [int]$TimeoutMs = 45000, [switch]$InspectionInitialized) {
    # Restart Manager observes DLL image mappings too. Never call RmShutdown:
    # holders may be unrelated applications and must not be terminated.
    if (!$InspectionInitialized) { Initialize-PayloadLockInspection }
    [uint32]$session = 0
    # Separate the existing 45 s polling window from setup and native call latency.
    # Only numeric counters and fixed stage names are emitted by this probe.
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $open = $false
    $rounds = $locked = $held = $sleepMs = $maxListMs = $maxOwnersMs = $maxOpenMs = 0
    $startMs = $registerMs = -1
    $step = 'start'
    $result = 'error'
    try {
        if ([InstallerLocks]::RmStartSession([ref]$session,0,(New-Object Text.StringBuilder 33)) -ne 0) { throw 'Cannot inspect file holders' }
        $open = $true
        $startMs = $watch.ElapsedMilliseconds
        $step = 'register'
        if ($Paths.Count -and [InstallerLocks]::RmRegisterResources($session,$Paths.Count,$Paths,0,[IntPtr]::Zero,0,[IntPtr]::Zero) -ne 0) { throw 'Cannot register file holders' }
        $registerMs = $watch.ElapsedMilliseconds - $startMs
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $lastHolders = ''
        do {
            [uint32]$needed=0; [uint32]$count=0; [uint32]$reasons=0
            $rounds++
            $step = 'list'
            $beginMs = $watch.ElapsedMilliseconds
            $code = [InstallerLocks]::RmGetList($session,[ref]$needed,[ref]$count,[IntPtr]::Zero,[ref]$reasons)
            $maxListMs = [Math]::Max([long]$maxListMs, [long]($watch.ElapsedMilliseconds - $beginMs))
            if ($code -notin 0,234) { throw "Cannot inspect file holders: $code" }
            $holdersReleased = ($code -eq 0 -and $needed -eq 0)
            if ($needed -gt 4096) { throw 'Too many payload holders' }
            if ($needed -gt 0) {
                $owners = New-Object InstallerProcessInfo[] $needed
                [uint32]$capacity = $needed
                $step = 'owners'
                $beginMs = $watch.ElapsedMilliseconds
                $ownerCode = [InstallerLocks]::ReadOwners($session,[ref]$needed,[ref]$capacity,$owners,[ref]$reasons)
                $maxOwnersMs = [Math]::Max([long]$maxOwnersMs, [long]($watch.ElapsedMilliseconds - $beginMs))
                if ($ownerCode -notin 0,234) { throw "Cannot read file holders: $ownerCode" }
                $holders = (@($owners | ForEach-Object { 'pid=' + $_.Process.Id + ',status=' + $_.Status + ',name=' + $_.Application }) -join '; ')
                if ($holders -ne $lastHolders) { Write-Output ('INSTALLER_PAYLOAD_HOLDERS ' + $holders); $lastHolders=$holders }
                # RM retains stopped-process history in the session. Confirm
                # PID + creation time against the kernel; never wait forever on
                # an exited holder or mistake a reused PID for that holder.
                $holdersReleased = ($ownerCode -eq 0)
                foreach ($owner in $owners | Select-Object -First $capacity) {
                    $process=$null
                    try {
                        $process=[Diagnostics.Process]::GetProcessById($owner.Process.Id)
                        $created=([int64]$owner.Process.Started.dwHighDateTime -shl 32) -bor ([int64]$owner.Process.Started.dwLowDateTime -band [int64]4294967295)
                        if (!$process.HasExited -and $process.StartTime.ToFileTimeUtc() -eq $created) { $holdersReleased=$false }
                    } catch [ArgumentException] { } # No such process.
                    catch [InvalidOperationException] { } # Already exited.
                    catch [ComponentModel.Win32Exception] { $holdersReleased=$false }
                    finally { if ($process) { $process.Dispose() } }
                }
            }
            if ($holdersReleased) {
                $step = 'exclusive'
                $beginMs = $watch.ElapsedMilliseconds
                $released = $true
                foreach ($path in $Paths) {
                    try { $stream = [IO.File]::Open($path,'Open','Read','None'); $stream.Dispose() }
                    catch [IO.IOException] { $released = $false; if ($path -ne $lastHolders) { Write-Output ('INSTALLER_PAYLOAD_LOCKED ' + $path); $lastHolders=$path }; break }
                }
                $maxOpenMs = [Math]::Max([long]$maxOpenMs, [long]($watch.ElapsedMilliseconds - $beginMs))
                if ($released) { $result = 'released'; return }
                $locked++
            } else { $held++ }
            $step = 'wait'
            $beginMs = $watch.ElapsedMilliseconds
            Start-Sleep -Milliseconds 200
            $sleepMs += $watch.ElapsedMilliseconds - $beginMs
        } while ($timer.ElapsedMilliseconds -lt $TimeoutMs)
        $result = 'timeout'
        throw 'Installed payload is still in use; no process was forcibly stopped'
    } finally {
        $beforeEnd = $watch.ElapsedMilliseconds
        try {
            if ($open) { $null = [InstallerLocks]::RmEndSession($session) }
        } finally {
            $endMs = $watch.ElapsedMilliseconds - $beforeEnd
            Write-Output ("INSTALLER_LOCK_TIMING result=$result last=$step totalMs=$($watch.ElapsedMilliseconds) startMs=$startMs registerMs=$registerMs rounds=$rounds liveOrPending=$held exclusiveBlocked=$locked sleepMs=$sleepMs maxListMs=$maxListMs maxOwnersMs=$maxOwnersMs maxExclusiveScanMs=$maxOpenMs endMs=$endMs")
        }
    }
}

if ($Mode -eq 'Library') { return }
$transactionClock = [Diagnostics.Stopwatch]::StartNew()
$lastStageMs = 0
function Write-TransactionTiming([string]$Stage) {
    $elapsed = $transactionClock.ElapsedMilliseconds
    Write-Output ("INSTALLER_TRANSACTION_TIMING mode=$Mode stage=$Stage elapsedMs=$elapsed durationMs=" + ($elapsed - $script:lastStageMs) + " utc=" + [DateTime]::UtcNow.ToString('O'))
    $script:lastStageMs = $elapsed
}
try {
    $root = [IO.Path]::GetFullPath((Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'AI-bot'))
    Assert-InstallerProtected ([IO.DirectoryInfo]$root)
    if ((Split-Path $TransactionDirectory -Parent) -ne $root -or (Split-Path $TransactionDirectory -Leaf) -cnotmatch '^\.install-[a-f0-9]{32}$') { throw 'Unexpected transaction directory' }
    $keyName = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8B24B155-4218-4B40-AD4A-6185901D351B}_is1'
    if ($Mode -in 'Preflight','Begin') {
        if (Test-Path -LiteralPath $TransactionDirectory) { throw 'Transaction already exists' }
        # Do not silently reuse an interrupted transaction or destroy its backup.
        foreach ($pending in Get-ChildItem -LiteralPath $root -Directory -Filter '.install-*') {
            if (Test-Path -LiteralPath (Join-Path $pending.FullName 'plan.json')) { throw 'Pending installer recovery requires attention' }
        }
        if ($Mode -eq 'Begin') { Write-TransactionTiming 'root_and_pending_checked' }
        $next = Read-PayloadInventory $NextInventory
        foreach ($required in @('AIBotBridge.exe','AIBotBridge.dll','AIBotBridge.deps.json','AIBotBridge.runtimeconfig.json')) {
            if (!$next.ContainsKey($required)) { throw 'Incomplete next inventory' }
        }
        $old = @{}; $inventory = Join-Path $root 'FILES.sha256'
        if (Test-Path -LiteralPath $inventory) { Assert-InstallerProtected ([IO.FileInfo]$inventory); $old = Read-PayloadInventory $inventory }
        $legacy = Read-PayloadInventory $LegacyInventory
        if ($Mode -eq 'Preflight') {
            # No journal, mutation or exclusive access while the tray is live.
            # Begin always reloads the inventories and hashes again after release.
            Test-PayloadUpgrade $root $old $next $legacy
            Write-TransactionTiming 'preflight_passed'
            exit 0
        }
        $paths = @(@($old.Keys) + @($next.Keys) + @($legacy.Keys) + @('FILES.sha256') +
            @(Get-ChildItem -LiteralPath $root -File | Where-Object { $_.Name -cmatch '^unins[0-9]{3}\.(exe|dat|msg)$' } | ForEach-Object { $_.Name }) |
            Select-Object -Unique | ForEach-Object { $path=Resolve-PayloadPath $root $_; if ((Get-PayloadPathKind $path) -eq 'File') { $path } })
        Write-TransactionTiming 'inventories_and_paths_checked'
        Initialize-PayloadLockInspection
        Write-TransactionTiming 'lock_inspection_initialized'
        # Tray mutex release precedes process teardown. Wait for this product's
        # installed hosts (including its guard) as well as all payload holders.
        $timer=[Diagnostics.Stopwatch]::StartNew()
        do {
            $running=$false
            foreach ($process in [Diagnostics.Process]::GetProcessesByName('AIBotBridge')) {
                try {
                    $image=$process.MainModule.FileName
                    if ($image -and $image.StartsWith($root + '\',[StringComparison]::OrdinalIgnoreCase)) { $running=$true }
                } catch [InvalidOperationException] { }
                catch [ComponentModel.Win32Exception] { throw 'Cannot inspect a product-named process; installation blocked' }
                finally { $process.Dispose() }
            }
            if (!$running) { break }
            if ($timer.ElapsedMilliseconds -ge 45000) { throw 'Installed product process is still exiting' }
            Start-Sleep -Milliseconds 200
        } while ($true)
        Write-TransactionTiming 'product_processes_released'
        Wait-PayloadRelease $paths -InspectionInitialized
        Write-TransactionTiming 'payload_holders_released'
        $plan = New-PayloadPlan $root $old $next $legacy
        if (Test-Path -LiteralPath $inventory) { $plan.Backup['FILES.sha256'] = Get-PayloadHash $inventory }
        $plan.Next['FILES.sha256'] = Get-PayloadHash $NextInventory
        Write-TransactionTiming 'payload_plan_hashed'
        # Include precisely the existing Inno metadata; no wildcard deletions.
        $plan.Security = @{}
        foreach ($name in $plan.Backup.Keys) {
            $item=[IO.FileInfo](Resolve-PayloadPath $root $name)
            # Capture exactly the descriptor whose owner and permissions were
            # just validated, rather than taking a second unrelated ACL reading.
            $plan.Security[$name]=(Get-InstallerProtectedAcl $item).GetSecurityDescriptorSddlForm('All')
        }
        $plan.Metadata = @{}
        foreach ($file in Get-ChildItem -LiteralPath $root -File) {
            if ($file.Name -cmatch '^unins[0-9]{3}\.(exe|dat|msg)$') {
                $descriptor=Get-InstallerProtectedAcl $file
                $plan.Backup[$file.Name] = Get-PayloadHash $file.FullName
                $plan.Metadata[$file.Name] = $plan.Backup[$file.Name]
                $plan.Security[$file.Name]=$descriptor.GetSecurityDescriptorSddlForm('All')
            }
        }
        Write-TransactionTiming 'metadata_acl_checked'
        $null = New-Item -ItemType Directory -Path $TransactionDirectory
        $directory = [IO.DirectoryInfo]$TransactionDirectory
        $acl = $directory.GetAccessControl(); $acl.SetOwner([Security.Principal.SecurityIdentifier]'S-1-5-32-544'); $directory.SetAccessControl($acl)
        Assert-InstallerProtected $directory
        $plan.Registry = @{}
        $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($keyName)
        $plan.HadRegistry = $null -ne $key
        if ($key) { try { foreach ($name in $key.GetValueNames()) { $plan.Registry[$name] = @{ Kind=[int]$key.GetValueKind($name); Value=$key.GetValue($name,$null,'DoNotExpandEnvironmentNames') } } } finally { $key.Dispose() } }
        $plan.Shortcuts = @()
        foreach ($path in @((Join-Path $ProgramsDirectory 'AI-bot.lnk'),(Join-Path $ProgramsDirectory 'AIBotBridge.lnk'),(Join-Path $ProgramsDirectory 'AI-bot 小屏刷机.lnk'),(Join-Path $DesktopDirectory 'AI-bot.lnk'))) {
            $entry = @{ Path=$path; Existed=(Test-Path -LiteralPath $path) }
            if ($entry.Existed) {
                if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Shortcut link refused' }
                $entry.Bytes = [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
            }
            $plan.Shortcuts += $entry
        }
        Write-TransactionTiming 'registry_shortcuts_captured'
        Save-PayloadSnapshot $root $TransactionDirectory $plan
        Write-TransactionTiming 'snapshot_copied_verified'
        Protect-InstallerSnapshot $TransactionDirectory
        Write-TransactionTiming 'snapshot_protected'
        Remove-RetiredPayload $root $plan
        Write-TransactionTiming 'retired_payload_removed'
        Write-Output 'INSTALLER_TRANSACTION_PREPARED'
    } else {
        Assert-InstallerProtected ([IO.DirectoryInfo]$TransactionDirectory)
        $journal = Join-Path $TransactionDirectory 'plan.json'; Assert-InstallerProtected ([IO.FileInfo]$journal)
        # PS 5.1 has no ConvertFrom-Json -AsHashtable.
        function Convert-Map($Value) {
            if ($null -eq $Value) { return $null }
            if ($Value -is [Management.Automation.PSCustomObject]) { $map=@{}; foreach ($p in $Value.PSObject.Properties) { $map[$p.Name]=Convert-Map $p.Value }; return $map }
            if ($Value -is [Array]) { return ,@($Value | ForEach-Object { Convert-Map $_ }) }
            return $Value
        }
        $plan = Convert-Map (Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json)
        Write-TransactionTiming 'journal_read'
        if ($Mode -eq 'Rollback') {
            $paths=@(@($plan.Next.Keys) + @($plan.Retire.Keys) + @($plan.Metadata.Keys) | Select-Object -Unique | ForEach-Object {
                $path=Resolve-PayloadPath $root $_
                if ((Get-PayloadPathKind $path) -eq 'File') { $path }
            })
            Wait-PayloadRelease $paths
            # Inno identifies its own newly-created uninstall file. Do not infer
            # ownership from a wildcard or remove pre-existing/unknown metadata.
            if ($InstalledUninstaller) {
                if ((Split-Path $InstalledUninstaller -Parent) -ne $root -or (Split-Path $InstalledUninstaller -Leaf) -cnotmatch '^unins[0-9]{3}\.exe$') { throw 'Unexpected uninstall path' }
                foreach ($extension in @('.exe','.dat','.msg')) {
                    $path=[IO.Path]::ChangeExtension($InstalledUninstaller,$extension)
                    if (!$plan.Metadata.ContainsKey((Split-Path $path -Leaf)) -and (Test-Path -LiteralPath $path)) {
                        Assert-InstallerProtected ([IO.FileInfo]$path)
                        [IO.File]::Delete($path)
                    }
                }
            }
            Restore-PayloadSnapshot $root $TransactionDirectory $plan
            foreach ($name in $plan.Security.Keys) {
                $item=[IO.FileInfo](Resolve-PayloadPath $root $name)
                $acl=$item.GetAccessControl(); $acl.SetSecurityDescriptorSddlForm($plan.Security[$name]); $item.SetAccessControl($acl)
                Assert-InstallerProtected $item
            }
            if ($plan.HadRegistry) {
                $key=[Microsoft.Win32.Registry]::LocalMachine.CreateSubKey($keyName)
                try {
                    foreach ($name in $key.GetValueNames()) { if (!$plan.Registry.ContainsKey($name)) { $key.DeleteValue($name) } }
                    foreach ($name in $plan.Registry.Keys) {
                        $entry=$plan.Registry[$name]; $value=$entry.Value
                        switch ([int]$entry.Kind) {
                            4 { $value=[int]$value }
                            11 { $value=[long]$value }
                            3 { $value=[byte[]]$value }
                            -1 { $value=[byte[]]$value }
                            7 { $value=[string[]]$value }
                        }
                        $key.SetValue($name,$value,[Microsoft.Win32.RegistryValueKind]$entry.Kind)
                    }
                } finally { $key.Dispose() }
            } else { [Microsoft.Win32.Registry]::LocalMachine.DeleteSubKeyTree($keyName,$false) }
            foreach ($entry in $plan.Shortcuts) {
                if ($entry.Existed) { [IO.File]::WriteAllBytes($entry.Path,[Convert]::FromBase64String($entry.Bytes)) }
                elseif (Test-Path -LiteralPath $entry.Path) {
                    $link=(New-Object -ComObject WScript.Shell).CreateShortcut($entry.Path)
                    if ($link.TargetPath -ne (Join-Path $root 'AIBotBridge.exe')) { throw 'Unknown shortcut retained' }
                    [IO.File]::Delete($entry.Path)
                }
            }
            Write-TransactionTiming 'snapshot_restored'
            Write-Output 'INSTALLER_TRANSACTION_ROLLED_BACK'
        }
        # Keep recovery bytes after rollback for diagnostics, or unexpected files.
        if ($Mode -eq 'Commit') {
            foreach ($name in $plan.Backup.Keys) {
                $path=Resolve-PayloadPath (Join-Path $TransactionDirectory 'payload') $name
                if ((Get-PayloadHash $path) -ne $plan.Backup[$name]) { throw 'Changed snapshot retained' }
            }
            Write-TransactionTiming 'snapshot_reverified'
            foreach ($name in $plan.Backup.Keys) { [IO.File]::Delete((Resolve-PayloadPath (Join-Path $TransactionDirectory 'payload') $name)) }
        }
        # Retained rollback evidence is named separately and never automatically removed.
        if ($Mode -eq 'Rollback') { Move-Item -LiteralPath $TransactionDirectory -Destination ($TransactionDirectory.Replace('.install-','.retired-')); exit 0 }
        [IO.File]::Delete($journal)
        # Remove only empty directories; never recursively delete unknown contents.
        Get-ChildItem -LiteralPath $TransactionDirectory -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object { [IO.Directory]::Delete($_.FullName,$false) }
        [IO.Directory]::Delete($TransactionDirectory,$false)
        Write-TransactionTiming 'snapshot_cleanup_completed'
        Write-Output 'INSTALLER_TRANSACTION_COMMITTED'
    }
    exit 0
} catch { Write-TransactionTiming 'failed'; Write-Error ('INSTALLER_TRANSACTION_FAILED mode=' + $Mode + ' error=' + $_.Exception.ToString()) -ErrorAction Continue; exit 1 }
