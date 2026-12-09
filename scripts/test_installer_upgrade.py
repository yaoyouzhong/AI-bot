"""Exercise the production compiled setup on a disposable Windows CI host.

The child executable is an explicit fixture: these checks prove Inno + transaction
behavior and child exit propagation, not native tray readiness or real legacy binaries.
Never run on a user's workstation. No dependency installers, tasks or devices run.
"""
import hashlib
import json
import os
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
            run(['powershell', '-NoProfile', '-File', ROOT / 'windows-app/installer/prepare_machine_directory.ps1'])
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
                assert completed.returncode == expected, (label, completed.returncode, log.read_text(encoding='utf-8-sig', errors='replace')[-12000:])
                checks.append(label)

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
                assert all(digest(APP / name) == sha for name, sha in baseline.items())
            finally:
                # Terminate only this fixture's own test process, never a holder
                # discovered by the product. Production code has no kill path.
                lock.terminate()
                lock.wait(timeout=15)

            result.write_text('17')
            install('registration-start-child-failure', 17)
            assert all(digest(APP / name) == sha for name, sha in baseline.items())
            assert not list(APP.glob('unins*.exe')), 'New uninstall metadata survived rollback'
            assert not list(APP.glob('.install-*/plan.json'))
            checks.append('old-bytes-inventory-and-user-data-restored')
            result.write_text('0')
            install('successful-overlay', 0)
            assert not (APP / 'runtimes/unix/lib/net8.0/retired.dll').exists()
            assert all(digest(APP / name) == digest(stage / name) for name in ['AIBotBridge.exe', 'AIBotBridge.dll', 'FILES.sha256'])
            assert digest(user_file) == baseline['user/config.json'] and digest(gallery) == baseline['user/gallery/image.jpg'] and digest(unknown) == baseline['unknown.txt']
            checks.append('obsolete-only-cleanup-and-user-data-preserved')
            print(json.dumps({'result': 'INSTALLER_NATIVE_ENTRY_OK', 'checks': checks, 'productionSetup': True, 'productionTransaction': True, 'child': 'explicit exit-code fixture; no real registration, tray, devices or dependency installers', 'compilerSHA256': TOOL_SHA}))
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


if __name__ == '__main__':
    main()
