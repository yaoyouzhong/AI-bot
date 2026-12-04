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
        self.assertTrue(p.metadata_scope(["VERSION","docs/RELEASE.md"])["metadataOnly"])
        self.assertFalse(p.metadata_scope(["VERSION","scripts/package_windows_local.ps1"])["metadataOnly"])
        self.assertFalse(p.metadata_scope(["windows-app/AIBotBridge/Program.cs"])["metadataOnly"])
        file="windows-app/AIBotBridge/AIBotBridge.csproj"
        self.assertTrue(p.version_only(file,b"<Version>0.6.41</Version>",b"<Version>0.6.42</Version>"))
        self.assertFalse(p.version_only(file,b"<Version>0.6.41</Version>",b"<Version>0.6.42</Version><Unsafe>true</Unsafe>"))
        self.assertTrue(p.metadata_scope([file,"scripts/tool.py"],[file])["productSourcePathsUnchanged"])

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
