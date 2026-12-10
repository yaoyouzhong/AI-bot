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
