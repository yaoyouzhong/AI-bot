"""Packaging boundaries: reject corrupt/incomplete sets and stale release notes."""
import hashlib
import os
import shutil
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import zipfile

from prepare_release_assets import prepare, ROOT
from test_component_versions import ComponentVersionTests, ComponentPayloadTests


class PackagingTests(unittest.TestCase):
    def test_desktop_source_excludes_historical_firmware_snapshots(self):
        import json
        import zipfile
        from unittest.mock import patch
        import collect_distribution_materials as materials

        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / 'source'
            source.mkdir()
            files = {
                'LICENSE': 'original license',
                'windows-app/Startup.cs': 'desktop source',
                'mac-app/Package.swift': 'Mac source',
                'docs/development/TAB5-CHANGELOG.zh.md': 'bridge build input',
            }
            history = {
                'docs/development/tab5-279-source/src/main.cpp': 'historic unpacked source',
                'docs/development/tab5-318-source/README.md': 'historic readme',
                'docs/development/tab5-318-source/AI-bot-tab5-0.2.318-ui-source.zip': 'historic zip',
                'docs/development/tab5-318-source/AI-bot-tab5-0.2.318-ui-source.zip.sha256': 'historic checksum',
                'docs/development/tab5-318-r4-source/source-overlay.zip': 'historic overlay',
                'docs/development/TAB5-0.2.89-ui-source.zip': 'historic legacy zip',
            }
            for name, value in (files | history).items():
                path = source / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(value.encode())
            (source / 'licenses').mkdir()
            evidence = {'files': {}, 'sourceAssets': {
                name: materials.digest(source / name) for name in [*history, 'LICENSE']}}
            (source / 'licenses/materials.json').write_text(json.dumps(evidence), encoding='utf-8')
            files['licenses/materials.json'] = json.dumps(evidence)
            (source / 'SOURCE_FILES.sha256').write_text(''.join(
                f'{materials.digest(source / name)}  {name}\n' for name in files | history), encoding='utf-8')
            archive = root / 'bridge-source.zip'
            with patch.object(materials, 'ROOT', source):
                materials.verify_evidence()
                materials.archive_source(archive)
            extracted = root / 'extracted'
            with zipfile.ZipFile(archive) as zipped:
                self.assertEqual(set(zipped.namelist()), set(files) | {'SOURCE_FILES.sha256'})
                zipped.extractall(extracted)
            inventory = (extracted / 'SOURCE_FILES.sha256').read_text(encoding='utf-8').splitlines()
            self.assertEqual(len(inventory), len(files))
            for entry in inventory:
                digest, name = entry.split('  ', 1)
                self.assertEqual(materials.digest(extracted / name), digest)
            with patch.object(materials, 'ROOT', extracted):
                materials.verify_evidence()
                (extracted / 'LICENSE').unlink()
                with self.assertRaises(FileNotFoundError):
                    materials.verify_evidence()

    def test_project_publish_notices_are_registered(self):
        from collect_distribution_materials import verify_publish_notices, verify_evidence
        with tempfile.TemporaryDirectory() as temp:
            stage = Path(temp)
            for name in ("pdfpig/LICENSE", "pdfpig/SOURCE.json", "pmo-calendar/NOTICE.md"):
                target = stage / "licenses" / name
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(ROOT / "licenses" / name, target)
            verify_publish_notices(stage, verify_evidence())

    def test_publish_notices_accept_only_reviewed_project_bytes(self):
        from collect_distribution_materials import verify_publish_notices
        with tempfile.TemporaryDirectory() as temp:
            stage = Path(temp)
            notice = stage / "licenses/pdfpig/LICENSE.txt"
            notice.parent.mkdir(parents=True)
            notice.write_bytes(b"reviewed license")
            evidence = {"files": {"pdfpig/LICENSE.txt": hashlib.sha256(notice.read_bytes()).hexdigest()}}
            verify_publish_notices(stage, evidence)
            notice.write_bytes(b"changed license")
            with self.assertRaises(ValueError):
                verify_publish_notices(stage, evidence)
            notice.write_bytes(b"reviewed license")
            (stage / "licenses/unexpected.txt").write_bytes(b"unreviewed")
            with self.assertRaises(ValueError):
                verify_publish_notices(stage, evidence)

    def test_license_manifest_preserves_long_paths_and_detects_changed_bytes(self):
        from collect_distribution_materials import filesystem_path, manifest
        with tempfile.TemporaryDirectory() as temp:
            stage = Path(temp)
            relative = '/'.join(['licenses'] + ['dependency-' + 'x' * 55] * 5 + ['NOTICE.txt'])
            notice = filesystem_path(stage / relative)
            try:
                notice.parent.mkdir(parents=True)
                notice.write_bytes(b'complete upstream license')
                manifest(stage)
                inventory = (stage / 'FILES.sha256').read_text(encoding='ascii').splitlines()
                expected = hashlib.sha256(notice.read_bytes()).hexdigest()
                self.assertEqual(inventory, [f'{expected}  {relative}'])
                notice.write_bytes(b'changed upstream license')
                self.assertNotEqual(expected, hashlib.sha256(notice.read_bytes()).hexdigest())
            finally:
                shutil.rmtree(filesystem_path(stage / 'licenses'))

    def test_windows_stage_excludes_profile_even_with_valid_inventory(self):
        from collect_distribution_materials import manifest, verify_windows_stage
        with tempfile.TemporaryDirectory() as temp:
            stage = Path(temp)
            (stage / "EDITION.json").write_text("{}")
            manifest(stage)
            self.assertEqual(verify_windows_stage(stage), 1)
            for name in ("Settings.json", "devices.json.bak", "pairing.dat", "tab5-pairing.dat",
                         "codex-quota-history.jsonl"):
                with self.subTest(name=name):
                    (stage / name).write_text("fixture")
                    manifest(stage)
                    with self.assertRaisesRegex(ValueError, "User profile"):
                        verify_windows_stage(stage)
                    (stage / name).unlink()

    def test_extracted_package_manifest_requires_every_exact_file(self):
        from collect_distribution_materials import manifest, verify_manifest
        with tempfile.TemporaryDirectory() as temp:
            stage = Path(temp)
            payload = stage / "AIBotBridge.dll"
            payload.write_bytes(b"candidate bytes")
            manifest(stage)
            self.assertEqual(verify_manifest(stage), 1)
            for case in ("extra", "missing", "changed", "duplicate"):
                with self.subTest(case=case):
                    payload.write_bytes(b"candidate bytes")
                    manifest(stage)
                    extra = stage / "unexpected.dll"
                    if case == "extra": extra.write_bytes(b"extra")
                    if case == "missing": payload.unlink()
                    if case == "changed": payload.write_bytes(b"corrupt")
                    if case == "duplicate":
                        inventory = stage / "FILES.sha256"
                        inventory.write_text(inventory.read_text()*2)
                    with self.assertRaises(ValueError):
                        verify_manifest(stage)
                    extra.unlink(missing_ok=True)

    def test_standard_source_excludes_in_progress_artwork_text(self):
        import xml.etree.ElementTree as ET
        project = ET.parse(ROOT / 'windows-app/AIBotBridge/AIBotBridge.csproj')
        guides = [item for item in project.findall('.//EmbeddedResource')
                  if item.get('LogicalName') == 'AIBotBridge.ArtGuides']
        self.assertEqual(len(guides), 1)
        self.assertEqual(guides[0].get('Condition'), "'$(LocalArt)' == 'true'")
        verifier = (ROOT / 'scripts/verify_release_local.ps1').read_text(encoding='utf-8')
        self.assertIn("$_ -notlike 'docs/art-guides/*'", verifier)

    @unittest.skipUnless(os.name == 'nt', 'Windows PowerShell and file locking required')
    def test_windows_release_scratch_lifecycle(self):
        artifacts = ROOT / 'artifacts'
        artifacts.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='release-scratch-test-', dir=artifacts) as directory:
            fixture = Path(directory)
            probe = fixture / 'verify.ps1'
            probe.write_text(r'''param([string]$Helper, [string]$FixtureRoot)
$ErrorActionPreference = 'Stop'
. $Helper

$kept = Join-Path $FixtureRoot 'artifacts/accepted'
New-Item -ItemType Directory -Path $kept -Force | Out-Null
Set-Content (Join-Path $kept 'installer.zip') 'preserved package'
Set-Content (Join-Path $kept 'acceptance.json') 'preserved acceptance'
$before = @(Get-Content -LiteralPath (Join-Path $kept 'installer.zip'), (Join-Path $kept 'acceptance.json') -Raw)

$active = New-ReleaseScratch $FixtureRoot
$abandoned = New-ReleaseScratch $FixtureRoot
$unowned = Join-Path (Split-Path $abandoned.Path) 'w-aaaaaaaaaaaa'
New-Item -ItemType Directory -Path $unowned | Out-Null
New-Item -ItemType Directory -Path (Join-Path $abandoned.Path 'unpacked') | Out-Null
Set-Content (Join-Path $abandoned.Path 'unpacked/fixture.txt') 'interrupted task'
$longPath = '\\?\' + $abandoned.Path + '\' + (('deep-' + ('x' * 55) + '\') * 4)
[IO.Directory]::CreateDirectory($longPath) | Out-Null
[IO.File]::WriteAllText(($longPath + 'test.log'), 'long path left by self-test')
[IO.File]::SetAttributes(($longPath + 'test.log'), [IO.FileAttributes]::ReadOnly)
$abandonedLease = $abandoned.Lease.Name
$abandoned.Lease.Dispose()

$next = New-ReleaseScratch $FixtureRoot
if (!(Test-Path -LiteralPath $active.Path) -or !(Test-Path -LiteralPath $unowned) -or
    (Test-Path -LiteralPath $abandoned.Path) -or (Test-Path -LiteralPath $abandonedLease)) {
    throw 'Retry did not preserve the active and unrelated directories or remove the abandoned task'
}
$nextLease = $next.Lease.Name
try {
    Set-Content (Join-Path $next.Path 'build.txt') 'failed task'
    throw 'fixture build failure'
} catch {
    if ($_.Exception.Message -ne 'fixture build failure') { throw }
} finally {
    Clear-ReleaseScratch $next.Lease
}
if ((Test-Path -LiteralPath $next.Path) -or (Test-Path -LiteralPath $nextLease)) {
    throw 'Failed build left its scratch directory or lease'
}

$activeLease = $active.Lease.Name
$lockedFile = [IO.File]::Open((Join-Path $active.Path 'locked.txt'), 'CreateNew', 'ReadWrite', 'None')
$cleanupFailed = $false
try {
    Clear-ReleaseScratch $active.Lease
} catch {
    $cleanupFailed = $true
} finally {
    $lockedFile.Dispose()
}
if (!$cleanupFailed -or !(Test-Path -LiteralPath $active.Path) -or !(Test-Path -LiteralPath $activeLease)) {
    throw 'A blocked cleanup did not retain its lease for retry'
}
$retry = New-ReleaseScratch $FixtureRoot
$retryLease = $retry.Lease.Name
Clear-ReleaseScratch $retry.Lease
if ((Test-Path -LiteralPath $active.Path) -or (Test-Path -LiteralPath $activeLease) -or
    (Test-Path -LiteralPath $retry.Path) -or (Test-Path -LiteralPath $retryLease)) {
    throw 'Task cleanup did not complete after the lock was released'
}
$after = @(Get-Content -LiteralPath (Join-Path $kept 'installer.zip'), (Join-Path $kept 'acceptance.json') -Raw)
if (Compare-Object $before $after) { throw 'Cleanup changed the accepted package or evidence' }
''', encoding='ascii')
            result = subprocess.run(
                ['powershell', '-NoProfile', '-File', str(probe),
                 str(ROOT / 'scripts/release_scratch.ps1'), str(fixture)],
                capture_output=True, text=True, timeout=45,
            )
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn('RELEASE_SCRATCH_CLEAN_OK', result.stdout)

    @unittest.skipUnless(os.name == 'nt', 'Windows Job Objects required')
    def test_windows_release_scratch_preserves_running_descendant_after_interruption(self):
        import signal
        import time

        artifacts = ROOT / 'artifacts'
        artifacts.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='release-scratch-worker-', dir=artifacts) as directory:
            fixture = Path(directory)
            helper = ROOT / 'scripts/release_scratch.ps1'
            shell = ['powershell', '-NoProfile', '-NonInteractive']
            supervisor = fixture / 'supervisor.ps1'
            supervisor.write_text(r'''param([string]$Fixture, [string]$Helper, [string]$ScratchDirectory, [switch]$ScratchWorker)
$ErrorActionPreference = 'Stop'
. $Helper
if (!$ScratchWorker) {
    Invoke-ReleaseScratchTask $Fixture $PSCommandPath @('-Fixture', $Fixture, '-Helper', $Helper) 'WORKER_OK'
    return
}
Enter-ReleaseScratchWorker $ScratchDirectory
Set-Content -LiteralPath (Join-Path $ScratchDirectory 'input') 'checked input'
Set-Content -LiteralPath (Join-Path $Fixture 'task-path') $ScratchDirectory
Set-Content -LiteralPath (Join-Path $Fixture 'worker-pid') $PID
& powershell -NoProfile -NonInteractive -File (Join-Path $Fixture 'consumer.ps1') $Fixture $ScratchDirectory
Write-Output 'WORKER_OK fixture'
''', encoding='ascii')
            (fixture / 'consumer.ps1').write_text(r'''param([string]$Fixture, [string]$ScratchDirectory)
$ErrorActionPreference = 'Stop'
Set-Content -LiteralPath (Join-Path $Fixture 'consumer-pid') $PID
$deadline = [DateTime]::UtcNow.AddSeconds(45)
while (!(Test-Path -LiteralPath (Join-Path $Fixture 'resume')) -and [DateTime]::UtcNow -lt $deadline) {
    Start-Sleep -Milliseconds 50
}
$received = Get-Content -LiteralPath (Join-Path $ScratchDirectory 'input')
Set-Content -LiteralPath (Join-Path $Fixture 'result') $received
''', encoding='ascii')
            retry = fixture / 'retry.ps1'
            retry.write_text(r'''param([string]$Fixture, [string]$Helper)
$ErrorActionPreference = 'Stop'
. $Helper
$next = New-ReleaseScratch $Fixture
Clear-ReleaseScratch $next.Lease
''', encoding='ascii')

            def wait_for_text(name):
                path = fixture / name
                deadline = time.monotonic() + 15
                while time.monotonic() < deadline:
                    try:
                        value = path.read_text(encoding='ascii').strip()
                        if value:
                            return value
                    except (FileNotFoundError, PermissionError):
                        pass
                    time.sleep(0.05)
                self.fail(f'Timed out waiting for {name}')

            def run_retry():
                return subprocess.run([*shell, '-File', str(retry), str(fixture), str(helper)],
                                      check=True, capture_output=True, text=True, timeout=15)

            with subprocess.Popen([*shell, '-File', str(supervisor), '-Fixture', str(fixture), '-Helper', str(helper)],
                                  stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as process:
                try:
                    consumer = int(wait_for_text('consumer-pid'))
                    worker = int(wait_for_text('worker-pid'))
                    task = Path(wait_for_text('task-path'))
                    lease = task.with_suffix('.lease')
                    process.kill()
                    process.wait(timeout=10)
                    os.kill(worker, signal.SIGTERM)
                    first_retry = run_retry()
                    self.assertIn('worker group is still active', first_retry.stdout)
                    self.assertTrue(lease.is_file())
                    self.assertEqual((task / 'input').read_text().strip(), 'checked input')
                    (fixture / 'resume').touch()
                    self.assertEqual(wait_for_text('result'), 'checked input')
                    subprocess.run([*shell, '-Command',
                                    f'$p = Get-Process -Id {consumer} -ErrorAction SilentlyContinue; '
                                    'if ($p) { $p | Wait-Process -Timeout 10 -ErrorAction Stop }; exit 0'],
                                   check=True, timeout=15)
                    run_retry()
                    self.assertFalse(task.exists())
                    self.assertFalse(lease.exists())
                finally:
                    (fixture / 'resume').touch()
                    if process.poll() is None:
                        process.kill()
                        process.wait(timeout=10)

    @unittest.skipUnless(os.name == 'nt', 'Windows directory identity required')
    def test_windows_release_scratch_preserves_replaced_directory(self):
        artifacts = ROOT / 'artifacts'
        artifacts.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='release-scratch-identity-', dir=artifacts) as directory:
            fixture = Path(directory)
            probe = fixture / 'verify.ps1'
            probe.write_text(r'''param([string]$Fixture, [string]$Helper)
$ErrorActionPreference = 'Stop'
. $Helper
$old = New-ReleaseScratch $Fixture
$lease = $old.Lease.Name
$old.Lease.Dispose()
$original = Join-Path $Fixture 'original'
if ((Split-Path $old.Path) -ne (Join-Path $Fixture 'artifacts\scratch')) { throw 'Unexpected fixture path' }
[IO.Directory]::Move($old.Path, $original)
[IO.Directory]::CreateDirectory($old.Path) | Out-Null
$replacement = Join-Path $old.Path 'keep.txt'
Set-Content -LiteralPath $replacement 'unrelated directory'
$next = New-ReleaseScratch $Fixture
Clear-ReleaseScratch $next.Lease
if (!(Test-Path -LiteralPath $lease) -or !(Test-Path -LiteralPath $original) -or
    (Get-Content -LiteralPath $replacement) -ne 'unrelated directory') {
    throw 'Cleanup removed a directory that no longer matches its lease'
}
''', encoding='ascii')
            result = subprocess.run(
                ['powershell', '-NoProfile', '-NonInteractive', '-File', str(probe), str(fixture),
                 str(ROOT / 'scripts/release_scratch.ps1')],
                capture_output=True, text=True, timeout=20,
            )
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn('directory identity changed', result.stdout)

    @unittest.skipUnless(sys.platform in ('darwin', 'linux'), 'POSIX shell and file locking required')
    def test_macos_release_scratch_lifecycle(self):
        import fcntl
        from macos_release_scratch import lease_claim, scratch_root

        with tempfile.TemporaryDirectory() as directory:
            repo = Path(directory).resolve()
            root = scratch_root(repo)
            output = repo / 'candidate'
            accepted = repo / 'accepted.zip'
            accepted.write_bytes(b'kept release')
            evidence = repo / 'acceptance.json'
            evidence.write_bytes(b'kept evidence')
            fixture = repo / 'task.sh'
            fixture.write_text(
                'set -eu\n'
                'test "$1" = --scratch-task\n'
                'mkdir -p "$2/swift" "$2/unpacked"\n'
                'printf package > "$2/unpacked/sample"\n'
                'if [ "$FAIL_TASK" = 1 ]; then exit 17; fi\n'
                'mkdir "$3"; cp "$2/unpacked/sample" "$3/"\n',
                encoding='ascii',
            )
            command = [sys.executable, str(ROOT / 'scripts/macos_release_scratch.py'),
                       str(repo), str(fixture), str(output)]
            active = root / 'mac-aaaaaaaaaaaa'
            active.mkdir()
            unowned = root / 'mac-bbbbbbbbbbbb'
            unowned.mkdir()
            abandoned = root / 'mac-cccccccccccc'
            abandoned.mkdir()
            (abandoned / 'external.zip').symlink_to(accepted)
            abandoned.with_suffix('.lease').write_bytes(lease_claim(abandoned.lstat()))
            impostor = root / 'mac-dddddddddddd'
            impostor.mkdir()
            impostor_lease = impostor.with_suffix('.lease')
            impostor_lease.write_bytes(lease_claim(unowned.lstat()))
            protected = root / 'mac-eeeeeeeeeeee'
            protected.symlink_to(repo, target_is_directory=True)
            protected_lease = protected.with_suffix('.lease')
            protected_lease.write_bytes(lease_claim(protected.lstat()))
            alias = repo / 'alias'
            alias.symlink_to(root, target_is_directory=True)
            rejected = subprocess.run([*command[:-1], str(alias / 'output')], capture_output=True, text=True, timeout=10)
            self.assertNotEqual(rejected.returncode, 0)
            self.assertIn('Release output must be outside scratch', rejected.stderr)
            self.assertFalse((root / 'output').exists())

            with active.with_suffix('.lease').open('wb') as lease:
                fcntl.flock(lease, fcntl.LOCK_EX)
                lease.write(lease_claim(active.lstat()))
                lease.flush()
                for fail, expected_exit in ((True, 17), (False, 0)):
                    result = subprocess.run(
                        command, env={**os.environ, 'FAIL_TASK': str(int(fail))},
                        capture_output=True, text=True, timeout=10,
                    )
                    self.assertEqual(result.returncode, expected_exit, result.stderr)
                    self.assertIn('MAC_RELEASE_SCRATCH_CLEAN_OK', result.stdout)
                    self.assertEqual(set(root.iterdir()), {
                        unowned, active, active.with_suffix('.lease'),
                        impostor, impostor_lease, protected, protected_lease,
                    })
                    self.assertEqual(output.exists(), not fail)
            self.assertEqual((output / 'sample').read_bytes(), b'package')
            self.assertEqual(accepted.read_bytes(), b'kept release')
            self.assertEqual(evidence.read_bytes(), b'kept evidence')

    @unittest.skipUnless(sys.platform in ('darwin', 'linux'), 'POSIX shell and file locking required')
    def test_macos_release_scratch_recovers_after_supervisor_interruption(self):
        import time
        from macos_release_scratch import scratch_root

        def wait_until(check):
            deadline = time.monotonic() + 10
            while time.monotonic() < deadline:
                if check():
                    return
                time.sleep(0.02)
            self.fail('Timed out waiting for the interrupted task fixture')

        with tempfile.TemporaryDirectory() as directory:
            repo = Path(directory).resolve()
            root = scratch_root(repo)
            ready, release, done = (repo / name for name in ('ready', 'release', 'done'))
            slow = repo / 'slow.sh'
            slow.write_text(
                'set -eu\n'
                'echo "$2" > "$3/ready"\n'
                'until [ -f "$3/release" ]; do sleep 0.02; done\n'
                'touch "$3/done"\n',
                encoding='ascii',
            )
            fast = repo / 'fast.sh'
            fast.write_text('exit 0\n', encoding='ascii')
            runner = [sys.executable, str(ROOT / 'scripts/macos_release_scratch.py'), str(repo)]
            process = subprocess.Popen([*runner, str(slow), str(repo)], stdout=subprocess.DEVNULL)
            try:
                wait_until(lambda: ready.exists() and ready.stat().st_size > 0)
                interrupted = Path(ready.read_text().strip())
                self.assertEqual(interrupted.parent, root)
                lease = interrupted.with_suffix('.lease')
                process.kill()
                process.wait(timeout=10)
                subprocess.run([*runner, str(fast), str(repo)], check=True, capture_output=True, timeout=10)
                self.assertEqual(set(root.iterdir()), {interrupted, lease})
            finally:
                release.touch()
                process.wait(timeout=10)
                wait_until(done.exists)
            # The final child may still be exiting just after creating done.
            def recovered():
                subprocess.run([*runner, str(fast), str(repo)], check=True, capture_output=True, timeout=10)
                return not any(root.iterdir())
            wait_until(recovered)

    def seed(self, directory):
        for name in ("AIBotBridge-0.1.0-setup-win-x64.exe",
                     "AIBotBridge-0.1.0-local-candidate-win-x64.zip",
                     "AIBotBridge-0.1.0-local-candidate-macos-arm64.zip",
                     "AI-bot-0.1.0-source.zip", "AI-bot-0.1.0-firmware-materials.zip"):
            data = name.encode()
            if name.endswith("-macos-arm64.zip"):
                with zipfile.ZipFile(directory / name, "w") as archive:
                    archive.writestr("MAC_SIGNING.json", '{"mode":"certificate","notarized":false}')
                data = (directory / name).read_bytes()
            else:
                (directory / name).write_bytes(data)
            (directory / (name + ".sha256")).write_text(
                f"{hashlib.sha256(data).hexdigest()}  {name}\n", encoding="ascii")

    def test_complete_set_and_manifest(self):
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp)
            self.seed(directory)
            prepare(directory, "0.1.0", "a" * 40)
            for line in (directory / "SHA256SUMS.txt").read_text().splitlines():
                expected, name = line.split("  ", 1)
                self.assertEqual(expected, hashlib.sha256((directory / name).read_bytes()).hexdigest())
            self.assertIn('"sourceCommit": "' + "a" * 40, (directory / "BUILD.json").read_text())

    def test_missing_extra_and_corrupt_fail_without_metadata(self):
        for mutation in ("missing", "extra", "corrupt"):
            with self.subTest(mutation=mutation), tempfile.TemporaryDirectory() as temp:
                directory = Path(temp)
                self.seed(directory)
                archive = directory / "AI-bot-0.1.0-source.zip"
                if mutation == "missing":
                    archive.unlink()
                elif mutation == "extra":
                    (directory / "private.txt").write_text("unexpected")
                else:
                    archive.write_bytes(b"corrupted")
                with self.assertRaises(ValueError):
                    prepare(directory, "0.1.0", "a" * 40)
                self.assertFalse((directory / "BUILD.json").exists())

    def test_pending_notes_block_tag_but_finalized_notes_work(self):
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp)
            for name, heading in (("CHANGELOG.md", "Unreleased"), ("CHANGELOG.zh.md", "未发布")):
                (directory / name).write_text(f"## {heading}\n\n- Pending change\n\n## 0.1.0 - 2026-09-10\n\n- Released change\n", encoding="utf-8")
            command = [sys.executable, str(ROOT / "scripts/extract_release_notes.py"),
                       "v0.1.0", "notes.md", "--require-final"]
            result = subprocess.run(command, cwd=directory, capture_output=True)
            self.assertNotEqual(result.returncode, 0)
            self.assertFalse((directory / "notes.md").exists())
            for name in ("CHANGELOG.md", "CHANGELOG.zh.md"):
                path = directory / name
                path.write_text(path.read_text(encoding="utf-8").replace("- Pending change", ""), encoding="utf-8")
            result = subprocess.run(command, cwd=directory, capture_output=True)
            self.assertEqual(result.returncode, 0, result.stderr)
            notes = (directory / "notes.md").read_text(encoding="utf-8")
            self.assertIn("Released change", notes)
            self.assertIn("/blob/main/DOWNLOADS.md", notes)
            self.assertIn("/blob/main/DOWNLOADS.en.md", notes)
            self.assertNotIn("| SHA-256 |", notes)

    def test_installer_missing_or_tampered_blocks_release(self):
        for mutation in ('missing', 'tampered'):
            with self.subTest(mutation=mutation), tempfile.TemporaryDirectory() as temp:
                directory = Path(temp)
                self.seed(directory)
                installer = directory / 'AIBotBridge-0.1.0-setup-win-x64.exe'
                if mutation == 'missing':
                    installer.unlink()
                else:
                    installer.write_bytes(b'changed installer')
                with self.assertRaises(ValueError):
                    prepare(directory, '0.1.0', 'a' * 40)
                self.assertFalse((directory / 'BUILD.json').exists())


    def test_windows_only_keeps_default_complete_set_and_rejects_extra_mac(self):
        import json
        from prepare_release_assets import user_payload
        for include_mac in (False, True):
            with self.subTest(include_mac=include_mac), tempfile.TemporaryDirectory() as temp:
                directory = Path(temp) / "assets"
                directory.mkdir()
                self.seed(directory)
                for name in ("AI-bot-0.1.0-firmware-materials.zip",):
                    (directory / name).unlink()
                    (directory / (name + ".sha256")).unlink()
                mac = "AIBotBridge-0.1.0-local-candidate-macos-arm64.zip"
                if not include_mac:
                    (directory / mac).unlink()
                    (directory / (mac + ".sha256")).unlink()
                    with self.assertRaises(ValueError):
                        prepare(directory, "0.1.0", "a" * 40, component="bridge")
                    prepare(directory, "0.1.0", "a" * 40, component="bridge", desktop_platform="windows")
                    self.assertEqual(json.loads((directory / "BUILD.json").read_text())["macOS"], "not included")
                    public = Path(temp) / "public"
                    user_payload(directory, public, "bridge")
                    installer = "AI-bot-bridge-v0.1.0-windows-x64-setup.exe"
                    self.assertEqual({path.name for path in public.iterdir()}, {installer, "SHA256SUMS.txt"})
                    self.assertEqual((public / installer).read_bytes(),
                                     (directory / "AIBotBridge-0.1.0-setup-win-x64.exe").read_bytes())
                else:
                    with self.assertRaises(ValueError):
                        prepare(directory, "0.1.0", "a" * 40, component="bridge", desktop_platform="windows")

    def test_macos_only_requires_mac_and_source_and_rejects_windows(self):
        import json
        from prepare_release_assets import user_payload
        for include_windows in (False, True):
            with self.subTest(include_windows=include_windows), tempfile.TemporaryDirectory() as temp:
                directory = Path(temp) / "assets"
                directory.mkdir()
                self.seed(directory)
                for name in ("AI-bot-0.1.0-firmware-materials.zip", "AIBotBridge-0.1.0-local-candidate-win-x64.zip"):
                    (directory / name).unlink()
                    (directory / (name + ".sha256")).unlink()
                windows = "AIBotBridge-0.1.0-setup-win-x64.exe"
                if include_windows:
                    with self.assertRaises(ValueError):
                        prepare(directory, "0.1.0", "a" * 40, component="bridge", desktop_platform="macos")
                else:
                    (directory / windows).unlink()
                    (directory / (windows + ".sha256")).unlink()
                    prepare(directory, "0.1.0", "a" * 40, component="bridge", desktop_platform="macos")
                    self.assertIn("certificate signed; not notarized", json.loads((directory / "BUILD.json").read_text())["macOS"])
                    public = Path(temp) / "public"
                    user_payload(directory, public, "bridge")
                    self.assertTrue((public / "AI-bot-bridge-v0.1.0-macos-arm64.zip").exists())
                    self.assertFalse(any("windows" in path.name for path in public.iterdir()))


if __name__ == "__main__":
    unittest.main()
