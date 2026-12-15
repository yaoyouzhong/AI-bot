# Portable core regressions. Native ACL, Restart Manager and Inno execution are
# covered by the Windows entry-point fixture, not simulated as passed here.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../windows-app/installer/payload_transaction.ps1')
function Check($Condition, $Message) { if (!$Condition) { throw $Message } }
function Must-Fail($Action, $Message) { $failed=$false; try { & $Action } catch { $failed=$true }; Check $failed $Message }
$work = Join-Path ([IO.Path]::GetTempPath()) ('aibot-installer-tests-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory $work
$checks=0
try {
    $root=Join-Path $work 'app'; $null=New-Item -ItemType Directory $root
    function Put($Name,$Text) { $path=Resolve-PayloadPath $root $Name; $null=New-Item -ItemType Directory -Force (Split-Path $path -Parent); [IO.File]::WriteAllText($path,$Text); return Get-PayloadHash $path }
    $old=@{}; $old['AIBotBridge.dll']=Put 'AIBotBridge.dll' 'old'; $old['runtimes/unix/lib/net8.0/System.IO.Ports.dll']=Put 'runtimes/unix/lib/net8.0/System.IO.Ports.dll' 'legacy'
    $old['Assets/gallery/image.jpg']=Put 'Assets/gallery/image.jpg' 'user gallery'
    $unknown=Put 'user/settings.json' '{"secret":"fixture"}'; $extra=Put 'runtimes/unknown.bin' 'unknown'
    $next=@{'AIBotBridge.dll'=('1'*64); 'New.dll'=('2'*64)}
    $plan=New-PayloadPlan $root $old $next @{}
    Check ($plan.Retire.Count -eq 1 -and $plan.Backup.Count -eq 2) 'Only proved retired program files may be removed'; $checks++
    $backup=Join-Path $work 'backup'; $null=New-Item -ItemType Directory $backup
    Save-PayloadSnapshot $root $backup $plan
    Remove-RetiredPayload $root $plan
    Check (!(Test-Path (Join-Path $root 'runtimes/unix/lib/net8.0/System.IO.Ports.dll'))) 'Old runtime survived'; $checks++
    $plan.Next['AIBotBridge.dll']=Put 'AIBotBridge.dll' 'new'; $plan.Next['New.dll']=Put 'New.dll' 'new member'
    # A registration/start/integrity failure must restore the actual old bytes.
    Restore-PayloadSnapshot $root $backup $plan
    Check ((Get-PayloadHash (Join-Path $root 'AIBotBridge.dll')) -eq $old['AIBotBridge.dll']) 'Old bridge not restored'; $checks++
    Check ((Get-PayloadHash (Join-Path $root 'runtimes/unix/lib/net8.0/System.IO.Ports.dll')) -eq $old['runtimes/unix/lib/net8.0/System.IO.Ports.dll']) 'Retired runtime not restored'; $checks++
    Check (!(Test-Path (Join-Path $root 'New.dll'))) 'New-only file survived rollback'; $checks++
    Check ((Get-PayloadHash (Join-Path $root 'user/settings.json')) -eq $unknown -and (Get-PayloadHash (Join-Path $root 'runtimes/unknown.bin')) -eq $extra -and (Get-PayloadHash (Join-Path $root 'Assets/gallery/image.jpg')) -eq $old['Assets/gallery/image.jpg']) 'User or unknown data changed'; $checks++
    Restore-PayloadSnapshot $root $backup $plan; $checks++ # Recovery is idempotent.
    # Damaged recovery bytes must be rejected before touching any destination.
    $saved = Resolve-PayloadPath (Join-Path $backup 'payload') 'AIBotBridge.dll'
    [IO.File]::WriteAllText($saved,'corrupted snapshot')
    Must-Fail { Restore-PayloadSnapshot $root $backup $plan } 'Corrupted snapshot accepted'; $checks++
    Check ((Get-PayloadHash (Join-Path $root 'AIBotBridge.dll')) -eq $old['AIBotBridge.dll']) 'Destination changed on snapshot failure'; $checks++
    [IO.File]::WriteAllText($saved,'old')
    $null=Put 'AIBotBridge.dll' 'unrecognized edit'
    Must-Fail { New-PayloadPlan $root $old $next @{} } 'Changed old file accepted'; $checks++
    Must-Fail { Restore-PayloadSnapshot $root $backup $plan } 'Independent file overwritten during rollback'; $checks++
    $null=Put 'AIBotBridge.dll' 'old'
    $null=Put 'New.dll' 'foreign'
    Must-Fail { New-PayloadPlan $root $old $next @{} } 'Unknown destination accepted'; $checks++
    [IO.File]::Delete((Join-Path $root 'New.dll'))
    # R20 metadata was omitted from the old manifest.
    $overlay = $old.Clone()
    $overlay['AIBotBridge.exe'] = Put 'AIBotBridge.exe' 'old host'
    $metadata = @('{','  "bundledArt": false,','  "optionalArt": true,','  "edition": "standard",','  "version": "0.6.49"','}','') -join ([string][char]13 + [char]10)
    $prior = Put 'EDITION.json' $metadata
    $identical = Put 'unlisted.dat' 'already current'
    $incoming = @{'EDITION.json'=('3'*64); 'unlisted.dat'=$identical; 'missing.dll'=('4'*64)}
    Test-PayloadUpgrade $root $overlay $incoming @{}
    Check ((Get-PayloadHash "$root/EDITION.json") -eq $prior -and !(Test-Path "$root/missing.dll")) 'Preflight mutated payload'; $checks++
    $null=Put 'EDITION.json' ($metadata + ' ')
    Must-Fail { New-PayloadPlan $root $overlay $incoming @{} } 'Changed metadata between checks accepted'; $checks++
    Must-Fail { Test-PayloadUpgrade $root $overlay $incoming @{} } 'Unknown metadata accepted by preflight'; $checks++
    $null=Put 'EDITION.json' $metadata
    Must-Fail { Test-PayloadUpgrade $root @{} $incoming @{} } 'Legacy exception allowed on fresh install'; $checks++
    $tracked=$overlay.Clone(); $tracked['EDITION.json']='5'*64
    Must-Fail { Test-PayloadUpgrade $root $tracked $incoming @{} } 'Legacy exception superseded old hash'; $checks++
    Must-Fail { Test-PayloadUpgrade $root $overlay @{'user/settings.json'=('6'*64)} @{} } 'Untracked user settings accepted'; $checks++
    Check ((Get-PayloadHash "$root/user/settings.json") -eq $unknown) 'User settings changed'; $checks++
    $upgrade=New-PayloadPlan $root $overlay $incoming @{}
    Check ($upgrade.Backup['EDITION.json'] -eq $prior -and $upgrade.Backup['unlisted.dat'] -eq $identical -and !$upgrade.Backup.ContainsKey('missing.dll')) 'Incorrect overlay backup'; $checks++
    $null=Put 'unrelated.dll' 'unrelated library'
    Test-PayloadUpgrade $root $overlay $incoming @{}
    $withShadow=$incoming.Clone(); $withShadow['LoginHelper/unrelated.dll']='7'*64
    Must-Fail { Test-PayloadUpgrade $root $overlay $withShadow @{} } 'Shadow library passed preflight'; $checks++
    $snapshot=Join-Path $work 'interrupted'
    $null=New-Item -ItemType Directory $snapshot
    $upgrade.Next['EDITION.json']=Put 'scratch.bin' 'replacement'
    Save-PayloadSnapshot $root $snapshot $upgrade
    $null=Put 'EDITION.json' 'replacement'
    Restore-PayloadSnapshot $root $snapshot $upgrade
    Check ((Get-PayloadHash "$root/EDITION.json") -eq $prior -and (Get-PayloadHash "$root/unlisted.dat") -eq $identical) 'Unlisted files not restored'; $checks++
    # Keep even accidentally inventoried profile data through cleanup and recovery.
    $savedUsers=@{}
    foreach ($name in 'settings.json','devices.json','pairing.dat','tab5-pairing.dat','drafts/session.json','Assets/gallery/custom.jpg') {
        $savedUsers[$name]=Put $name "private fixture $name"
    }
    $obsolete=$savedUsers.Clone()
    foreach ($name in 'docs/retired.md','licenses/obsolete/NOTICE.txt','en/AIBotBridge.resources.dll','previous.dll') {
        $obsolete[$name]=Put $name 'shipped bytes'
    }
    $obsolete['docs/edited.md']=Put 'docs/edited.md' 'shipped'
    $savedUsers['docs/edited.md']=Put 'docs/edited.md' 'local edits'
    $cleanup=New-PayloadPlan $root $obsolete @{} @{}
    Check ($cleanup.Retire.Count -eq 4) 'Unexpected cleanup scope'; $checks++
    $saved=Join-Path $work 'cleanup'
    $null=New-Item -ItemType Directory $saved
    Save-PayloadSnapshot $root $saved $cleanup
    Remove-RetiredPayload $root $cleanup
    foreach ($name in $cleanup.Retire.Keys) {
        Check (!(Test-Path -LiteralPath (Join-Path $root $name))) 'Retired file not cleaned'; $checks++
    }
    foreach ($name in $savedUsers.Keys) {
        Check ((Get-PayloadHash (Join-Path $root $name)) -eq $savedUsers[$name]) 'Profile changed during upgrade'; $checks++
    }
    Restore-PayloadSnapshot $root $saved $cleanup
    foreach ($name in $savedUsers.Keys) {
        Check ((Get-PayloadHash (Join-Path $root $name)) -eq $savedUsers[$name]) 'Profile changed during rollback'; $checks++
    }
    foreach ($name in $cleanup.Retire.Keys) {
        Check ((Get-PayloadHash (Join-Path $root $name)) -eq $obsolete[$name]) 'Retired file not restored'; $checks++
    }
    $legacy=@{'runtimes/unix/lib/net8.0/System.IO.Ports.dll'=$old['runtimes/unix/lib/net8.0/System.IO.Ports.dll']}
    $current=@{'AIBotBridge.dll'=$old['AIBotBridge.dll']}
    $migration=New-PayloadPlan $root $current $next $legacy
    Check ($migration.Retire.Count -eq 1) 'Already-overlaid legacy migration not found'; $checks++
    $legacy['runtimes/unix/lib/net8.0/System.IO.Ports.dll']='0'*64
    Must-Fail { New-PayloadPlan $root $current $next $legacy } 'Legacy hash mismatch accepted'; $checks++
    $authoritative=New-PayloadPlan $root $old $next $legacy
    Check ($authoritative.Retire.Count -eq 1) 'Pinned migration data overrode the protected old inventory'; $checks++
    foreach ($bad in @('../outside','/absolute','a//b','a/./b','a/../b','C:/bad','a\b','name.','a /b','NUL.dll','runtimes/COM1/file','a*','a?','a|b')) {
        Must-Fail { Resolve-PayloadPath $root $bad } "Unsafe path accepted: $bad"; $checks++
    }
    $inventory=Join-Path $work 'inventory'
    [IO.File]::WriteAllText($inventory,('a'*64)+"  A.dll`n"+('b'*64)+"  a.dll`n")
    Must-Fail { Read-PayloadInventory $inventory } 'Case duplicate accepted'; $checks++
    [IO.File]::WriteAllText($inventory,"bad  file`n")
    Must-Fail { Read-PayloadInventory $inventory } 'Invalid hash accepted'; $checks++
    Check ((Resolve-PayloadPath $root 'absent/child/file.dll') -eq (Join-Path $root 'absent/child/file.dll')) 'Missing legitimate destination rejected'; $checks++
    Check ((Get-PayloadPathKind (Resolve-PayloadPath $root 'AIBotBridge.dll')) -eq 'File') 'Existing payload not recognized'; $checks++
    Check ((Get-PayloadPathKind (Resolve-PayloadPath $root 'absent/child/file.dll')) -eq 'Missing') 'Missing payload not recognized'; $checks++
    $null=[IO.Directory]::CreateDirectory((Join-Path $root 'New.dll'))
    Check ((Get-PayloadPathKind (Resolve-PayloadPath $root 'New.dll')) -eq 'Directory') 'Directory destination not recognized'; $checks++
    Must-Fail { New-PayloadPlan $root $old $next @{} } 'Directory accepted as a new payload file'; $checks++
    [IO.Directory]::Delete((Join-Path $root 'New.dll'),$false)

    $null = Resolve-PayloadPath $root 'swap/file.dll' # No cached path verdict.
    # Retain unknowns but reject links when a planned destination traverses one.
    if ($IsLinux -or $IsMacOS) {
        $null=New-Item -ItemType SymbolicLink -Path (Join-Path $root 'link') -Target $work
        Must-Fail { Resolve-PayloadPath $root 'link/outside' } 'Link traversal accepted'; $checks++
        $null=New-Item -ItemType SymbolicLink -Path (Join-Path $root 'swap') -Target (Join-Path $work 'missing-target')
        Must-Fail { Resolve-PayloadPath $root 'swap/file.dll' } 'Dangling link accepted after prior path check'; $checks++
        Must-Fail { Get-PayloadPathKind (Join-Path $root 'swap') } 'Fresh attribute query accepted dangling link'; $checks++
    }
    if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) {
        $outside=Join-Path $work 'outside'; $null=New-Item -ItemType Directory $outside
        $link=Join-Path $root 'junction'; $null=New-Item -ItemType Junction -Path $link -Target $outside
        Must-Fail { Resolve-PayloadPath $root 'junction/file' } 'Windows junction traversal accepted'; $checks++
        $swapped=Join-Path $root 'swap'
        $null=New-Item -ItemType Junction -Path $swapped -Target $outside
        Must-Fail { Resolve-PayloadPath $root 'swap/file.dll' } 'Windows junction accepted after prior path check'; $checks++
        Must-Fail { Get-PayloadPathKind $swapped } 'Fresh attribute query accepted junction'; $checks++
        [IO.Directory]::Delete($swapped,$false)
        [IO.Directory]::Delete($link,$false)
    }
    # Compiles the unchanged native interop declaration without invoking
    # any Windows API on Linux; the actual RM behavior remains native-only.
    Initialize-PayloadLockInspection
    Check ($null -ne ('InstallerLocks' -as [type])) 'Lock inspection declaration unavailable'; $checks++
    Write-Output "INSTALLER_TRANSACTION_CORE_OK checks=$checks; real bytes, rollback, old and already-overlaid migration, user/unknown preservation, tamper and path rejection"
} finally { Remove-Item -LiteralPath $work -Recurse -Force }
