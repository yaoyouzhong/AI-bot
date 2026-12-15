"""Exercise the production compiled setup on a disposable Windows CI host.

A synthetic child checks exact status propagation, followed by the actual native
product for integrity, registration failure, startup failure and tray readiness.
Real published old binaries and physical devices remain separate acceptance.
Never run on a user's workstation. No dependency installers, tasks or devices run.
"""
import hashlib
import json
import os
import re
from pathlib import Path
import subprocess
import tempfile
import time
import urllib.request
import winreg
import zipfile

from test_installer_language import TOOL_URL, TOOL_SHA, compile_script
from collect_distribution_materials import manifest

ROOT = Path(__file__).resolve().parents[1]
APP = Path(os.environ['ProgramFiles']) / 'AI-bot'
UNINSTALL = r'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8B24B155-4218-4B40-AD4A-6185901D351B}_is1'
WEBVIEW = r'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'


def run(command, **kwargs):
    return subprocess.run(list(map(str, command)), check=True, timeout=240, **kwargs)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def timing_stages(log, token):
    return re.findall(rf'{token} (?:mode=\w+ )?stage=([a-z_]+)', log)


def assert_ordered_stages(actual, expected):
    # Match a subsequence, not exact text: timings also report other phases.
    cursor = iter(actual)
    for item in expected:
        assert item in cursor, (item, actual)


def main():
    if os.environ.get('GITHUB_ACTIONS') != 'true' or os.environ.get('RUNNER_OS') != 'Windows':
        raise RuntimeError('Only a disposable Windows GitHub Actions runner is authorized')
    if APP.exists():
        raise RuntimeError('Existing installation retained; refusing native fixture')
    try:
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, UNINSTALL):
            raise RuntimeError('Existing installation registration retained')
    except FileNotFoundError:
        pass
    checks = []
    with tempfile.TemporaryDirectory(prefix='aibot-upgrade-ci-') as temp:
        work = Path(temp)
        package = work / 'inno.nupkg'
        package.write_bytes(urllib.request.urlopen(TOOL_URL, timeout=60).read())
        assert digest(package) == TOOL_SHA
        with zipfile.ZipFile(package) as archive:
            archive.extractall(work / 'compiler')
        compiler = next((work / 'compiler').rglob('ISCC.exe'))
        fixture = work / 'fixture'
        fixture.mkdir()
        (fixture / 'fixture.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><AssemblyName>AIBotBridge</AssemblyName><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>''')
        (fixture / 'Program.cs').write_text('''Console.WriteLine("INSTALLER_CHILD_FIXTURE " + string.Join(" ",args)); return int.Parse(File.ReadAllText(Environment.GetEnvironmentVariable("AIBOT_INSTALLER_FIXTURE_RESULT")!));''')
        stage = work / 'stage'
        run(['dotnet', 'publish', fixture / 'fixture.csproj', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '-o', stage])
        (stage / 'LICENSE').write_text('Disposable compiler/child fixture only.\n')
        (stage / 'EDITION.json').write_bytes(b'{"edition":"standard"}')
        manifest(stage)
        deps = work / 'deps'
        deps.mkdir()
        (deps / 'webview2-bootstrapper.exe').write_bytes(b'not executed')
        output = work / 'compiled'
        output.mkdir()
        compile_script(compiler, ['/DAppVersion=0.0.0', f'/DStageDir={stage}', f'/DDependencyDir={deps}', f'/DOutputDirPath={output}', '/DDesktopUrl=https://example.invalid/never-used', '/DDesktopSha256=' + '0' * 64, str(ROOT / 'windows-app/installer/setup.iss')])
        setup = output / 'AI-bot-bridge-v0.0.0-windows-x64-setup.exe'
        result = work / 'child-result'
        os.environ['AIBOT_INSTALLER_FIXTURE_RESULT'] = str(result)
        # The fixture does not use WebView. Preserve its real value, if any; this
        # isolated marker prevents dependency bootstrapper execution in this test.
        with winreg.CreateKeyEx(winreg.HKEY_CURRENT_USER, WEBVIEW, 0, winreg.KEY_ALL_ACCESS | winreg.KEY_WOW64_32KEY) as key:
            try:
                saved_webview = winreg.QueryValueEx(key, 'pv')
            except FileNotFoundError:
                saved_webview = None
            winreg.SetValueEx(key, 'pv', 0, winreg.REG_SZ, '1.0.0.0')
        try:
            probe = work / 'compiler-probe.ps1'
            probe.write_text('''$ErrorActionPreference='Stop'
Write-Output ('INSTALLER_CSC_PROBE language='+$ExecutionContext.SessionState.LanguageMode)
Add-Type -TypeDefinition 'public static class InstallerCompilerProbe {public static int Value(){return 1;}}'
if ([InstallerCompilerProbe]::Value() -ne 1) {throw 'Compiler probe failed'}
''')
            run(['powershell', '-NoProfile', '-File', probe])
            run(['powershell', '-NoProfile', '-File', ROOT / 'windows-app/installer/prepare_machine_directory.ps1'])
            profile = Path(os.environ['APPDATA']) / 'AI-bot'
            profile.mkdir(exist_ok=True)
            settings = profile / 'settings.json'
            devices = profile / 'devices.json'
            if settings.exists() or devices.exists():
                raise RuntimeError('Existing desktop profile retained; refusing fixture overwrite')
            settings_values = {'ui_language': 'en', 'weather_auto_location': 'false', 'display_mode': 'auto'}
            settings.write_text(json.dumps(settings_values), encoding='utf-8')
            devices.write_text(json.dumps({'Version': 1, 'MigrationComplete': True, 'LegacyDecisionPending': False, 'DesktopQuotaHistory': False, 'Devices': []}), encoding='utf-8')
            devices_hash = digest(devices)
            saved_gallery = profile / 'fixture-user-gallery' / 'image.jpg'
            saved_gallery.parent.mkdir()
            saved_gallery.write_bytes(b'actual profile user gallery fixture')
            saved_gallery_hash = digest(saved_gallery)

            def user_data_preserved():
                current = json.loads(settings.read_text(encoding='utf-8-sig'))
                assert all(current.get(key) == value for key, value in settings_values.items())
                assert digest(devices) == devices_hash and digest(saved_gallery) == saved_gallery_hash

            old = {}
            for name in ['AIBotBridge.exe', 'AIBotBridge.dll', 'AIBotBridge.deps.json', 'AIBotBridge.runtimeconfig.json', 'LICENSE', 'runtimes/unix/lib/net8.0/retired.dll']:
                path = APP / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(('old fixture ' + name).encode())
                old[name] = digest(path)
            user_file = APP / 'user/config.json'
            user_file.parent.mkdir()
            user_file.write_text('{"keep":"user data"}')
            gallery = APP / 'user/gallery/image.jpg'
            gallery.parent.mkdir(parents=True)
            gallery.write_bytes(b'user gallery')
            unknown = APP / 'unknown.txt'
            unknown.write_bytes(b'unknown')
            (APP / 'FILES.sha256').write_text(''.join(f'{sha}  {name}\n' for name, sha in old.items()))
            # Exact untracked standard metadata from the R20 overlay.
            metadata = APP / 'EDITION.json'
            metadata.write_bytes(json.dumps(dict(bundledArt=False, optionalArt=True, edition="standard",
                                                  version="0.6.49"), indent=2).replace('\n', '\r\n').encode() + b'\r\n')
            # Explicit administrator ownership matches the production trust guard.
            protect = work / 'protect.ps1'
            protect.write_text('''param($Root)
$ErrorActionPreference='Stop'
Get-ChildItem -LiteralPath $Root -Force -Recurse | ForEach-Object {$acl=$_.GetAccessControl();$acl.SetOwner([Security.Principal.SecurityIdentifier]'S-1-5-32-544');$_.SetAccessControl($acl)}
''')
            run(['powershell', '-NoProfile', '-File', protect, APP])
            baseline = {p.relative_to(APP).as_posix(): digest(p) for p in APP.rglob('*') if p.is_file()}

            def install(label, expected):
                log = work / (label + '.log')
                completed = subprocess.run([str(setup), '/SP-', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/AIBOTUPDATE=1', f'/LOG={log}'], timeout=180)
                assert (completed.returncode != 0 if expected is None else completed.returncode == expected), (label, completed.returncode, log.read_text(encoding='utf-8-sig', errors='replace')[-12000:])
                user_data_preserved()
                checks.append(label)
                print(f'INSTALLER_CASE_OK {label} exit={completed.returncode}', flush=True)
                return log.read_text(encoding='utf-8-sig', errors='replace')

            original_metadata = metadata.read_bytes()
            metadata.write_bytes(b'{"user":"unknown"}')
            refusal = install('unknown-metadata-before-shutdown', 7)
            assert 'Unrecognized destination retained:' in refusal and 'EDITION.json' in refusal
            assert 'stage=shutdown_check_begin' not in refusal and not list(APP.glob('.install-*/plan.json'))
            assert metadata.read_bytes() == b'{"user":"unknown"}'
            metadata.write_bytes(original_metadata)

            pending_test = APP / ('.install-' + 'b' * 32)
            pending_test.mkdir()
            marker = pending_test / 'plan.json'
            marker.write_bytes(b'pending fixture')
            run(['powershell', '-NoProfile', '-File', protect, APP])
            refusal = install('pending-snapshot-before-shutdown', 7)
            assert 'Pending installer recovery' in refusal and 'stage=shutdown_check_begin' not in refusal
            assert marker.read_bytes() == b'pending fixture'
            marker.unlink()
            pending_test.rmdir()

            # A deliberately untrusted ACL on this disposable fixture must
            # block before file mutation. Save/restore the exact descriptor.
            acl_script = work / 'acl-refusal.ps1'
            acl_receipt = work / 'acl-before.txt'
            acl_script.write_text(r"""param($Mode,$File,$Receipt)
$ErrorActionPreference='Stop'
$item=[IO.FileInfo]$File
$acl=$item.GetAccessControl()
if ($Mode -eq 'weaken') {
    [IO.File]::WriteAllText($Receipt,$acl.GetSecurityDescriptorSddlForm('All'))
    $rule=[Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]'S-1-5-32-545','Write','Allow')
    $acl.AddAccessRule($rule);$item.SetAccessControl($acl)
} else {
    $acl.SetSecurityDescriptorSddlForm([IO.File]::ReadAllText($Receipt));$item.SetAccessControl($acl)
}
""")
            result.write_text('0')
            try:
                run(['powershell', '-NoProfile', '-File', acl_script, 'weaken', APP / 'AIBotBridge.dll', acl_receipt])
                install('untrusted-file-acl-refused-before-mutation', 7)
                assert all(digest(APP / name) == sha for name, sha in baseline.items())
                assert not list(APP.glob('.install-*/plan.json'))
            finally:
                if acl_receipt.exists():
                    run(['powershell', '-NoProfile', '-File', acl_script, 'restore', APP / 'AIBotBridge.dll', acl_receipt])

            # The snapshot fast path must still reject a writable ACL even
            # when its owner already is Administrators. Use a fresh fixture,
            # not the real payload or any user data.
            snapshot_probe = work / 'snapshot-acl.ps1'
            snapshot_probe.write_text(r"""param($Root,$Helper)
$ErrorActionPreference='Stop'
. $Helper
$fixture = Join-Path $Root ('.install-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $fixture
$file = Join-Path $fixture 'fixture.bin'
try {
    [IO.File]::WriteAllText($file,'isolated snapshot')
    Protect-InstallerSnapshot $fixture
    $item=[IO.FileInfo]$file
    $acl=$item.GetAccessControl()
    if ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -ne 'S-1-5-32-544') { throw 'Snapshot owner not protected' }
    $before=$acl.GetSecurityDescriptorSddlForm('All')
    try {
        $rule=[Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]'S-1-5-32-545','Write','Allow')
        $acl.AddAccessRule($rule);$item.SetAccessControl($acl)
        $refused=$false
        try { Protect-InstallerSnapshot $fixture } catch { $refused=$true }
        if (!$refused) {throw 'Correct owner concealed untrusted ACL'}
    } finally {
        $acl=$item.GetAccessControl();$acl.SetSecurityDescriptorSddlForm($before);$item.SetAccessControl($acl)
    }
    Protect-InstallerSnapshot $fixture
} finally {
    [IO.File]::Delete($file);[IO.Directory]::Delete($fixture,$false)
}
""")
            run(['powershell', '-NoProfile', '-File', snapshot_probe, APP, ROOT / 'windows-app/installer/payload_transaction.ps1'])
            checks.append('snapshot-correct-owner-still-rejects-untrusted-acl')

            # A real Windows file handle holds a replaced DLL after the tray
            # mutex is absent. Bounded wait must fail before payload mutation.
            holder = work / 'hold.ps1'
            ready = work / 'locked'
            holder.write_text('''param($File,$Ready)
$stream=[IO.File]::Open($File,'Open','Read','None')
try {[IO.File]::WriteAllText($Ready,'ready');Start-Sleep -Seconds 75} finally {$stream.Dispose()}
''')
            lock = subprocess.Popen(['powershell', '-NoProfile', '-File', str(holder), str(APP / 'AIBotBridge.dll'), str(ready)])
            try:
                until = time.monotonic() + 15
                while not ready.exists() and time.monotonic() < until:
                    time.sleep(.1)
                assert ready.exists()
                result.write_text('0')
                install('bounded-file-lock', 7)
            finally:
                # Terminate only this fixture's own test process, never a holder
                # discovered by the product. Production code has no kill path.
                lock.terminate()
                lock.wait(timeout=15)
            assert all(digest(APP / name) == sha for name, sha in baseline.items())

            # A transient holder must be waited out before hashing or copying.
            ready.unlink()
            holder.write_text(holder.read_text().replace('Seconds 75', 'Seconds 3'))
            lock = subprocess.Popen(['powershell', '-NoProfile', '-File', str(holder), str(APP / 'AIBotBridge.dll'), str(ready)])
            until = time.monotonic() + 15
            while not ready.exists() and time.monotonic() < until:
                time.sleep(.1)
            assert ready.exists()
            result.write_text('17')
            install('temporary-lock-release-then-child-failure', 17)
            lock.wait(timeout=15)
            assert all(digest(APP / name) == sha for name, sha in baseline.items())

            result.write_text('17')
            install('registration-start-child-failure', 17)
            assert all(digest(APP / name) == sha for name, sha in baseline.items())
            assert not list(APP.glob('unins*.exe')), 'New uninstall metadata survived rollback'
            assert not list(APP.glob('.install-*/plan.json'))
            checks.append('old-bytes-inventory-and-user-data-restored')
            result.write_text('0')
            install('successful-overlay', 0)
            assert digest(metadata) == digest(stage / 'EDITION.json')
            assert not (APP / 'runtimes/unix/lib/net8.0/retired.dll').exists()
            assert all(digest(APP / name) == digest(stage / name) for name in ['AIBotBridge.exe', 'AIBotBridge.dll', 'FILES.sha256'])
            assert digest(user_file) == baseline['user/config.json'] and digest(gallery) == baseline['user/gallery/image.jpg'] and digest(unknown) == baseline['unknown.txt']
            checks.append('obsolete-only-cleanup-and-user-data-preserved')

            # Now compile the real native product from this checkout. The
            # synthetic phase above does not stand in for these task/readiness
            # checks. There is no user profile or device on this disposable host.
            real_stage = work / 'real-stage'
            run(['dotnet', 'publish', ROOT / 'windows-app/AIBotBridge/AIBotBridge.csproj', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '-o', real_stage])
            (real_stage / 'LICENSE').write_bytes((ROOT / 'LICENSE').read_bytes())
            (real_stage / 'THIRD_PARTY_NOTICES.md').write_bytes((ROOT / 'THIRD_PARTY_NOTICES.md').read_bytes())
            manifest(real_stage)
            real_output = work / 'real-compiled'
            real_output.mkdir()
            compile_script(compiler, ['/DAppVersion=0.0.0', f'/DStageDir={real_stage}', f'/DDependencyDir={deps}', f'/DOutputDirPath={real_output}', '/DDesktopUrl=https://example.invalid/never-used', '/DDesktopSha256=' + '0' * 64, str(ROOT / 'windows-app/installer/setup.iss')])
            setup = real_output / 'AI-bot-bridge-v0.0.0-windows-x64-setup.exe'
            old_installed = {p.name: digest(p) for p in APP.iterdir() if p.is_file()}

            # The real product must reject a wrong hash from a compiled fixture
            # package; no integrity guard is stubbed out for this case.
            good_setup = setup
            good_inventory = (real_stage / 'FILES.sha256').read_bytes()
            bad_lines = []
            for line in good_inventory.decode('ascii').splitlines():
                if line.endswith('  AIBotBridge.dll'):
                    line = '0' * 64 + line[64:]
                bad_lines.append(line)
            (real_stage / 'FILES.sha256').write_text('\n'.join(bad_lines) + '\n', encoding='ascii')
            bad_output = work / 'bad-hash-compiled'
            bad_output.mkdir()
            compile_script(compiler, ['/DAppVersion=0.0.0', f'/DStageDir={real_stage}', f'/DDependencyDir={deps}', f'/DOutputDirPath={bad_output}', '/DDesktopUrl=https://example.invalid/never-used', '/DDesktopSha256=' + '0' * 64, str(ROOT / 'windows-app/installer/setup.iss')])
            (real_stage / 'FILES.sha256').write_bytes(good_inventory)
            setup = bad_output / 'AI-bot-bridge-v0.0.0-windows-x64-setup.exe'
            install('real-product-hash-failure', 1)
            pending = list(APP.glob('.install-*/plan.json'))
            assert len(pending) == 1, 'Unrecognized changed bytes must retain the recovery snapshot'
            assert 'INSTALLER_ROLLBACK_INCOMPLETE' in (work / 'real-product-hash-failure.log').read_text(encoding='utf-8-sig', errors='replace')
            # A bad declared hash is indistinguishable from an independent file
            # modification. The product must fail and retain it, not overwrite
            # unrecognized bytes. This fixture can prove its own old DLL bytes,
            # restore just that fixture file, then use the normal recovery core.
            import shutil
            shutil.copyfile(stage / 'AIBotBridge.dll', APP / 'AIBotBridge.dll')
            run(['powershell', '-NoProfile', '-File', ROOT / 'windows-app/installer/payload_transaction.ps1', '-Mode', 'Rollback', '-TransactionDirectory', pending[0].parent])
            assert all(digest(APP / name) == sha for name, sha in old_installed.items())
            checks.append('hash-failure-retains-unknown-bytes-and-recovery-evidence')
            setup = good_setup

            def restored():
                assert all(digest(APP / name) == sha for name, sha in old_installed.items()), 'Old installed bytes/metadata were not restored'
                assert digest(user_file) == baseline['user/config.json'] and digest(gallery) == baseline['user/gallery/image.jpg'] and digest(unknown) == baseline['unknown.txt']

            foreign = APP / 'AIBotLoginHelper.dll'
            assert not (real_stage / foreign.name).exists() and (real_stage / 'LoginHelper' / foreign.name).exists()
            assert not foreign.exists()
            foreign.write_bytes(b'unknown payload member must be retained')
            run(['powershell', '-NoProfile', '-File', protect, APP])
            refusal = install('real-product-integrity-failure', 7)
            assert 'Conflicting library retained:' in refusal and foreign.name in refusal
            assert 'stage=shutdown_check_begin' not in refusal
            restored()
            assert foreign.read_bytes() == b'unknown payload member must be retained'
            foreign.unlink()  # This test's own file, never a product cleanup.

            task_script = work / 'task.ps1'
            task_script.write_text(r'''param($Operation,$Report)
$ErrorActionPreference='Stop'
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$name='AI-bot-Logon-'+$sid
$service=New-Object -ComObject Schedule.Service
$service.Connect();$folder=$service.GetFolder('\')
if ($Operation -eq 'conflict') {
    foreach ($existing in $folder.GetTasks(0)) {if ($existing.Name -eq $name) {throw 'Existing task retained'}}
    $d=$service.NewTask(0);$d.Principal.UserId=$sid;$d.Principal.LogonType=3;$d.Principal.RunLevel=1
    $t=$d.Triggers.Create(9);$t.UserId=$sid
    $a=$d.Actions.Create(0);$a.Path=Join-Path $env:SystemRoot 'System32\cmd.exe';$a.Arguments='/c exit 0'
    $null=$folder.RegisterTaskDefinition($name,$d,2,$sid,$null,3)
} elseif ($Operation -eq 'remove') {foreach ($task in $folder.GetTasks(0)) {if ($task.Name -eq $name) {$folder.DeleteTask($name,0)}}}
elseif ($Operation -eq 'inspect') {
    $task=$folder.GetTask($name)
    @{Xml=$task.Xml;Security=$task.GetSecurityDescriptor(7)} | ConvertTo-Json | Set-Content -LiteralPath $Report -Encoding UTF8
}
else {
    $task=$folder.GetTask($name);$d=$task.Definition;$security=$task.GetSecurityDescriptor(7)
    $d.Settings.ExecutionTimeLimit='PT0S'
    if ($Operation -eq 'deny') {$d.Settings.AllowDemandStart=$false;$d.Triggers.Item(1).Enabled=$false} else {$d.Settings.AllowDemandStart=$true}
    $updated=$folder.RegisterTaskDefinition($name,$d,6 -bor 0x10,$sid,$null,3,$security)
    $updated.SetSecurityDescriptor($security,0x10)
}
''')
            run(['powershell', '-NoProfile', '-File', task_script, 'conflict'])
            try:
                original_task=work/'conflict-task.json'
                run(['powershell', '-NoProfile', '-File', task_script, 'inspect', original_task])
                install('real-product-registration-failure', 1)
                recovered_task=work/'conflict-task-recovered.json'
                run(['powershell', '-NoProfile', '-File', task_script, 'inspect', recovered_task])
                assert original_task.read_bytes()==recovered_task.read_bytes(), 'Unrecognized task was changed'
                restored()
            finally:
                run(['powershell', '-NoProfile', '-File', task_script, 'remove'])

            # Register the trusted baseline with the real entry. Verify demand
            # start failure separately from a tray that exits normally before
            # the required readiness observation. No process is forcibly killed.
            run([real_stage / 'AIBotBridge.exe', '--install-admin-bridge'])
            try:
                run(['powershell', '-NoProfile', '-File', task_script, 'deny'])
                original_task=work/'startup-task.json'
                run(['powershell', '-NoProfile', '-File', task_script, 'inspect', original_task])
                install('real-product-demand-start-failure', 1)
                recovered_task=work/'startup-task-recovered.json'
                run(['powershell', '-NoProfile', '-File', task_script, 'inspect', recovered_task])
                assert original_task.read_bytes()==recovered_task.read_bytes(), 'Trusted task XML/DACL/logon choice was not restored'
                restored()
                run(['powershell', '-NoProfile', '-File', task_script, 'normal'])
                run(['powershell', '-NoProfile', '-File', task_script, 'inspect', original_task])
                exit_script=work/'normal-early-exit.ps1'
                exit_receipt=work/'normal-early-exit.txt'
                exit_script.write_text(r'''param($Root,$Receipt)
$ErrorActionPreference='Stop'
$name='Local\AIBotBridge.Exit.'+[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$timer=[Diagnostics.Stopwatch]::StartNew()
do {
    $owned=$false
    foreach ($process in [Diagnostics.Process]::GetProcessesByName('AIBotBridge')) {
        try {if ($process.MainModule.FileName -eq (Join-Path $Root 'AIBotBridge.exe')) {$owned=$true}}
        catch [InvalidOperationException] {} finally {$process.Dispose()}
    }
    $signal=$null
    if ($owned -and [Threading.EventWaitHandle]::TryOpenExisting($name,[ref]$signal)) {
        try {$null=$signal.Set()} finally {$signal.Dispose()}
        [IO.File]::WriteAllText($Receipt,'NORMAL_EXIT_REQUESTED');exit 0
    }
    Start-Sleep -Milliseconds 20
} while ($timer.ElapsedMilliseconds -lt 60000)
throw 'Owned tray exit event not observed'
''')
                exit_worker=subprocess.Popen(['powershell','-NoProfile','-File',str(exit_script),str(APP),str(exit_receipt)])
                try:
                    install('real-product-early-normal-exit-failure', 1)
                    assert exit_worker.wait(timeout=15)==0 and exit_receipt.read_text()=='NORMAL_EXIT_REQUESTED'
                    run(['powershell', '-NoProfile', '-File', task_script, 'inspect', recovered_task])
                    assert original_task.read_bytes()==recovered_task.read_bytes(), 'Early-exit task snapshot not restored'
                    restored()
                finally:
                    if exit_worker.poll() is None: # Only this fixture's own watcher.
                        exit_worker.terminate();exit_worker.wait(timeout=15)
                unrelated = APP / 'unrelated-fixture.dll'
                assert not unrelated.exists()
                unrelated.write_bytes(b'not a product dependency')
                run(['powershell', '-NoProfile', '-File', protect, APP])
                install('real-product-registration-and-ready-tray', 0)
                assert unrelated.read_bytes() == b'not a product dependency'
                tray_diag = Path(os.environ['LOCALAPPDATA']) / 'AI-bot/diagnostics/tab5.log'

                def latest_ready_timing():
                    return next((line for line in reversed(tray_diag.read_text(encoding='utf-8-sig', errors='replace').splitlines())
                                 if 'INSTALLER_TRAY_TIMING result=ready_idle ' in line), '') if tray_diag.exists() else ''

                previous_ready_timing = latest_ready_timing()
                # Normal overwrite through the compiled production entry with
                # a running real tray, rather than assuming synthetic locks are
                # an end-to-end restart test. This is a same-candidate overlay
                # on an isolated runner, NOT a published old->new device result.
                log = install('real-product-live-overwrite-with-timing', 0)
                assert unrelated.read_bytes() == b'not a product dependency'
                assert log.index('stage=preflight_passed') < log.index('stage=shutdown_check_begin')
                # Cross-process QPC: never substitute a child message for process completion.
                def counter(pattern):
                    match = re.search(pattern, log)
                    assert match, pattern
                    return int(match[1])
                launch = counter(r'INSTALLER_DIRECTORY stage=launch qpc=(\d+)')
                returned = counter(r'INSTALLER_DIRECTORY stage=returned qpc=(\d+)')
                row = re.search(r'INSTALLER_DIRECTORY entered=(\d+) root=(\d+) walked=(\d+) finished=(\d+) frequency=(\d+)', log)
                assert row and 'INSTALLER_DIRECTORY started=1 exit=0' in log
                entered, root_checked, walked, finished, hz = map(int, row.groups())
                assert hz > 0 and launch <= entered <= root_checked <= walked <= finished <= returned
                print('INSTALLER_DIRECTORY_MS', [(b-a)*1000/hz for a,b in zip(
                    (launch,entered,root_checked,walked,finished), (entered,root_checked,walked,finished,returned))])
                assert_ordered_stages(timing_stages(log, 'INSTALLER_TIMING'), [
                    'prepare_begin', 'directory_prepared', 'prerequisites_checked',
                    'transaction_inputs_extracted', 'shutdown_check_begin', 'bridge_exit_signaled',
                    'shutdown_check_end', 'transaction_begin', 'transaction_end',
                    'overlay_begin', 'overlay_end', 'completion_begin', 'completion_end', 'commit_end'])
                assert_ordered_stages(timing_stages(log, 'INSTALLER_TRANSACTION_TIMING'), [
                    'root_and_pending_checked', 'inventories_and_paths_checked', 'lock_inspection_initialized',
                    'product_processes_released', 'payload_holders_released', 'payload_plan_hashed',
                    'metadata_acl_checked', 'registry_shortcuts_captured', 'snapshot_copied_verified',
                    'snapshot_protected', 'retired_payload_removed', 'journal_read',
                    'snapshot_reverified', 'snapshot_cleanup_completed'])
                assert_ordered_stages(timing_stages(log, 'INSTALLER_COMPLETION_TIMING'), [
                    'identity_and_gate_checked', 'machine_inventory_verified', 'registration_snapshot',
                    'same_machine_inventory_reused', 'firewall_prepared', 'final_machine_inventory_verified', 'configured_and_verified',
                    'task_started', 'tray_process_observed', 'tray_ready_event_opened',
                    'tray_ready_observed', 'tray_survival_confirmed', 'registration_committed'])
                # The first tick is expedited, not replaced by an artificial
                # ready flag. Check phases from the actual newly started tray.
                tray_timing = latest_ready_timing()
                assert tray_timing and tray_timing != previous_ready_timing, 'New tray timing record not found'
                phases = {key: int(value) for key, value in re.findall(r'([a-z_]+)Ms=(\d+)', tray_timing)}
                phase_order = ['entry', 'protected_entry_verified', 'instance_acquired', 'service_initialization_returned',
                               'context_constructed', 'message_loop_entered', 'first_tick',
                               'first_refresh_entered', 'first_refresh_completed', 'ready_idle']
                actual = [phases[key] for key in phase_order]
                assert actual == sorted(actual), (phase_order, actual)
                # Allow small elapsed-clock measurement jitter; the production
                # WaitForExit(2000) and second ready observation are unchanged.
                survival = re.search(r'INSTALLER_COMPLETION_TIMING stage=tray_survival_confirmed elapsedMs=\d+ durationMs=(\d+)', log)
                assert survival and int(survival[1]) >= 1950, 'Two-second tray observation not preserved'
                print('INSTALLER_ACTUAL_TRAY_TIMING ' + tray_timing, flush=True)
                checks.append('actual-live-overwrite-timing-order-and-same-machine-verification')
                checks.append('expedited-first-refresh-real-tray-and-survival-confirmed')
                assert digest(APP / 'AIBotBridge.dll') == digest(real_stage / 'AIBotBridge.dll')
                assert digest(user_file) == baseline['user/config.json'] and digest(gallery) == baseline['user/gallery/image.jpg']
                user_data_preserved()
                run([APP / 'AIBotBridge.exe', '--exit'])
                wait_script = work / 'wait-exit.ps1'
                wait_script.write_text(r'''param($Root,$Helper)
$ErrorActionPreference='Stop'
. $Helper
Wait-PayloadRelease @(Get-ChildItem -LiteralPath $Root -File | ForEach-Object {$_.FullName})
''')
                run(['powershell', '-NoProfile', '-File', wait_script, APP, ROOT / 'windows-app/installer/payload_transaction.ps1'])
            finally:
                if (APP/'AIBotBridge.dll').exists() and digest(APP/'AIBotBridge.dll')==digest(real_stage/'AIBotBridge.dll'):
                    subprocess.run([str(APP/'AIBotBridge.exe'),'--exit'],timeout=30,check=False)
                run(['powershell', '-NoProfile', '-File', task_script, 'remove'])
            print(json.dumps({'result': 'INSTALLER_NATIVE_ENTRY_OK', 'checks': checks, 'productionSetup': True, 'productionTransaction': True, 'child': 'synthetic status fixture followed by real native product integrity, task and tray checks; no device I/O or dependency installers', 'compilerSHA256': TOOL_SHA}))
        finally:
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, WEBVIEW, 0, winreg.KEY_ALL_ACCESS | winreg.KEY_WOW64_32KEY) as key:
                if saved_webview:
                    winreg.SetValueEx(key, 'pv', 0, saved_webview[1], saved_webview[0])
                else:
                    winreg.DeleteValue(key, 'pv')
            # Keep CI evidence before runner disposal. Do not uninstall: user
            # data is part of the fixture and must never enter an uninstall flow.
            evidence = Path(os.environ['RUNNER_TEMP']) / 'installer-upgrade'
            evidence.mkdir(exist_ok=True)
            import shutil
            for log in work.glob('*.log'):
                shutil.copyfile(log, evidence / log.name)
            tray_diag = Path(os.environ['LOCALAPPDATA']) / 'AI-bot/diagnostics/tab5.log'
            if tray_diag.exists():
                entries = [line for line in tray_diag.read_text(encoding='utf-8-sig', errors='replace').splitlines()
                           if 'INSTALLER_TRAY_TIMING ' in line]
                (evidence / 'tray-startup-timing.log').write_text('\n'.join(entries) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()
