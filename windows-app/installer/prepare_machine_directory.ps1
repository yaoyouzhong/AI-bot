# Called by the elevated x64 installer, before it writes to the machine directory.
$ErrorActionPreference = 'Stop'
# Same monotonic QPC as the parent. Buffer the four scalar markers until exit.
$entered = [Diagnostics.Stopwatch]::GetTimestamp()
$admins = [Security.Principal.SecurityIdentifier]'S-1-5-32-544'
$system = [Security.Principal.SecurityIdentifier]'S-1-5-18'
$users = [Security.Principal.SecurityIdentifier]'S-1-5-32-545'
$root = [IO.DirectoryInfo](Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'AI-bot')
$inherit = [Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'

function Assert-Protected($item) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected link in installation directory' }
    $acl = $item.GetAccessControl()
    if ($acl.GetOwner([Security.Principal.SecurityIdentifier]) -notin $admins,$system) { throw 'Unexpected owner' }
    $write = [Security.AccessControl.FileSystemRights]'Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership'
    foreach ($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq 'Allow' -and ($rule.FileSystemRights -band $write) -and
            $rule.IdentityReference -notin $admins,$system) { throw 'Unexpected write access' }
    }
}

if (!$root.Exists) {
    $acl = New-Object Security.AccessControl.DirectorySecurity
    $acl.SetOwner($admins)
    $acl.SetAccessRuleProtection($true,$false)
    foreach ($sid in $admins,$system) {
        $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid,'FullControl',$inherit,'None','Allow'))
    }
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($users,'ReadAndExecute',$inherit,'None','Allow'))
    $root.Create($acl)
    # DirectoryInfo.Exists cached the missing path before creation.
    $root.Refresh()
}
Assert-Protected $root
$rootChecked = [Diagnostics.Stopwatch]::GetTimestamp()
# Legacy snapshots and the update relay are protected, separate trees. Setup writes
# only to the machine payload. Check every existing destination before extraction.
$pending = New-Object 'System.Collections.Generic.Stack[System.IO.DirectoryInfo]'
$pending.Push($root)
while ($pending.Count) {
    $parent = $pending.Pop()
    foreach ($entry in $parent.GetFileSystemInfos()) {
        if ($parent.FullName -eq $root.FullName -and $entry -is [IO.DirectoryInfo] -and
            $entry.Name -match '^(v1-[A-F0-9]{64}-S-1-|current-S-1-|\.(install|activate|retired|desktop-update)-[a-f0-9]{32}$)') { continue }
        Assert-Protected $entry
        if ($entry -is [IO.DirectoryInfo]) { $pending.Push($entry) }
    }
}
$walked = [Diagnostics.Stopwatch]::GetTimestamp()
$acl = $root.GetAccessControl()
if (!($acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]) | Where-Object {
    $_.IdentityReference -eq $users -and $_.AccessControlType -eq 'Allow' -and $_.InheritanceFlags -eq $inherit -and
    ($_.FileSystemRights -band [Security.AccessControl.FileSystemRights]::ReadAndExecute) -eq [Security.AccessControl.FileSystemRights]::ReadAndExecute
})) {
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($users,'ReadAndExecute',$inherit,'None','Allow'))
    $root.SetAccessControl($acl)
}
$finished = [Diagnostics.Stopwatch]::GetTimestamp()
Write-Output "INSTALLER_DIRECTORY entered=$entered root=$rootChecked walked=$walked finished=$finished frequency=$([Diagnostics.Stopwatch]::Frequency)"
