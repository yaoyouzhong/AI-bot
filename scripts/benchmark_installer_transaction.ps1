# Portable isolated workload: 240 x 256 KiB, read inventory, validate plan,
# copy and hash independent snapshot. Does not measure ACL/RM/installer/tray.
# Optional -Helper points to an unchanged baseline script for A/B comparison.
param([string]$Helper = (Join-Path $PSScriptRoot '../windows-app/installer/payload_transaction.ps1'))
$ErrorActionPreference='Stop'
. $Helper
$work=Join-Path ([IO.Path]::GetTempPath()) ('aibot-upgrade-timing-'+[guid]::NewGuid().ToString('N'))
$root=Join-Path $work 'app'
$null=[IO.Directory]::CreateDirectory($root)
try {
 $current=@{};$next=@{}
 $bytes=New-Object byte[] 262144; [Random]::new(42).NextBytes($bytes)
 foreach($i in 1..240){
  $name="Assets/group$($i%12)/part$($i%3)/file$i.bin"
  $path=Join-Path $root $name
  $null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
  [IO.File]::WriteAllBytes($path,$bytes)
  $current[$name]=Get-PayloadHash $path; $next[$name]=$current[$name]
 }
 $inventory=Join-Path $work 'inventory'
 [IO.File]::WriteAllLines($inventory,[string[]]@($current.GetEnumerator()|ForEach-Object {"$($_.Value)  $($_.Key)"}))
 foreach($i in 1..3){
  $backup=Join-Path $work "backup-$i";$null=[IO.Directory]::CreateDirectory($backup)
  $timer=[Diagnostics.Stopwatch]::StartNew()
  $parsed=Read-PayloadInventory $inventory
  $a=$timer.ElapsedMilliseconds
  $plan=New-PayloadPlan $root $parsed $next @{}
  $b=$timer.ElapsedMilliseconds
  Save-PayloadSnapshot $root $backup $plan
  $c=$timer.ElapsedMilliseconds
  "iteration=$i files=$($plan.Backup.Count) inventoryMs=$a planMs=$($b-$a) snapshotMs=$($c-$b) totalMs=$c"
 }
} finally {Remove-Item -LiteralPath $work -Recurse -Force}
