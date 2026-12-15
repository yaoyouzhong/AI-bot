using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using AIBot.LoginMethod;

namespace AIBotBridge;

// Portable and installed entry points converge on one protected copy of the
// complete bridge. The scheduled action is that GUI executable, with no args.
internal static class BridgeInstallation
{
    internal sealed record Manifest(int Version,string Owner,Dictionary<string,string> Files,int? HttpPort=null);
    internal static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"AI-bot");
    internal static string MachineExecutable => Path.Combine(Root, "AIBotBridge.exe");
    internal static bool IsMachineExecutable(string? path) => string.Equals(path, MachineExecutable, StringComparison.OrdinalIgnoreCase);
    internal static string ActiveDirectory(string owner)=>Path.Combine(Root,"current-"+new SecurityIdentifier(owner).Value);
    internal static string ArchiveExecutable(Manifest manifest)=>Path.Combine(Root,"v1-"+Identity(manifest.Files)+"-"+manifest.Owner,"AIBotBridge.exe");
    internal static bool IsActive(string executable,string owner)=>string.Equals(executable,Path.Combine(ActiveDirectory(owner),"AIBotBridge.exe"),StringComparison.OrdinalIgnoreCase);
    private static readonly string[] Required=["AIBotBridge.exe","AIBotBridge.dll","AIBotBridge.deps.json","AIBotBridge.runtimeconfig.json"];
    private static readonly Lazy<Dictionary<string,string>> SourceFiles=new(()=>Payload(AppContext.BaseDirectory).ToDictionary(p=>Path.GetRelativePath(AppContext.BaseDirectory,p),p=>Hash(p),StringComparer.OrdinalIgnoreCase));
    internal static bool MatchesSource(Manifest manifest)=>Identity(manifest.Files)==Identity(SourceFiles.Value);
    private static IEnumerable<string> Payload(string source){
        var files=Directory.EnumerateFiles(source).Where(p=>Required.Contains(Path.GetFileName(p),StringComparer.OrdinalIgnoreCase)||
            Path.GetExtension(p).Equals(".dll",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(p) is "LICENSE" or "THIRD_PARTY_NOTICES.md").ToList();
        foreach(string name in new[]{"runtimes","Assets","LoginHelper","licenses"}){
            string directory=Path.Combine(source,name);if(!Directory.Exists(directory))continue;
            if(new DirectoryInfo(directory).Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("bridge_payload_link");
            files.AddRange(Directory.EnumerateFiles(directory,"*",SearchOption.AllDirectories));
        }
        if(files.Count>10000||Required.Any(n=>!files.Any(f=>Path.GetFileName(f)==n)))throw new IOException("bridge_payload_incomplete");
        return files;
    }
    // Only the machine install has a protected, authoritative inventory.
    // An unrelated top-level library is not part of our identity or copy set.
    private static bool MatchesPayload(string directory, IEnumerable<string> inventory)
    {
        var expected = inventory.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actual = Payload(directory).Select(path => Path.GetRelativePath(directory, path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (expected.SetEquals(actual)) return true;
        if (!Path.TrimEndingDirectorySeparator(directory).Equals(Root, StringComparison.OrdinalIgnoreCase) ||
            !expected.IsSubsetOf(actual)) return false;

        actual.ExceptWith(expected);
        return UnrelatedLibraries(directory, expected, actual) &&
            actual.All(name => HelperContract.Trusted(new FileInfo(Path.Combine(directory, name))));
    }

    private static bool UnrelatedLibraries(string directory, HashSet<string> expected, HashSet<string> extra)
    {
        // A missing inventory entry must not turn a dependency into an
        // unrelated file, even when this code runs in a different host.
        var reserved = expected.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var deps = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "AIBotBridge.deps.json")));
        try
        {
            if (!deps.RootElement.TryGetProperty("targets", out var targets)) return false;
            foreach (var target in targets.EnumerateObject())
            foreach (var library in target.Value.EnumerateObject())
            foreach (var group in library.Value.EnumerateObject())
                if (group.Name is "runtime" or "native" or "runtimeTargets")
                    foreach (var asset in group.Value.EnumerateObject())
                        reserved.Add(Path.GetFileName(asset.Name));
        }
        catch (InvalidOperationException) { return false; }

        foreach (var assembly in ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator))
            reserved.Add(Path.GetFileName(assembly));
        foreach (var name in extra)
        {
            if (Path.GetFileName(name) != name || !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                reserved.Contains(name) || File.Exists(Path.Combine(Environment.SystemDirectory, name)) ||
                File.Exists(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), name))) return false;
        }
        return true;
    }

    internal static string Resolve(string root,string relative)=>LegacyClaudeAdminCleanup.Resolve(root,relative);
    internal static string Identity(IReadOnlyDictionary<string,string> files)=>LegacyClaudeAdminCleanup.PayloadIdentity(files);
    private static string Hash(string path){using var file=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(file));}
    internal static bool OwnedPath(string directory,string owner)=>Path.GetDirectoryName(Path.GetFullPath(directory))?.Equals(Root,StringComparison.OrdinalIgnoreCase)==true&&
        Path.GetFileName(directory) is {} name&&name.StartsWith("v1-",StringComparison.Ordinal)&&name.EndsWith("-"+owner,StringComparison.Ordinal)&&
        name.Length==3+64+1+owner.Length&&name.AsSpan(3,64).IndexOfAnyExcept("0123456789ABCDEF".AsSpan())<0;
    internal static bool TrustedExecutable(string executable,string owner){
        try{
            string directory=Path.GetDirectoryName(executable)??"";
            return Path.GetFileName(executable).Equals("AIBotBridge.exe",StringComparison.OrdinalIgnoreCase)&&(IsMachineExecutable(executable)||IsActive(executable,owner)||OwnedPath(directory,owner))&&
                HelperContract.Trusted(new DirectoryInfo(Root))&&HelperContract.Trusted(new DirectoryInfo(directory))&&HelperContract.Trusted(new FileInfo(executable));
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException){return false;}
    }
    internal static Manifest? Read(string executable,string owner){
        try{
            if(!TrustedExecutable(executable,owner))return null;
            string directory=Path.GetDirectoryName(executable)!;
            bool machine=IsMachineExecutable(executable);
            var file=new FileInfo(Path.Combine(directory,machine?"FILES.sha256":"bridge-install.json"));
            if(!file.Exists||file.Length>2*1024*1024||!HelperContract.Trusted(file))return null;
            var manifest=machine ? MachineManifest(file.FullName,owner) : JsonSerializer.Deserialize<Manifest>(File.ReadAllBytes(file.FullName));
            if(manifest is not {Version:1,Files:not null}||manifest.Owner!=owner||manifest.Files.Count is <4 or >10000||manifest.HttpPort is <1 or >65535||
                Required.Any(r=>!manifest.Files.ContainsKey(r))||(!machine&&!IsActive(executable,owner)&&Path.GetFileName(directory).Substring(3,64)!=Identity(manifest.Files)))return null;
            var verifiedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var pair in manifest.Files){
                var item=new FileInfo(Resolve(directory,pair.Key));
                if(!HelperContract.Trusted(item)||Hash(item.FullName)!=pair.Value)return null;
                for(var parent=item.Directory;parent is not null&&!parent.FullName.Equals(directory,StringComparison.OrdinalIgnoreCase);parent=parent.Parent)
                {
                    if (!verifiedDirectories.Add(parent.FullName)) break;
                    if (!HelperContract.Trusted(parent)) return null;
                }
            }
            return manifest;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or System.Security.SecurityException){return null;}
    }
    private const string PortKey = @"Software\AI-bot\Bridge";

    private static Manifest MachineManifest(string inventory, string owner)
    {
        var files = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadLines(inventory))
        {
            if (line.Length < 67 || line.Substring(64, 2) != "  ") throw new IOException("Invalid distribution inventory");
            string name = line[66..].Replace('/', Path.DirectorySeparatorChar);
            string top = name.Split(Path.DirectorySeparatorChar)[0];
            if (top == name && (Required.Contains(name) || name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name is "LICENSE" or "THIRD_PARTY_NOTICES.md")
                || top is "Assets" or "runtimes" or "LoginHelper" or "licenses")
            {
                if (!files.TryAdd(name, line[..64].ToUpperInvariant())) throw new IOException("Duplicate distribution file");
            }
        }
        if (!MatchesPayload(Root, files.Keys))
            throw new IOException("Unexpected installed payload");
        using var settings = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(PortKey);
        int? port = settings?.GetValue("HttpPort") as int?;
        return new Manifest(1, owner, files, port is > 0 and <= 65535 ? port : null);
    }

    private static DirectorySecurity Acl(string owner){
        var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);acl.SetOwner(new SecurityIdentifier("S-1-5-32-544"));
        foreach(string sid in new[]{"S-1-5-18","S-1-5-32-544"})acl.AddAccessRule(new(new SecurityIdentifier(sid),FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        acl.AddAccessRule(new(new SecurityIdentifier(owner),FileSystemRights.ReadAndExecute,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));return acl;
    }
    private static void DirectoryProtected(string path,string owner){
        var directory=new DirectoryInfo(path);
        if(directory.Exists){if(!HelperContract.Trusted(directory))throw new IOException("bridge_existing_directory_untrusted");}
        else directory.Create(Acl(owner));
    }
    private static void SetOwner(FileInfo file){var acl=file.GetAccessControl();acl.SetOwner(new SecurityIdentifier("S-1-5-32-544"));file.SetAccessControl(acl);}
    internal static string StageDesktopUpdate(PreparedUpdate package,string executable){
        string owner=BridgeElevation.Owner;
        if(!BridgeElevation.IsAdministrator||!TrustedExecutable(executable,owner))throw new UnauthorizedAccessException("Protected administrator bridge required");
        string directory=Path.Combine(Root,".desktop-update-"+Guid.NewGuid().ToString("N"));
        DirectoryProtected(directory,owner);
        string installer=Path.Combine(directory,"setup.exe");
        try {
            File.Copy(package.File,installer);
            SetOwner(new(installer));
            if(!FirmwareFlasher.MatchesHash(installer,package.Sha256))throw new IOException("下载文件已改变，请重新下载。");
            return installer;
        }catch{
            File.Delete(installer);
            Directory.Delete(directory);
            throw;
        }
    }
    internal static bool IsCurrentPayload(Manifest manifest) =>
        MatchesPayload(AppContext.BaseDirectory, manifest.Files.Keys);

    // Both names are inside administrator-owned, immutable version directories.
    // Removal unlinks a name; published payload files are never edited in place.
    [DllImport("kernel32.dll", EntryPoint="CreateHardLinkW", ExactSpelling=true, CharSet=CharSet.Unicode)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr reserved);

    internal static string Configure(){
        AppProfileGuard.EnsureDesktopProfile();
        if(!BridgeElevation.IsAdministrator)throw new UnauthorizedAccessException("bridge_administrator_required");
        using var gate=BridgeUpgrade.LockInstallation();
        string? previous=StartupRegistration.InstalledExecutable();
        return Configure(previous, previous is null ? null : Read(previous,BridgeElevation.Owner));
    }

    internal static string Configure(string? previous, Manifest? previousManifest, Manifest? expectedMachine = null, Action<string>? timing = null){
        AppProfileGuard.EnsureDesktopProfile();if(!BridgeElevation.IsAdministrator)throw new UnauthorizedAccessException("bridge_administrator_required");
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        string owner=BridgeElevation.Owner,source=AppContext.BaseDirectory;
        if (previous is not null && previousManifest is null) throw new IOException("bridge_previous_installation_unverified");
        if (File.Exists(MachineExecutable))
        {
            var installed = Read(MachineExecutable, owner) ?? throw new IOException("bridge_machine_installation_unverified");
            if (expectedMachine is not null &&
                (!IsMachineExecutable(previous) || installed.Owner != expectedMachine.Owner ||
                 installed.HttpPort != expectedMachine.HttpPort || Identity(installed.Files) != Identity(expectedMachine.Files)))
                throw new IOException("installer_machine_inventory_changed");
            if (expectedMachine is not null && !IsMachineExecutable(StartupRegistration.InstalledExecutable()))
                throw new IOException("installer_registration_changed");
            timing?.Invoke("final_machine_inventory_verified");
            int? port = previousManifest?.HttpPort ?? installed.HttpPort;
            if (int.TryParse(Environment.GetEnvironmentVariable("AIBOT_HTTP_PORT"), out int configuredPort) && configuredPort is > 0 and <= 65535)
                port = configuredPort;
            using var machineFirewall = BridgeFirewall.Prepare(previous, MachineExecutable, port ?? BridgeFirewall.DefaultHttpPort);
            if (port.HasValue)
            {
                using var settings = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(PortKey);
                settings.SetValue("HttpPort", port.Value);
            }
            StartupRegistration.ConfigureInstalled(MachineExecutable);
            machineFirewall.Commit();
            return MachineExecutable;
        }
        if (expectedMachine is not null) throw new IOException("installer_machine_inventory_missing");
        var files=SourceFiles.Value;
        string directory=Path.Combine(Root,"v1-"+Identity(files)+"-"+owner),executable=Path.Combine(directory,"AIBotBridge.exe");
        DirectoryProtected(Root,owner);
        bool created=!Directory.Exists(directory);
        string destination=created?Path.Combine(Root,".install-"+Guid.NewGuid().ToString("N")):directory;
        DirectoryProtected(destination,owner);
        int reused=0;
        if(created){
            try{
            var preparedParents=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var pair in files){
                string from=Resolve(source,pair.Key),to=Resolve(destination,pair.Key);var item=new FileInfo(from);
                if(item.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("bridge_payload_link");
                for(var ancestor=item.Directory;ancestor is not null&&!ancestor.FullName.Equals(Path.TrimEndingDirectorySeparator(source),StringComparison.OrdinalIgnoreCase);ancestor=ancestor.Parent)
                    if(ancestor.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("bridge_payload_link");
                var parents=new Stack<string>();for(string? path=Path.GetDirectoryName(to);path is not null&&path!=destination;path=Path.GetDirectoryName(path))parents.Push(path);
                foreach(string path in parents)
                    if(preparedParents.Add(path)) DirectoryProtected(path,owner);
                if(previousManifest is not null && previousManifest.Files.TryGetValue(pair.Key,out var oldHash)
                    && oldHash==pair.Value && CreateHardLink(to,Resolve(Path.GetDirectoryName(previous!)!,pair.Key),IntPtr.Zero)){
                    reused++;
                    continue;
                }
                File.Copy(from,to,false);SetOwner(new(to));if(Hash(to)!=pair.Value)throw new IOException("bridge_payload_changed");
            }
            int? port=int.TryParse(Environment.GetEnvironmentVariable("AIBOT_HTTP_PORT"),out int configured)&&configured is >0 and <=65535?configured:previousManifest?.HttpPort;
            string manifest=Path.Combine(destination,"bridge-install.json");File.WriteAllText(manifest,JsonSerializer.Serialize(new Manifest(1,owner,files,port)));SetOwner(new(manifest));
            Directory.Move(destination,directory);
            }catch{
                // Only this invocation's fresh, administrator-owned staging
                // directory is disposable. Never remove an existing candidate.
                if(Path.GetDirectoryName(destination)==Root&&Path.GetFileName(destination).StartsWith(".install-",StringComparison.Ordinal)&&
                    HelperContract.Trusted(new DirectoryInfo(destination))&&
                    !Directory.EnumerateFileSystemEntries(destination,"*",SearchOption.AllDirectories).Any(p=>File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)))
                    Directory.Delete(destination,true);
                throw;
            }
        }
        Tab5LocalDiagnostics.Write($"BRIDGE_UPGRADE stage=payload_prepared reusedFiles={reused} totalFiles={files.Count} elapsedMs={elapsed.ElapsedMilliseconds}");
        var manifestRead=Read(executable,owner)??throw new IOException("bridge_install_verification_failed");
        Tab5LocalDiagnostics.Write($"BRIDGE_UPGRADE stage=payload_verified elapsedMs={elapsed.ElapsedMilliseconds}");
        string active=Path.Combine(ActiveDirectory(owner),"AIBotBridge.exe");
        using var firewall=BridgeFirewall.Prepare(previous,active,manifestRead.HttpPort??BridgeFirewall.DefaultHttpPort);
        Activate(manifestRead,previous);
        firewall.Commit();
        int cleanup=LegacyClaudeAdminCleanup.Remove();
        Tab5LocalDiagnostics.Write("BRIDGE_ADMIN stage=configured legacyCleanup="+cleanup);
        return active;
    }

    // Keep the executable that actually requests Windows consent at one physical path.
    // Stage from an already verified, immutable archive; the live path is never a junction.
    internal static void Activate(Manifest next,string? registered){
        string owner=BridgeElevation.Owner, live=ActiveDirectory(owner);
        if(!BridgeElevation.IsAdministrator||next.Owner!=owner)throw new UnauthorizedAccessException();
        string active=Path.Combine(live,"AIBotBridge.exe"), archive=ArchiveExecutable(next);
        string source=Path.GetDirectoryName(archive)!;
        var old=Directory.Exists(live)?Read(active,owner)??throw new IOException("bridge_active_unverified"):null;
        if(old is not null&&Identity(old.Files)==Identity(next.Files)){
            StartupRegistration.ConfigureInstalled(active);
            return;
        }
        if(Read(archive,owner) is null)throw new IOException("bridge_archive_unverified");
        string stage=Path.Combine(Root,".activate-"+Guid.NewGuid().ToString("N"));
        string backup=Path.Combine(Root,".retired-"+Guid.NewGuid().ToString("N"));
        DirectoryProtected(stage,owner);
        bool retired=false,promoted=false,committed=false;
        try{
            foreach(var name in next.Files.Keys.Append("bridge-install.json")){
                string from=Resolve(source,name),to=Resolve(stage,name);
                var parents=new Stack<string>();
                for(string? path=Path.GetDirectoryName(to);path!=stage&&path is not null&&!Directory.Exists(path);path=Path.GetDirectoryName(path))parents.Push(path);
                foreach(string parent in parents)DirectoryProtected(parent,owner);
                if(!CreateHardLink(to,from,IntPtr.Zero)){
                    File.Copy(from,to);SetOwner(new(to));
                }
            }
            if(old is not null){
                // Keep a bootable scheduled action even across loss of power between renames.
                if(IsActive(registered??"",owner)){
                    string fallback=ArchiveExecutable(old);
                    if(Read(fallback,owner) is null)throw new IOException("bridge_rollback_archive_unverified");
                    StartupRegistration.ConfigureInstalled(fallback);
                }
                ValidateTree(live,old);
                MoveRunDirectory(live,backup);
                retired=true;
            }
            MoveRunDirectory(stage,live);
            promoted=true;
            if(Read(active,owner) is null)throw new IOException("bridge_active_verification_failed");
            StartupRegistration.ConfigureInstalled(active);
            committed=true;
        }catch{
            if(promoted)MoveRunDirectory(live,stage);
            if(retired)MoveRunDirectory(backup,live);
            if(registered is not null)StartupRegistration.ConfigureInstalled(registered);
            throw;
        }finally{
            if(Directory.Exists(stage))RemoveClone(stage,next);
            if(committed&&retired)RemoveClone(backup,old!);
        }
    }

    private static void MoveRunDirectory(string from,string to){
        // The tray's companion guard can still be exiting after the task reports Ready.
        var wait=System.Diagnostics.Stopwatch.StartNew();
        while(true){
            try{Directory.Move(from,to);return;}
            catch(IOException ex) when((ex.HResult&0xffff) is 32 or 33 && wait.Elapsed<TimeSpan.FromSeconds(12)){
                Thread.Sleep(200);
            }
            catch(IOException ex){throw new IOException($"Bridge directory switch failed ({Path.GetFileName(from)} to {Path.GetFileName(to)})",ex);}
        }
    }

    private static List<FileSystemInfo> ValidateTree(string directory,Manifest manifest){
        var allowed=manifest.Files.Keys.Append("bridge-install.json").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var entries=new List<FileSystemInfo>();
        var pending=new Stack<DirectoryInfo>();pending.Push(new(directory));
        while(pending.TryPop(out var parent)){
            if(!HelperContract.Trusted(parent))throw new IOException("Unrecognized bridge directory retained");
            foreach(var item in parent.EnumerateFileSystemInfos()){
                if(!HelperContract.Trusted(item)||item is FileInfo&&!allowed.Contains(Path.GetRelativePath(directory,item.FullName)))
                    throw new IOException("Unrecognized bridge files retained");
                entries.Add(item);
                if(item is DirectoryInfo child)pending.Push(child);
            }
        }
        return entries;
    }
    private static void RemoveClone(string path,Manifest manifest){
        if(Path.GetDirectoryName(path)!=Root||!(Path.GetFileName(path).StartsWith(".activate-",StringComparison.Ordinal)
            ||Path.GetFileName(path).StartsWith(".retired-",StringComparison.Ordinal)))throw new IOException("Unexpected bridge clone path");
        var entries=ValidateTree(path,manifest);
        foreach(var file in entries.OfType<FileInfo>())file.Delete();
        foreach(var child in entries.OfType<DirectoryInfo>().OrderByDescending(d=>d.FullName.Length))child.Delete();
        Directory.Delete(path);
    }
    internal static void Remove(){
        AppProfileGuard.EnsureDesktopProfile();if(!BridgeElevation.IsAdministrator)throw new UnauthorizedAccessException();
        using var gate=BridgeUpgrade.LockInstallation();
        string owner=BridgeElevation.Owner;if(!Directory.Exists(Root))return;
        var payloads=Directory.EnumerateDirectories(Root).Where(p=>OwnedPath(p,owner)||p.Equals(ActiveDirectory(owner),StringComparison.OrdinalIgnoreCase))
            .Select(p=>(Directory:p,Manifest:Read(Path.Combine(p,"AIBotBridge.exe"),owner))).ToArray();
        if(payloads.Any(p=>p.Manifest is null))throw new IOException("Unrecognized bridge files retained");
        // Validate every path and inventory before deleting the task or files.
        var entries=new List<FileSystemInfo>();
        foreach(var payload in payloads)entries.AddRange(ValidateTree(payload.Directory,payload.Manifest!));
        StartupRegistration.RemoveInstalled();
        foreach(var file in entries.OfType<FileInfo>())file.Delete();
        foreach(var directory in entries.OfType<DirectoryInfo>().OrderByDescending(d=>d.FullName.Length))directory.Delete();
        foreach(var payload in payloads)Directory.Delete(payload.Directory);
        _=LegacyClaudeAdminCleanup.Remove();
    }
}
