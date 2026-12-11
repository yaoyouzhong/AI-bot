"""Isolated contract regressions; no actual build, installation, upload or tag."""
from copy import deepcopy
from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import subprocess
import shutil
import sys
import unittest
from unittest.mock import patch

import release_fastpath as fast
import release_pipeline as pipeline
import product_promotion as promotion
import test_release_pipeline as fixtures
from component_versions import versions

def fixture_log(platform,source=fixtures.SOURCE):
    lines=[m+("fixture" if m.endswith(" ") else "") for m in fast.NATIVE_MARKERS[platform]]
    if platform in ("windows","macos"): lines[0]=fast.NATIVE_MARKERS[platform][0]+"source="+source+";"
    if platform=="macos":
        lines[0]+=" fixedSignatureMode=fixed"
        lines[1]+=" signing=certificate"
    return "\n".join(lines)+"\n"

def before(seconds):
    return (datetime.now(timezone.utc)-timedelta(seconds=seconds)).isoformat()

class FastPathTests(unittest.TestCase):
    def setUp(self):
        self.fixture=fixtures.CandidateTests()
        self.fixture.setUp()
        self.addCleanup(self.fixture.doCleanups)
        self.root=self.fixture.root
        self.folder,note,_=self.fixture.seed()
        note.write_text(f"## 桌面桥接 {versions()['bridge']}\n\n### Windows\n\n**修复**\n- 测试更新\n\n## English\n\n### Windows\n\n**Fixes**\n- Fixture change\n",encoding="utf-8")
        self.candidate=pipeline.seal(self.folder,notes=note)
        self.acceptance=self.fixture.accepted(self.folder,self.candidate)
        self.lock={"schemaVersion":1,"repository":"owner/repo","baseCommit":"b"*40,
                   "sourceCommit":fixtures.SOURCE,"tree":"c"*40,"releasePr":1,
                   "productTag":"v1.0.57","versions":versions(),"desktopPlatform":"windows",
                   "slots":["windows"],"notes":{"bridge":self.candidate["files"]["RELEASE-NOTES.md"]},
                   "requestedAt":before(120),"frozenAt":before(100)}
        self.lock["lockId"]=fast.identity(self.lock,"lockId")
        self.lock_path=self.root/"lock.json"; pipeline.write(self.lock_path,self.lock)
        self.log=self.root/"native.log"; self.log.write_text(fixture_log("windows"))
        build=pipeline.read(self.folder/"BUILD.json")
        files={name:self.candidate["files"][name] for archive in build["packageHashes"] for name in (archive,archive+".sha256")}
        self.receipt={"schemaVersion":1,"platform":"windows","lockId":self.lock["lockId"],
                      "sourceCommit":self.lock["sourceCommit"],"tree":self.lock["tree"],"versions":self.lock["versions"],
                      "startedAt":before(90),"finishedAt":before(30),"durationSeconds":60,
                      "success":True,"exitCode":0,"log":pipeline.file_record(self.log),"logName":self.log.name,"files":files}
        self.receipt["receiptId"]=fast.identity(self.receipt,"receiptId")
        self.receipt_path=self.root/"native.json";pipeline.write(self.receipt_path,self.receipt)
        self.plan=self.root/"plan.json"
        publisher_platform={"win32":"windows","darwin":"macos"}.get(sys.platform,"cloud")
        self.plan_data={"schemaVersion":1,"repository":"owner/repo","releasePr":1,
                       "publisher":{"platform":publisher_platform,"account":"fixture"},
                       "candidates":[{"directory":str(self.folder),"acceptance":str(self.acceptance),
                                      "minimalBridgeAssets":True}],
                       "fastPath":{"lock":"lock.json","nativeReceipts":["native.json"],"binding":"binding.json","timing":"timing.json"}}
        pipeline.write(self.plan,self.plan_data)
    def test_freeze_checks_next_product_and_committed_final_notes(self):
        from contextlib import ExitStack
        source=fixtures.SOURCE;base="b"*40; tree="c"*40
        pr={"state":"open","base":{"sha":base,"ref":"main","repo":{"full_name":"owner/repo"}},
            "head":{"sha":source,"repo":{"full_name":"owner/repo"}}}
        def git(*a):
            if a[0]=="merge-base":return base
            if a[0]=="rev-parse":return tree
            raise AssertionError(a)
        with ExitStack() as ctx:
            def mock(o,n,**kw):return ctx.enter_context(patch.object(o,n,**kw))
            mock(fast,"repository_check")
            mock(fast,"clean_source",return_value=source)
            mock(fast,"remote_main",return_value=base)
            mock(pipeline,"git",side_effect=git)
            mock(pipeline,"gh_json",return_value=pr)
            mock(promotion,"product_tags",return_value=["v1.0.56"])
            mock(promotion,"public_releases",return_value=[])
            mock(pipeline,"release_scope",return_value={"components":{"windows":{"pending":True}}})
            ctx.enter_context(patch("download_catalog.load",return_value={"downloads":{"windows":{"version":"0.0.1"}}}))
            output=self.root/"freeze.json"
            with self.assertRaisesRegex(ValueError,"next version"):
                fast.freeze(output,"owner/repo",base,1,"v1.0.58",before(10))
            self.assertFalse(output.exists())
            data=fast.freeze(output,"owner/repo",base,1,"v1.0.57",before(10))
            self.assertEqual(data["sourceCommit"],source)
            self.assertEqual(data["tree"],tree)
            self.assertEqual(data["slots"],["windows"])
            self.assertIn("sha256",data["notes"]["bridge"])
            self.assertEqual(fast.checked_lock(output),data)

    def test_native_failure_marker_is_not_a_stamp(self):
        from types import SimpleNamespace
        out=self.root/"native-output"; receipt=self.root/"failed.json"
        def run(args,**kw):
            out.mkdir()
            for name in fast.expected_native_files("windows",self.lock):
                (out/name).write_bytes(b"fixture")
            kw["stdout"].write(fixture_log("windows").encode())
            return SimpleNamespace(returncode=7)
        with patch.object(fast,"repository_check"),patch.object(fast,"check_checkout"),\
             patch.object(fast.sys,"platform","win32"),patch.object(fast.subprocess,"run",side_effect=run):
            with self.assertRaisesRegex(ValueError,"Native process failed"):fast.native(self.lock_path,"windows",out,receipt)
        self.assertEqual(pipeline.read(receipt)["exitCode"],7)
        self.assertFalse(pipeline.read(receipt)["success"])
        self.assertFalse(list(out.glob("BUILD-SOURCE-*")))

    def test_actual_cli_dry_run_then_changed_acceptance_fails(self):
        binding=fast.bind(self.plan)
        self.assertEqual(fast.bind(self.plan),binding)
        # Exercise the real CLI and its complete-scope gate against a private
        # fixture repository, not the mutable published catalog/version lines
        # of the checkout running the test. All nonselected slots are already
        # current in this synthetic release scenario; never edit live metadata.
        from artifact_names import names
        from component_versions import components
        fixture_root=self.root/"cli-fixture-repo"
        fixture_root.mkdir()
        shutil.copytree(pipeline.ROOT/"scripts",fixture_root/"scripts",ignore=shutil.ignore_patterns("__pycache__"))
        shutil.copyfile(pipeline.ROOT/"release-manifest.json",fixture_root/"release-manifest.json")
        (fixture_root/"licenses").mkdir()
        shutil.copyfile(pipeline.ROOT/"licenses/materials.json",fixture_root/"licenses/materials.json")
        for component,record in components().items():
            version_path=fixture_root/record["versionFile"]
            version_path.parent.mkdir(parents=True,exist_ok=True)
            version_path.write_text(self.lock["versions"][component]+"\n",encoding="utf-8")
        catalog=pipeline.read(pipeline.ROOT/"download-catalog.json")
        for slot,component in (("macos","bridge"),("esp8266","esp8266"),("tab5-first","tab5"),("tab5-upgrade","tab5")):
            version=self.lock["versions"][component]
            catalog["downloads"][slot].update(version=version,tag=components()[component]["tagPrefix"]+version,
                                                file=names(slot,version)[0],size=1,sha256="f"*64)
        pipeline.write(fixture_root/"download-catalog.json",catalog)
        cmd=[sys.executable,str(fixture_root/"scripts/release_pipeline.py"),"promote-set",str(self.plan)]
        p=subprocess.run(cmd,capture_output=True,text=True)
        self.assertEqual(p.returncode,0,p.stderr)
        self.assertFalse(json.loads(p.stdout)["fastPath"]["liveVerified"])
        record=pipeline.read(self.acceptance)
        record["checks"]["release-review"]["evidence"]="different fixture evidence"
        pipeline.write(self.acceptance,record)
        p=subprocess.run(cmd,capture_output=True,text=True)
        self.assertNotEqual(p.returncode,0)
        self.assertIn("changed after binding",p.stderr)
    def test_failed_native_receipt_and_changed_log_never_bind(self):
        for mode in ("exit","missing-marker","changed-log","changed-file"):
            with self.subTest(mode=mode):
                r=deepcopy(self.receipt)
                self.log.write_text(fixture_log("windows"))
                if mode=="exit": r["exitCode"]=7
                if mode=="missing-marker":
                    self.log.write_text("inner PUBLIC_SELF_TEST_OK not final\n")
                    r["log"]=pipeline.file_record(self.log)
                if mode=="changed-log": self.log.write_text("changed\n")
                if mode=="changed-file": r["files"][next(iter(r["files"]))]["sha256"]="0"*64
                r["receiptId"]=fast.identity(r,"receiptId")
                pipeline.write(self.receipt_path,r)
                with self.assertRaises(ValueError): fast.bind(self.plan)
                self.assertFalse((self.root/"binding.json").exists())
    def test_missing_required_native_platform(self):
        self.plan_data["fastPath"]["nativeReceipts"]=[]
        pipeline.write(self.plan,self.plan_data)
        with self.assertRaisesRegex(ValueError,"Missing or duplicate"):fast.bind(self.plan)
    def test_marker_and_exit_both_required(self):
        log=fixture_log("windows")
        self.assertFalse(fast.markers_ok("windows",1,log))
        self.assertFalse(fast.markers_ok("windows",0,"PUBLIC_SELF_TEST_OK x"))
        self.assertFalse(fast.markers_ok("windows",0,log+"LOCAL_WINDOWS_PACKAGE_OK x"))
        self.assertTrue(fast.markers_ok("windows",0,log,fixtures.SOURCE))
        self.assertFalse(fast.markers_ok("windows",0,log,"d"*40))
        mac=fixture_log("macos")
        self.assertFalse(fast.markers_ok("macos",0,mac.replace("fixedSignatureMode=fixed","fixedSignatureMode=auto")))
        self.assertFalse(fast.markers_ok("macos",0,mac.replace("signing=certificate","signing=adhoc")))
        self.assertTrue(fast.markers_ok("macos",0,mac,fixtures.SOURCE))
    def test_ci_gate_requires_actual_changed_scope_not_selected_platform_only(self):
        target="d"*40
        l=self.lock
        pr={"merged":True,"state":"closed","merge_commit_sha":target,
            "base":{"ref":"main","sha":l["baseCommit"],"repo":{"full_name":l["repository"]}},
            "head":{"sha":l["sourceCommit"],"repo":{"full_name":l["repository"]}}}
        def git(*args):
            if args[:1]==("show",):return l["baseCommit"]+" "+l["sourceCommit"]
            if args[:1]==("rev-parse",):return l["tree"]
            raise AssertionError(args)
        with patch.object(fast,"repository_check"),patch.object(fast,"clean_source",return_value=target),\
             patch.object(fast,"remote_main",return_value=target),patch.object(pipeline,"git",side_effect=git),\
             patch.object(pipeline,"gh_json",return_value=pr),patch.object(fast.ci_scope,"changed",return_value={"windows":True,"macos":True,"firmware":False}),\
             patch.object(fast.ci_scope,"ancestor_native_jobs",return_value="skipped") as native:
            with self.assertRaisesRegex(ValueError,"protected CI"): fast.live_gate(l)
            native.assert_called_once_with(l["repository"],target,{"windows","macos"})
            native.return_value=True
            self.assertEqual(fast.live_gate(l),target)
    def test_live_gate_blocks_tree_or_main_change_before_ci(self):
        with patch.object(fast,"repository_check"),patch.object(fast,"clean_source",return_value="d"*40),\
             patch.object(fast,"remote_main",return_value="e"*40),patch.object(fast.ci_scope,"ancestor_native_jobs") as native:
            with self.assertRaisesRegex(ValueError,"main moved"):fast.live_gate(self.lock)
            native.assert_not_called()
    def test_frozen_product_version_never_silently_renumbers(self):
        component=promotion.component_plan({"directory":self.folder,"acceptance":self.acceptance})
        with patch.object(promotion,"public_releases",return_value=[{"tag_name":"v1.0.57","body":"unrelated"}]),patch.object(promotion,"product_tags",return_value=["v1.0.57"]),\
             patch.object(promotion,"ensure_product_tag") as tag:
            with self.assertRaisesRegex(ValueError,"renumber"):promotion.reserve_product("owner/repo",[component],{},expected_tag="v1.0.57")
            tag.assert_not_called()
    def test_retry_cannot_reset_confirmation(self):
        binding=fast.bind(self.plan)
        at=before(10); path=self.root/"timing.json"
        clock=fast.Clock(path,self.lock,binding,at)
        with self.assertRaises(ValueError):
            with clock.stage("failed_stage"):raise ValueError("fixture")
        self.assertEqual(fast.Clock(path,self.lock,binding,at).data["events"][0]["status"],"failed")
        with self.assertRaisesRegex(ValueError,"reset"):fast.Clock(path,self.lock,binding,before(5))
    def bind_other(self,folder,candidate,platforms,slots):
        l=dict(self.lock,slots=slots,notes={candidate["component"]:candidate["files"]["RELEASE-NOTES.md"]})
        l["lockId"]=fast.identity(l,"lockId")
        pipeline.write(self.lock_path,l)
        data=deepcopy(self.plan_data)
        data["candidates"]=[{"directory":str(folder),"acceptance":str(self.fixture.accepted(folder,candidate,suffix=candidate["candidateId"][:12]))}]
        data["fastPath"]["nativeReceipts"]=[]
        for platform in platforms:
            log=self.root/(platform+".log")
            log.write_text(fixture_log(platform))
            path=self.root/(platform+".json")
            receipt=dict(self.receipt,platform=platform,lockId=l["lockId"],log=pipeline.file_record(log),
                         logName=log.name,files={n:candidate["files"][n] for n in fast.expected_native_files(platform,l)})
            receipt["receiptId"]=fast.identity(receipt,"receiptId")
            pipeline.write(path,receipt)
            data["fastPath"]["nativeReceipts"].append(path.name)
        pipeline.write(self.plan,data)
        return fast.bind(self.plan)

    def test_macos_requires_actual_certificate_archive_not_only_log(self):
        from artifact_names import name
        import zipfile
        from prepare_release_assets import prepare
        folder,note,_=self.fixture.seed(platform="macos",suffix="ad")
        candidate=pipeline.seal(folder,notes=note)
        with self.assertRaisesRegex(ValueError,"certificate-signed"):self.bind_other(folder,candidate,["macos","macos-source"],["macos"])
        fixed,note,_=self.fixture.seed(platform="macos",suffix="fixed")
        version=versions()["bridge"]
        archive=fixed/name("macos",version)
        with zipfile.ZipFile(archive,"w") as z:
            z.writestr("MAC_SIGNING.json",'{"mode":"certificate","notarized":false}')
        (fixed/(archive.name+".sha256")).write_text(f"{pipeline.digest(archive)}  {archive.name}\n",encoding="ascii")
        for filename in ("BUILD.json","LICENSE","THIRD_PARTY_NOTICES.md","SHA256SUMS.txt"):
            (fixed/filename).unlink()
        prepare(fixed,version,fixtures.SOURCE,component="bridge",versions=versions(),desktop_platform="macos")
        candidate=pipeline.seal(fixed,notes=note)
        self.assertEqual(self.bind_other(fixed,candidate,["macos","macos-source"],["macos"])["candidates"],{"macos":candidate["candidateId"]})

    def test_esp8266_complete_and_compact_bytes_bound(self):
        import zipfile
        from artifact_names import name,ESP_FLASH_TEMPLATE
        from prepare_esp8266_flash import prepare as flash
        from prepare_release_assets import prepare
        folder=self.root/"esp";folder.mkdir()
        version=versions()["esp8266"]; full=folder/name("esp8266",version)
        with zipfile.ZipFile(full,"w") as archive:
            archive.writestr("firmware.bin",b"\xe9"+bytes(2047))
            archive.writestr("VERSION",version)
            archive.writestr("COMPONENT.json",json.dumps({"component":"esp8266","version":version}))
            archive.writestr("LICENSE","Fixture")
            archive.writestr("THIRD_PARTY_NOTICES.md","Fixture")
        digest=pipeline.digest(full)
        (folder/(full.name+".sha256")).write_text(f"{digest}  {full.name}\n",encoding="ascii")
        flash(full,folder/ESP_FLASH_TEMPLATE.format(version=version),digest)
        prepare(folder,version,fixtures.SOURCE,component="esp8266",versions=versions())
        note=self.root/"firmware.md";note.write_text("## ESP8266 "+version+"\n\n- 夹具\n\n## English\n\n- Fixture\n",encoding="utf-8")
        candidate=pipeline.seal(folder,notes=note)
        binding=self.bind_other(folder,candidate,["esp8266"],["esp8266"])
        self.assertEqual(binding["candidates"],{"esp8266":candidate["candidateId"]})

    def test_public_check_real_checksum_and_asset_size(self):
        import io,hashlib
        content=b"fixture checksum"
        manifest={"SHA256SUMS.txt":{"bytes":len(content),"sha256":hashlib.sha256(content).hexdigest()}}
        latest={"tag_name":"v1.0.57","draft":False,"prerelease":False,"published_at":before(1),
                "assets":[{"name":"SHA256SUMS.txt","size":len(content),"digest":"sha256:"+manifest["SHA256SUMS.txt"]["sha256"]}]}
        class Response(io.BytesIO):
            status=200
            headers={"Content-Length":str(len(content))}
        def request(url,method="GET"):
            return Response(json.dumps(latest).encode() if url.endswith("/latest") else content)
        with patch("download_catalog.request",side_effect=request):
            self.assertEqual(fast.verify_public("owner/repo","v1.0.57",manifest),latest["published_at"])
        Response.headers={"Content-Length":"0"}
        with patch("download_catalog.request",side_effect=request):
            with self.assertRaisesRegex(ValueError,"wrong size"):fast.verify_public("owner/repo","v1.0.57",manifest)
    def test_staged_same_bytes_publish_without_second_upload(self):
        self.check_staged_promotion(False)

    def test_failed_handoff_does_not_prevent_public_download(self):
        self.check_staged_promotion(True)

    def check_staged_promotion(self,handoff_fails):
        from product_release import render_product
        from types import SimpleNamespace
        from contextlib import ExitStack
        fast.bind(self.plan)
        component=promotion.component_plan({"directory":self.folder,"acceptance":self.acceptance})
        product=render_product("owner/repo","1.0.57",[component])
        release={"tag_name":product["tag"],"name":product["title"],"body":product["body"],
                 "draft":True,"prerelease":False,"assets":[],"html_url":"https://example.invalid/release"}
        target="d"*40
        def upload(repo,tag,payload,manifest,*args,**kwargs):
            release["assets"]=[{"name":name,"size":item["bytes"],"digest":"sha256:"+item["sha256"],
                                "state":"uploaded"} for name,item in manifest.items()]
        def edit(*args,**kwargs):
            release["draft"]=False
            return SimpleNamespace(returncode=0)
        with ExitStack() as ctx:
            def mock(obj,name,**kwargs): return ctx.enter_context(patch.object(obj,name,**kwargs))
            mock(fast,"live_gate",return_value=target)
            mock(fast,"assert_target")
            ctx.enter_context(patch("native_release_preflight.publisher_probe",return_value={"publisherAccount":"fixture"}))
            communication=ctx.enter_context(patch("release_handoff.update_pr",return_value="https://example.invalid/comment",
                side_effect=ValueError("fixture comment permission unavailable") if handoff_fails else None))
            mock(pipeline,"require_release_scope",return_value={})
            reserve=mock(promotion,"reserve_product",side_effect=lambda *a,**k:(product,deepcopy(release)))
            mock(promotion,"orphan_matches",return_value=True)
            mock(promotion,"public_releases",side_effect=lambda *a:[deepcopy(release)])
            mock(pipeline,"remote_identity",side_effect=lambda *a:deepcopy(release))
            mock(pipeline,"ensure_tag")
            sending=mock(pipeline,"upload",side_effect=upload)
            publish=mock(pipeline,"run_cli",side_effect=edit)
            mock(pipeline,"closeout",return_value={"completed":True})
            mock(fast,"verify_public",return_value=before(1))
            staged=promotion.promote_product_set(self.plan,execute=True)
            self.assertFalse(staged["published"])
            self.assertEqual(sending.call_count,1)
            self.assertEqual(publish.call_count,0)
            approved=before(5)
            result=promotion.promote_product_set(self.plan,execute=True,publish=True,confirmed_at=approved)
            self.assertTrue(result["published"])
            self.assertEqual(sending.call_count,1)
            self.assertEqual(publish.call_count,1)
            self.assertEqual(communication.call_count,2 if handoff_fails else 1)
            self.assertEqual(result["handoff"]["completed"],not handoff_fails)
            self.assertEqual(reserve.call_args.kwargs,{"expected_tag":"v1.0.57","expected_source":target})
            clock=pipeline.read(self.root/"timing.json")
            self.assertEqual(clock["confirmedAt"],approved)
            self.assertGreater(clock["confirmationToDownloadSeconds"],0)
            self.assertGreater(clock["requestToDownloadSeconds"],clock["confirmationToDownloadSeconds"])
            self.assertIn("publicDownloadVerifiedAt",clock)
    def test_legacy_promotion_does_not_skip_fast_gate(self):
        fast.bind(self.plan)
        with patch.object(fast,"live_gate",side_effect=ValueError("missing CI")),\
             patch("native_release_preflight.publisher_probe",return_value={"publisherAccount":"fixture"}),\
             patch.object(promotion,"reserve_product") as reserve,patch.object(pipeline,"upload") as upload:
            with self.assertRaisesRegex(ValueError,"missing CI"):
                promotion.promote_product_set(self.plan,execute=True,publish=True,confirmed_at=before(5))
            reserve.assert_not_called(); upload.assert_not_called()

if __name__=="__main__":
    unittest.main()
