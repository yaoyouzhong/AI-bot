import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import native_release_preflight as p
from github_cli import release_view_identity
import release_closeout


class NativeReleasePreflightTests(unittest.TestCase):
    @unittest.skipUnless(sys.platform == "win32", "Windows PowerShell packaging")
    def test_windows_publish_preserves_ordinary_tray_policy(self):
        script = r"""
$ErrorActionPreference = 'Stop'
. "$env:BRIDGE_SCRIPTS\windows_bridge_publish.ps1"
function dotnet {
    if ($args[0] -ne 'publish' -or $env:DefineConstants -ne 'AIBOT_USER_TRAY_TRIAL;AIBOT_REVIEWED_PROMPT_TRIAL') {
        throw 'Wrong release build policy'
    }
    $global:LASTEXITCODE = 0
}
$env:DefineConstants = 'LOCAL_ONLY'
foreach ($value in $null, '0', '1') {
    if ($value) { Set-Content ordinary-tray.required $value }
    $accepted = $false
    try {
        Publish-WindowsBridge $PWD.Path $PWD.Path
        $accepted = $true
    } catch {
        if ($_.Exception.Message -notlike 'Missing or invalid ordinary-tray.required*') { throw }
    }
    if ($accepted -ne ($value -eq '1')) { throw 'Incorrect tray marker decision' }
    if ($env:DefineConstants -ne 'LOCAL_ONLY') { throw 'Leaked build flags' }
}
"""
        import os
        with tempfile.TemporaryDirectory() as stage:
            subprocess.run(
                ["powershell", "-NoProfile", "-NonInteractive", "-Command", script],
                cwd=stage, check=True,
                env=dict(os.environ, BRIDGE_SCRIPTS=str(Path(__file__).resolve().parent)),
            )

    def test_windows_source_and_extracted_paths_fail_before_build(self):
        self.assertTrue(p.windows_path_budget(r"C:\w42\artifacts\scratch\w-012345678901")["ready"])
        long = r"C:\worktrees" + "\\" + "long-candidate-name-"*7 + r"\artifacts\scratch\w-012345678901"
        self.assertFalse(p.windows_path_budget(long)["ready"])
        with self.assertRaises(ValueError): p.windows_path_budget("relative/path")

    def test_transfer_only_reports_missing_and_preserves_mismatch(self):
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp)
            (root/"same.zip").write_bytes(b"same")
            (root/"bad.zip").write_bytes(b"bad!")
            def row(data): return {"bytes":len(data),"sha256":hashlib.sha256(data).hexdigest()}
            manifest={"same.zip":row(b"same"),"bad.zip":row(b"good"),"missing.zip":row(b"new")}
            results=p.transfer_check(manifest,root)
            self.assertEqual(results["verified"],["same.zip"])
            self.assertEqual(results["mismatch"],["bad.zip"])
            self.assertEqual(results["missing"],["missing.zip"])
            self.assertEqual((root/"bad.zip").read_bytes(),b"bad!")

    def test_machine_diagnostic_reports_extras_without_mutation(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder=Path(tmp);root=folder/"machine";root.mkdir()
            rows=[]
            for name in p.REQUIRED:
                data=name.encode();(root/name).write_bytes(data)
                rows.append(hashlib.sha256(data).hexdigest()+"  "+name)
            # No arbitrary user data directory or automatic deletion.
            (root/"runtimes").mkdir();(root/"runtimes"/"obsolete.dll").write_bytes(b"extra")
            (root/"private").mkdir();(root/"private"/"not-inspected.txt").write_bytes(b"private")
            manifest=folder/"FILES.sha256";manifest.write_text("\n".join(rows)+"\n")
            result=p.machine_diagnostic(root,manifest,p.digest(manifest))
            self.assertEqual(result["extras"],["runtimes/obsolete.dll"])
            self.assertEqual(result["extraRecords"]["runtimes/obsolete.dll"]["sha256"],hashlib.sha256(b"extra").hexdigest())
            self.assertFalse(result["ready"])
            self.assertTrue((root/"runtimes"/"obsolete.dll").is_file())
            with self.assertRaisesRegex(ValueError,"trusted manifest"):
                p.machine_diagnostic(root,manifest,"0"*64)

    def test_old_gh_api_url_release_identity_and_wrong_repo(self):
        def json_call(args):
            self.assertEqual(args[-1],"apiUrl,tagName,isDraft")
            return {"apiUrl":"https://api.github.com/repos/o/r/releases/42","tagName":"v1","isDraft":True}
        self.assertEqual(release_view_identity("o/r","v1",json_call=json_call)["databaseId"],42)
        with self.assertRaises(ValueError):
            release_view_identity("other/r","v1",json_call=json_call)

    def test_closeout_missing_git_identity_fails_before_clone(self):
        calls=[]
        def git(root,*args):
            calls.append(args)
            if args==("remote","get-url","origin"):return "https://github.com/o/r"
            if args==("config","--get","user.email"):raise subprocess.CalledProcessError(1,args)
            if args==("config","--get","user.name"):return "real author"
            self.fail(args)
        from types import SimpleNamespace
        with patch.object(release_closeout,"git",side_effect=git),patch.object(release_closeout,"find_pr",return_value=None),patch.object(release_closeout,"run_cli",return_value=SimpleNamespace(stdout=b'{"tagName":"v1.0.51","isDraft":false,"isPrerelease":false}')):
            with self.assertRaisesRegex(ValueError,"commit identity"):
                release_closeout.closeout_pr(Path("."),"o/r","v1.0.51")
        self.assertFalse(any(args[0]=="clone" for args in calls))

    def test_metadata_only_does_not_claim_new_binary_acceptance(self):
        self.assertTrue(p.metadata_scope(["VERSION","docs/INSTALL.zh.md"])["metadataOnly"])
        self.assertFalse(p.metadata_scope(["VERSION","scripts/package_windows_local.ps1"])["metadataOnly"])
        self.assertFalse(p.metadata_scope(["windows-app/AIBotBridge/Program.cs"])["metadataOnly"])
        for path in ("docs/art-guides/catalog.zh.json", "docs/development/TAB5-CHANGELOG.zh.md",
                     "docs/assets/screens/tab5.png", "docs/MAC_PACKAGE.md", "docs/NEW-UNKNOWN.md"):
            with self.subTest(path=path):
                result=p.metadata_scope([path])
                self.assertFalse(result["metadataOnly"])
                self.assertEqual(result["requiresFreshSourceReview"],[path])
                self.assertFalse(result["productSourcePathsUnchanged"])
        file="windows-app/AIBotBridge/AIBotBridge.csproj"
        self.assertTrue(p.version_only(file,b"<Version>0.6.41</Version>",b"<Version>0.6.42</Version>"))
        self.assertFalse(p.version_only(file,b"<Version>0.6.41</Version>",b"<Version>0.6.42</Version><Unsafe>true</Unsafe>"))
        self.assertTrue(p.metadata_scope([file,"scripts/tool.py"],[file])["productSourcePathsUnchanged"])

    def test_publisher_identity_never_claims_upload_permission(self):
        from types import SimpleNamespace
        def run(args, **kwargs):
            data = {"login": "fixture"} if args == ["api", "user"] else {
                "full_name":"o/r", "permissions":{"push":True}}
            return SimpleNamespace(stdout=json.dumps(data))
        with patch("github_cli.run_cli",side_effect=run) as cli:
            result=p.publisher_probe("o/r")
            self.assertTrue(result["metadataPermissionConfirmed"])
            self.assertFalse(result["uploadPermissionConfirmed"])
            self.assertEqual(cli.call_count,2)
        with patch("github_cli.run_cli",side_effect=subprocess.CalledProcessError(1,["gh"])):
            with self.assertRaisesRegex(ValueError,"normal authorized sign-in"):
                p.publisher_probe("o/r")

    def test_selected_publisher_mismatch_stops_before_promotion(self):
        import product_promotion as promotion
        platform={"win32":"windows","darwin":"macos"}.get(sys.platform,"cloud")
        data={"repository":"o/r","publisher":{"platform":platform,"account":"selected"}}
        with patch.object(promotion,"release_entries",return_value=(data,[])),patch.object(promotion,"promote_product") as promote,patch.object(p,"publisher_probe",return_value={"publisherAccount":"wrong"}):
            with self.assertRaisesRegex(ValueError,"selected authenticated publisher"):
                promotion.promote_product_set(Path("plan.json"),execute=True)
            promote.assert_not_called()
            # Local plan preview is independent of network/authorization.
            promotion.promote_product_set(Path("plan.json"))
            promote.assert_called_once()

    def test_fixed_signing_locked_keychain_stops_without_identity_query(self):
        with patch.object(p.sys,"platform","darwin"),patch.object(p,"macos_keychain_status",return_value=None),patch.object(p.subprocess,"run") as command:
            result=p.macos_signing_probe("a"*40)
            self.assertFalse(result["ready"])
            self.assertFalse(result["actualSigningVerified"])
            command.assert_not_called()

    def test_fixed_signing_status_does_not_claim_actual_signing(self):
        from types import SimpleNamespace
        with patch.object(p.sys,"platform","darwin"),patch.object(p,"macos_keychain_status",return_value="/fixture/login"),patch.object(p.subprocess,"run",return_value=SimpleNamespace(stdout='  1) '+ "A"*40 +' "Fixture"')) as command:
            result=p.macos_signing_probe("a"*40)
            self.assertTrue(result["ready"])
            self.assertFalse(result["actualSigningVerified"])
            self.assertFalse(p.macos_signing_probe("b"*40)["ready"])
            self.assertEqual(command.call_args.args[0],["/usr/bin/security","find-identity","-v","-p","codesigning","/fixture/login"])

    def test_fixed_local_untrusted_identity_needs_exact_explicit_public_pin(self):
        from types import SimpleNamespace
        fingerprint = "a" * 40
        local_sha = "b" * 64
        valid = SimpleNamespace(stdout="     0 valid identities found")
        untrusted = SimpleNamespace(stdout=f'  1) {fingerprint.upper()} "Fixture" (CSSMERR_TP_NOT_TRUSTED)')
        with patch.object(p.sys, "platform", "darwin"), patch.object(
            p, "macos_keychain_status", return_value="/fixture/release"
        ), patch.object(p, "macos_pinned_local_certificate", return_value=True) as cert, patch.object(
            p.subprocess, "run", side_effect=[valid, valid, untrusted]
        ) as command:
            self.assertFalse(p.macos_signing_probe(fingerprint)["ready"])
            result = p.macos_signing_probe(fingerprint, local_certificate_sha256=local_sha)
            self.assertTrue(result["ready"])
            self.assertEqual(result["systemTrustStatus"], "not-trusted")
            self.assertFalse(result["actualSigningVerified"])
            cert.assert_called_once_with("/fixture/release", fingerprint, local_sha)
            self.assertEqual(command.call_count, 3)

        for status, cert_matches in (("CSSMERR_TP_CERT_EXPIRED", True),
                                     ("CSSMERR_TP_NOT_TRUSTED", False)):
            with self.subTest(status=status, cert_matches=cert_matches), patch.object(
                p.sys, "platform", "darwin"
            ), patch.object(p, "macos_keychain_status", return_value="/fixture/release"), patch.object(
                p, "macos_pinned_local_certificate", return_value=cert_matches
            ), patch.object(p.subprocess, "run", side_effect=[
                valid, SimpleNamespace(stdout=f'  1) {fingerprint.upper()} "Fixture" ({status})')
            ]):
                self.assertFalse(p.macos_signing_probe(fingerprint, local_certificate_sha256=local_sha)["ready"])

    def test_fixed_local_identity_rejects_ambiguous_or_additional_status(self):
        from types import SimpleNamespace
        fingerprint, local_sha = "a" * 40, "b" * 64
        valid = SimpleNamespace(stdout="0 valid identities found")
        row = f'  1) {fingerprint.upper()} "Fixture" (CSSMERR_TP_NOT_TRUSTED)'
        for lines in (row + " (unknown additional status)", row + " (CSSMERR_TP_CERT_EXPIRED)",
                      row + "\n" + row, row.replace("(CSSMERR_TP_NOT_TRUSTED)", '"CSSMERR_TP_NOT_TRUSTED"'),
                      row.replace("Fixture", "Fixture CSSMERR_TP_CERT_EXPIRED")):
            # A CSSMERR string inside the human-readable subject is not an
            # additional Security status. Reject conservatively if ambiguous.
            with self.subTest(lines=lines), patch.object(p.sys, "platform", "darwin"), patch.object(
                p, "macos_keychain_status", return_value="/fixture/release"
            ), patch.object(p, "macos_pinned_local_certificate", return_value=True) as certificate, patch.object(
                p.subprocess, "run", side_effect=[valid, SimpleNamespace(stdout=lines)]
            ):
                self.assertFalse(p.macos_signing_probe(fingerprint, local_certificate_sha256=local_sha)["ready"])
                certificate.assert_not_called()

    def test_fixed_local_public_certificate_requires_both_pins_and_current_self_issued_metadata(self):
        from types import SimpleNamespace
        import ssl
        der = b"synthetic public certificate body"
        pem = ssl.DER_cert_to_PEM_cert(der)
        fingerprint = hashlib.sha1(der).hexdigest()
        sha256 = hashlib.sha256(der).hexdigest()
        certs = SimpleNamespace(stdout=pem)
        metadata = "subject=Fixture\nissuer=Fixture\nnotBefore=Jan  1 00:00:00 2020 GMT\nnotAfter=Jan  1 00:00:00 2040 GMT\n"
        for requested_sha, fields, expected in (
            (sha256, metadata, True),
            ("0" * 64, metadata, False),
            (sha256, metadata.replace("issuer=Fixture", "issuer=Other"), False),
            (sha256, metadata.replace("2040", "2021"), False),
            (sha256, metadata.replace("2020", "2030"), False),
            (sha256, metadata + "subject=Fixture\n", False),
            (sha256, metadata.replace("notAfter=", "unexpected="), False),
        ):
            with self.subTest(expected=expected), patch.object(p.subprocess, "run", side_effect=[
                certs, SimpleNamespace(stdout=fields)
            ]), patch.object(p.time, "time", return_value=1796000000):
                self.assertEqual(p.macos_pinned_local_certificate("/fixture/release", fingerprint, requested_sha), expected)

    def test_local_certificate_rejects_wrong_sha1_duplicate_or_malformed_pin(self):
        from types import SimpleNamespace
        import ssl
        der = b"synthetic certificate"
        pem = ssl.DER_cert_to_PEM_cert(der)
        fingerprint, sha256 = hashlib.sha1(der).hexdigest(), hashlib.sha256(der).hexdigest()
        for rows, requested_sha1 in ((pem, "0"*40), (pem+pem, fingerprint)):
            with self.subTest(requested_sha1=requested_sha1), patch.object(
                p.subprocess, "run", return_value=SimpleNamespace(stdout=rows)
            ) as command:
                self.assertFalse(p.macos_pinned_local_certificate("/fixture", requested_sha1, sha256))
                self.assertEqual(command.call_count,1)
        with patch.object(p.subprocess, "run") as command:
            self.assertFalse(p.macos_pinned_local_certificate("/fixture", fingerprint, "not-a-pin"))
            command.assert_not_called()

    @unittest.skipIf(sys.platform == "win32", "POSIX shell fixture")
    def test_mac_sign_failure_precedes_build_or_test(self):
        # Execute the existing inner entries with synthetic command stubs.
        # No genuine signing, Swift test/build, or credential lookup.
        import os
        root=Path(__file__).resolve().parent.parent
        with tempfile.TemporaryDirectory() as tmp:
            folder=Path(tmp); bin_dir=folder/"bin"; bin_dir.mkdir()
            for name, contents in {"uname":"echo arm64", "git":"echo " + "a"*40,
                "python3":'case "$2" in native-probe) exit 0;; macos-signing) echo FIXED_SIGNING_BLOCKED; exit 75;; *) exit 99;; esac',
                "swift":"exit 99"}.items():
                target=bin_dir/name
                target.write_text("#!/usr/bin/env bash\n"+contents+"\n");target.chmod(0o755)
            env={**os.environ,"PATH":str(bin_dir)+os.pathsep+os.environ["PATH"],
                 "AIBOT_MAC_SIGN_MODE":"fixed","AIBOT_MAC_SIGN_IDENTITY":"a"*40}
            for entry in ("package_macos.sh","build_macos_app.sh"):
                run=subprocess.run(["bash",str(root/"scripts"/entry),"--scratch-task",str(folder/"scratch"),str(folder/"output")],
                                   env=env,capture_output=True,text=True)
                self.assertEqual(run.returncode,75,run.stderr)
                self.assertIn("FIXED_SIGNING_BLOCKED",run.stdout)
                self.assertFalse((folder/"output").exists())

    @unittest.skipIf(sys.platform == "win32", "POSIX shell fixture")
    def test_mac_formal_entry_preflight_only_and_blocked_clean_lease(self):
        # Exercise the real outer packaging entry and scratch supervisor. Only
        # native external commands are replaced in an isolated synthetic repo.
        import os
        import shutil
        root=Path(__file__).resolve().parent.parent
        with tempfile.TemporaryDirectory() as tmp:
            folder=Path(tmp); scripts=folder/"scripts"; scripts.mkdir()
            for name in ("package_macos.sh","macos_release_scratch.py","macos_signing.sh"):
                shutil.copyfile(root/"scripts"/name,scripts/name)
            bin_dir=folder/"bin"; bin_dir.mkdir()
            for name, contents in {"uname":"echo arm64",
                "python3":'case "$1" in *macos_release_scratch.py) exec "$FIXTURE_PYTHON" "$@";; *native_release_preflight.py) case "$2" in native-probe) echo PROBE_OK;; macos-signing) if [[ "$FIXTURE_BLOCK_SIGN" == 1 ]]; then exit 75; fi; echo SIGN_STATUS_OK;; *) exit 99;; esac;; *check_version.py|*check_public_content.py|*collect_distribution_materials.py) echo PREBUILD_CHECK_OK;; *ci_scope.py) exit "${FIXTURE_CI_RECEIPT:-1}";; *) exit 99;; esac',
                "swift":"echo UNEXPECTED_SWIFT >&2; exit 99"}.items():
                target=bin_dir/name
                target.write_text("#!/usr/bin/env bash\n"+contents+"\n");target.chmod(0o755)
            env={**os.environ,"PATH":str(bin_dir)+os.pathsep+os.environ["PATH"],
                 "FIXTURE_PYTHON":sys.executable,"FIXTURE_BLOCK_SIGN":"0",
                 "AIBOT_RELEASE_SOURCE":"a"*40,"AIBOT_MAC_SIGN_MODE":"fixed","AIBOT_MAC_SIGN_IDENTITY":"a"*40}
            command=["bash",str(scripts/"package_macos.sh"),"--preflight-only",str(folder/"unused")]
            for blocked in (False,True):
                result=subprocess.run(command,env={**env,"FIXTURE_BLOCK_SIGN":str(int(blocked))},
                                      capture_output=True,text=True,timeout=30)
                self.assertEqual(result.returncode,75 if blocked else 0,result.stdout+result.stderr)
                self.assertEqual("MAC_PACKAGE_PREFLIGHT_OK source=" in result.stdout,not blocked)
                self.assertIn("MAC_RELEASE_SCRATCH_CLEAN_OK",result.stdout)
                self.assertNotIn("MAC_PACKAGE_OK output=",result.stdout)
                self.assertNotIn("UNEXPECTED_SWIFT",result.stderr)
                self.assertFalse((folder/"unused").exists())
                self.assertEqual(list((folder/"artifacts"/"scratch").iterdir()),[])
            nonfixed=subprocess.run(command,env={**env,"AIBOT_MAC_SIGN_MODE":"adhoc"},capture_output=True,text=True,timeout=30)
            self.assertEqual(nonfixed.returncode,1,nonfixed.stdout+nonfixed.stderr)
            self.assertNotIn("MAC_PACKAGE_PREFLIGHT_OK",nonfixed.stdout)
            full=subprocess.run(["bash",str(scripts/"package_macos.sh"),str(folder/"unused")],env=env,capture_output=True,text=True,timeout=30)
            self.assertEqual(full.returncode,99,full.stdout+full.stderr)
            self.assertIn("MAC_PACKAGE_PREFLIGHT_OK source=",full.stdout)
            self.assertIn("UNEXPECTED_SWIFT",full.stderr)
            self.assertNotIn("MAC_PACKAGE_OK output=",full.stdout)
            self.assertEqual(list((folder/"artifacts"/"scratch").iterdir()),[])
            (scripts/"build_macos_app.sh").write_text("#!/usr/bin/env bash\necho EXPECTED_NATIVE_BUILD >&2; exit 93\n")
            reused=subprocess.run(["bash",str(scripts/"package_macos.sh"),str(folder/"unused")],
                                  env={**env,"FIXTURE_CI_RECEIPT":"0"},capture_output=True,text=True,timeout=30)
            self.assertEqual(reused.returncode,93,reused.stdout+reused.stderr)
            self.assertIn("MAC_SWIFT_TEST_CI_REUSED",reused.stdout)
            self.assertIn("EXPECTED_NATIVE_BUILD",reused.stderr)
            self.assertNotIn("UNEXPECTED_SWIFT",reused.stderr)
            self.assertNotIn("MAC_PACKAGE_OK output=",reused.stdout)
            self.assertEqual(list((folder/"artifacts"/"scratch").iterdir()),[])

    @unittest.skipUnless(sys.platform == "win32", "Windows native PowerShell scratch worker")
    def test_windows_formal_entry_preflight_only_and_failure(self):
        # Real outer package script, real supervised Windows job/lease; fake
        # inputs are isolated and cannot execute a build or installer.
        import os
        import shutil
        root=Path(__file__).resolve().parent.parent
        with tempfile.TemporaryDirectory() as tmp:
            folder=Path(tmp);scripts=folder/"scripts";scripts.mkdir()
            for name in ("package_windows_local.ps1","release_scratch.ps1","release_scratch_native.cs","run_release_scratch_worker.ps1"):
                shutil.copyfile(root/"scripts"/name,scripts/name)
            (scripts/"native_release_preflight.py").write_text("import sys; print(sys.argv[1] + '_OK')\n",encoding="ascii")
            (scripts/"prepare_tightvnc_component.ps1").write_text(
                "param([string]$StageDirectory,[string]$CacheDirectory)\nif ($env:FIXTURE_BLOCK_DEP -eq '1') { throw 'fixture dependency failed' }\nWrite-Output 'TIGHTVNC_OFFLINE_COMPONENT_OK fixture'\n",encoding="ascii")
            (scripts/"verify_release_local.ps1").write_text(
                "param([string]$ScratchDirectory,[switch]$SnapshotOnly)\n"
                "if (!$SnapshotOnly) { throw 'UNEXPECTED_FULL_VERIFICATION' }\n"
                "throw 'UNEXPECTED_BUILD'\n",encoding="ascii")
            env={**os.environ,"AIBOT_RELEASE_SOURCE":"a"*40}
            for blocked in (False,True):
                command=["powershell","-NoProfile","-NonInteractive","-File",str(scripts/"package_windows_local.ps1"),
                         "-PreflightOnly","-OutputDirectory",str(folder/"unused")]
                result=subprocess.run(command,env={**env,"FIXTURE_BLOCK_DEP":str(int(blocked))},
                                      capture_output=True,text=True,timeout=60)
                self.assertEqual(result.returncode==0,not blocked,result.stdout+result.stderr)
                self.assertEqual("LOCAL_WINDOWS_PREFLIGHT_OK source=" in result.stdout,not blocked)
                self.assertNotIn("LOCAL_WINDOWS_PACKAGE_OK",result.stdout)
                self.assertNotIn("UNEXPECTED_BUILD",result.stdout+result.stderr)
                self.assertFalse((folder/"unused").exists())
                self.assertEqual(list((folder/"artifacts"/"scratch").iterdir()),[])
            full=subprocess.run([arg for arg in command if arg!="-PreflightOnly"],env={**env,"FIXTURE_BLOCK_DEP":"0"},
                                capture_output=True,text=True,timeout=60)
            self.assertNotEqual(full.returncode,0)
            self.assertIn("LOCAL_WINDOWS_PREFLIGHT_OK source=",full.stdout)
            self.assertIn("UNEXPECTED_BUILD",full.stdout+full.stderr)
            self.assertNotIn("LOCAL_WINDOWS_PACKAGE_OK",full.stdout)
            self.assertEqual(list((folder/"artifacts"/"scratch").iterdir()),[])
            installer_only = subprocess.run([arg for arg in command if arg!="-PreflightOnly"] + ["-InstallerOnly"],
                                env={**env,"FIXTURE_BLOCK_DEP":"0"},capture_output=True,text=True,timeout=60)
            self.assertNotEqual(installer_only.returncode,0)
            self.assertIn("UNEXPECTED_BUILD",installer_only.stdout+installer_only.stderr)
            self.assertNotIn("UNEXPECTED_FULL_VERIFICATION",installer_only.stdout+installer_only.stderr)
            self.assertNotIn("LOCAL_WINDOWS_PACKAGE_OK",installer_only.stdout)
            self.assertEqual(list((folder/"artifacts"/"scratch").iterdir()),[])
            conflict=subprocess.run([arg for arg in command if arg!="-PreflightOnly"]+["-Firmware","-InstallerOnly"],
                                    env=env,capture_output=True,text=True,timeout=60)
            self.assertNotEqual(conflict.returncode,0)
            self.assertIn("InstallerOnly is for bridge-only",conflict.stdout+conflict.stderr)

    def test_actual_native_probe_executes_in_clean_synthetic_repo(self):
        with tempfile.TemporaryDirectory() as tmp:
            repo=Path(tmp)
            subprocess.run(["git","init","-q",repo],check=True)
            subprocess.run(["git","-C",repo,"-c","user.name=Fixture","-c","user.email=fixture@example.invalid","commit","--allow-empty","-qm","fixture"],check=True)
            sha=subprocess.check_output(["git","-C",repo,"rev-parse","HEAD"],text=True).strip()
            actual={"win32":"windows","darwin":"macos"}.get(sys.platform,"cloud")
            with patch.dict("os.environ",{"AIBOT_MAC_SIGN_MODE":"fixed"}):
                result=p.native_probe(repo,sha,actual)
            self.assertTrue(result["localProbeExecuted"])
            self.assertFalse(result["nativeAcceptance"])
            self.assertEqual(list(repo.glob("release-probe-*")),[])

if __name__=="__main__": unittest.main()
