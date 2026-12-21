"""Production coordinator contracts with isolated fixtures; never writes a service."""
from contextlib import ExitStack
from pathlib import Path
import hashlib,json,subprocess,sys,tempfile,time,unittest
from types import SimpleNamespace
from unittest.mock import patch

import release_coordinator as c
import release_fastpath as f
import release_pipeline as p
import download_catalog as dc
import gitee_release_mirror as mirror
from component_versions import ROOT,versions
from test_release_fastpath import fixture_log,before
from test_release_pipeline import SOURCE
from artifact_names import name

class CoordinatorTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name);current=versions()
        notes=self.root/"notes.md"
        subprocess.run([sys.executable,str(ROOT/"scripts/extract_release_notes.py"),"bridge-v"+current["bridge"],
                        str(notes),"--require-final"],cwd=ROOT,check=True)
        self.lock={"schemaVersion":1,"repository":"yaoyouzhong/AI-bot","releasePr":1,"productTag":"v1.0.57",
                   "sourceCommit":SOURCE,"baseCommit":"b"*40,"tree":"c"*40,"versions":current,
                   "desktopPlatform":"windows","slots":["windows"],"notes":{"bridge":p.file_record(notes)},
                   "requestedAt":before(100),"frozenAt":before(90)}
        self.lock["lockId"]=f.identity(self.lock,"lockId")
        self.lockfile=self.root/"frozen.json";p.write(self.lockfile,self.lock)
        self.workspace=self.root/"plan"
        c.init(self.lockfile,self.workspace,{"win32":"windows","darwin":"macos"}.get(sys.platform,"cloud"),
               "fixture",gitee=True,gitee_source_sync=True)
        self.plan=self.workspace/"plan.json"
        self.request=self.workspace/"requests/windows.json"
        self.drop=self.workspace/"native/windows"

    def fake_native(self,lock,platform,raw,receipt,windows_cache=None):
        raw.mkdir(parents=True)
        wanted=f.expected_native_files(platform,self.lock)
        for filename in wanted:
            if not filename.endswith(".sha256"):(raw/filename).write_bytes(("fixture:"+filename).encode())
        for filename in wanted:
            if filename.endswith(".sha256"):
                original=filename[:-7];(raw/filename).write_text(f"{p.digest(raw/original)}  {original}\n",encoding="ascii")
        log=receipt.with_suffix(".log");log.write_text(fixture_log(platform))
        data={"schemaVersion":1,"platform":platform,"lockId":self.lock["lockId"],"sourceCommit":SOURCE,
              "tree":self.lock["tree"],"versions":self.lock["versions"],"startedAt":before(80),"finishedAt":before(20),
              "durationSeconds":60,"success":True,"exitCode":0,"log":p.file_record(log),"logName":log.name,
              "files":{filename:p.file_record(raw/filename) for filename in wanted}}
        data["receiptId"]=f.identity(data,"receiptId")
        p.stamp(raw,SOURCE,platform);p.write(receipt,data)
        return data

    def accepted(self,actions=None):
        with patch.object(f,"native",side_effect=self.fake_native):
            result=c.native_run(self.plan,self.request,self.drop)
        self.assertEqual(result["status"],"success")
        with patch.object(f,"check_checkout"):
            report=c.assemble(self.plan)
            self.assertEqual(c.assemble(self.plan),report)
        req=report["acceptanceRequests"][0]
        for check in req["requiredChecks"]:
            p.record(self.workspace/req["directory"],self.workspace/req["acceptancePath"],check,"passed","Synthetic fixture only")
        sc=c.scope(self.plan)
        if actions is not None:
            c.confirmation(self.plan,before(5),"fixture:user-event",actions)
        return sc

    def test_requests_and_native_result_bound_to_exact_scope(self):
        req=p.read(self.request)
        self.assertEqual(req["sourceCommit"],SOURCE);self.assertEqual(req["requestId"],c.key_id(req,"requestId"))
        self.assertEqual(c.requests(self.plan)["requests"][0],req)
        with patch.object(f,"native",side_effect=self.fake_native) as build:
            self.assertEqual(c.native_run(self.plan,self.request,self.drop)["status"],"success")
            build.assert_called_once()
        plan,data,lock=c.load_plan(self.plan)
        self.assertEqual(c.collect_one(plan,data,lock,"windows")[0]["sourceCommit"],SOURCE)
        asset=next(x for x in (self.drop/"raw").iterdir() if x.suffix==".exe")
        asset.write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError,"Transferred native bytes differ"):c.collect_one(plan,data,lock,"windows")
        req["sourceCommit"]="f"*40;p.write(self.request,req)
        with patch.object(f,"native") as build:
            with self.assertRaisesRegex(ValueError,"request identity differs"):c.native_run(self.plan,self.request,self.root/"bad")
            build.assert_not_called()

    def test_transport_import_and_disjoint_acceptance_receipts(self):
        arrived=self.root/"transport-result"
        with patch.object(f,"native",side_effect=self.fake_native):
            c.native_run(self.plan,self.request,arrived)
        result=c.import_native(self.plan,"windows",arrived)
        self.assertFalse(result["reused"])
        self.assertTrue(c.import_native(self.plan,"windows",arrived)["reused"])
        with patch.object(f,"check_checkout"):
            req=c.assemble(self.plan)["acceptanceRequests"][0]
        for i,check in enumerate(req["requiredChecks"]):
            separate=self.root/(f"check-{i}.json")
            p.record(self.workspace/req["directory"],separate,check,"passed","Synthetic separate native receipt")
            c.import_acceptance(self.plan,"bridge",separate)
        self.assertEqual(c.status(self.plan)["acceptancePending"]["candidates/bridge"],[])
        c.scope(self.plan)
        other=self.root/"changed-check.json"
        p.record(self.workspace/req["directory"],other,req["requiredChecks"][0],"failed","Synthetic later failure")
        with self.assertRaisesRegex(ValueError,"changed after binding"):c.import_acceptance(self.plan,"bridge",other)

    def test_failed_worker_receipt_does_not_become_success(self):
        with patch.object(f,"native",side_effect=ValueError("native failed")):
            with self.assertRaisesRegex(ValueError,"native failed"):c.native_run(self.plan,self.request,self.drop)
        self.assertEqual(p.read(self.drop/"result.json")["status"],"failed")
        self.assertFalse(c.status(self.plan)["native"]["windows"]["ready"])

    def test_scope_record_cannot_reset_or_expand_confirmation(self):
        sc=self.accepted()
        self.assertEqual(c.scope(self.plan),sc)
        self.assertEqual(set(sc["actions"]),{c.MERGE_ACTION,c.GITHUB_ACTION,c.CLOSEOUT_ACTION,c.GITEE_ACTION,c.SOURCE_ACTION})
        at=before(10)
        approved=c.confirmation(self.plan,at,"fixture:a",[c.GITHUB_ACTION,c.GITEE_ACTION])
        self.assertEqual(c.confirmation(self.plan,at,"fixture:a",[c.GITEE_ACTION,c.GITHUB_ACTION]),approved)
        with self.assertRaisesRegex(ValueError,"reset or expand"):
            c.confirmation(self.plan,before(5),"fixture:a",sc["actions"])
        self.assertFalse(c.run(self.plan)["execute"])
        result=subprocess.run([sys.executable,str(ROOT/"scripts/release_coordinator.py"),"run",str(self.plan)],
                              cwd=ROOT,capture_output=True,text=True,check=True)
        self.assertFalse(json.loads(result.stdout)["execute"])

    def test_budget_clock_includes_both_sites_and_does_not_restart(self):
        sc=self.accepted([c.GITHUB_ACTION,c.GITEE_ACTION,c.SOURCE_ACTION,c.CLOSEOUT_ACTION])
        approval=c.read_confirmation(self.plan,sc)
        self.assertFalse(c.budget(self.plan)["complete"])
        start="2025-01-01T00:07:44Z"
        approval["confirmedAt"]=start
        def measure(offset):
            with patch.object(f,"utc_now",return_value=offset):
                return c.measure(self.workspace,sc,approval)
        p.write(self.workspace/"timing.json",{"confirmedAt":start,"bindingId":sc["bindingId"],
                                             "publicDownloadVerifiedAt":"2025-01-01T00:10:00Z"})
        self.assertEqual(measure("2025-01-01T00:15:44Z")["status"],"warning")
        self.assertEqual(measure("2025-01-01T00:21:15Z")["seconds"],811)
        self.assertEqual(measure("2025-01-01T00:17:45Z")["status"],"overdue")
        stamp="2025-01-01T00:17:44Z"
        for name,status in [("homepage-source","synced"),("homepage-result","metadata-verified"),
                            ("homepage-visual-receipt","complete")]:
            p.write(self.workspace/(name+".json"),dict(scopeId=sc["scopeId"],status=status,recordedAt=stamp))
        proof=dict(scopeId=sc["scopeId"],status="success",recordedAt=stamp,
                   mirror=dict(tag=sc["productTag"],public=True,verifiedBytes=False))
        path=self.workspace/"gitee-result.json"
        p.write(path,proof)
        self.assertEqual(measure(stamp)["missing"],["gitee-result"])
        proof["mirror"]["verifiedBytes"]=True
        p.write(path,proof)
        self.assertEqual(measure("2025-01-01T00:21:15Z")["status"],"complete")
        proof["scopeId"]="other"
        p.write(path,proof)
        self.assertFalse(measure(stamp)["complete"])
        approval["confirmedAt"]=stamp
        with self.assertRaisesRegex(ValueError,"Timing and approval"):
            measure(stamp)

    def test_preflight_cache_before_confirmation(self):
        import homepage_release as home
        sc=self.accepted()
        original=c.pp.component_plan
        def fixture(entry):
            item=original(entry)
            item["notes"]="## 桌面桥接 "+item["candidate"]["version"]+"\n\n**修复**\n- 修复采集异常。\n\n## English\n\n**Fixes**\n- Recover failed collectors."
            return item
        with patch.object(c.pp,"component_plan",side_effect=fixture), \
             patch.object(home,"latest_tag",return_value=self.lock["productTag"]), \
             patch.object(dc,"public_releases"),patch.object(dc,"discover",return_value=dc.load()), \
             patch.object(mirror,"Client") as client,patch.object(mirror,"prepare",return_value=sc["mirrorAssets"]) as warm:
            client.return_value.latest.return_value=None
            self.assertEqual(len(c.preflight(self.plan)["originals"]),5)
            self.assertFalse((self.workspace/"confirmation.json").exists())
            client.return_value.create.assert_not_called()
            warm.return_value={}
            with self.assertRaisesRegex(ValueError,"Incomplete mirror cache"):
                c.preflight(self.plan)

    def test_invalid_notes_fail_before_download_or_confirmation(self):
        self.accepted()
        original=c.pp.component_plan
        def incomplete(entry):
            item=original(entry)
            item["notes"]="## 桌面桥接 "+item["candidate"]["version"]+"\n- 未分类\n## English\n- Uncategorised"
            return item
        with patch.object(c.pp,"component_plan",side_effect=incomplete),patch.object(mirror,"prepare") as cache:
            with self.assertRaisesRegex(ValueError,"categories"):
                c.preflight(self.plan)
            cache.assert_not_called()
            self.assertFalse((self.workspace/"confirmation.json").exists())

    def test_live_download_pages_must_match_on_both_sites(self):
        import io
        def request(url):
            name=url.rsplit("/",1)[1]
            raw=(ROOT/name).read_bytes()
            if "gitee.com" in url and name=="DOWNLOADS.en.md":
                raw+=b"stale"
            return io.BytesIO(raw)
        with self.assertRaisesRegex(ValueError,"Site content differs"):
            f.verify_sites(dc.load(),"yaoyouzhong/AI-bot",request)

    def test_final_audit_uses_remaining_time(self):
        import release_sync_audit as audit
        with patch.object(f,"utc_now",return_value="2025-01-01T00:09:30Z"):
            self.assertEqual(audit.audit_limit("2025-01-01T00:00:00Z"),30)
            self.assertEqual(audit.audit_limit("2025-01-01T00:09:00Z"),180)

    def test_split_audit_rejects_incomplete_or_wrong_tag(self):
        import release_sync_audit as audit
        with patch.object(audit,"read_json",return_value={"sha":"a"*40}),patch.object(mirror,"Client") as client:
            client.return_value.commit.return_value={"sha":"b"*40}
            with self.assertRaisesRegex(ValueError,"Gitee differs"):
                audit.check_source("v1.0.62","a"*40,"a"*40)
            client.return_value.latest.return_value=dict(tag_name="v1.0.62",prerelease=True)
            with self.assertRaisesRegex(ValueError,"stable mirror"):
                audit.check_mirror("v1.0.62","a"*40,{},"title","body")

    def test_no_approval_no_external_actions(self):
        self.accepted()
        with patch.object(c.subprocess,"run") as command:
            with self.assertRaises(FileNotFoundError):c.run(self.plan,execute=True)
            command.assert_not_called()

    def check_run(self,actions,mirror_blocked=False):
        sc=self.accepted(actions)
        events=[]
        def promote(args,**kw):
            self.assertIn("--commit-closeout",args);self.assertIn("--publish",args)
            events.append("start-publish")
            approval=p.read(self.workspace/"confirmation.json")
            p.write(self.workspace/"timing.json",{"confirmedAt":approval["confirmedAt"],
                    "bindingId":sc["bindingId"],"publicDownloadVerifiedAt":f.utc_now()})
            time.sleep(.45);events.append("end-closeout")
            return SimpleNamespace(returncode=0)
        def fake_mirror(*args,**kw):
            events.append("mirror")
            if mirror_blocked:raise mirror.APIError("upload",403)
            return {"public":True,"verifiedBytes":True}
        catalog,_=c.candidate_mirror_catalog(self.plan,*c.load_plan(self.plan)[1:])
        latest={"name":"fixture","body":"fixture"}
        with ExitStack() as ctx:
            cmd=ctx.enter_context(patch.object(c.subprocess,"run",side_effect=promote))
            info=ctx.enter_context(patch.object(c,"public_info",return_value=(latest,"d"*40,catalog)))
            ctx.enter_context(patch.object(c,"prepare_unchanged",return_value={}))
            ctx.enter_context(patch.object(mirror,"Client",return_value=SimpleNamespace(commit=lambda _:{"sha":"d"*40})))
            send=ctx.enter_context(patch.object(mirror,"sync",side_effect=fake_mirror))
            result=c.run(self.plan,execute=True)
            self.assertTrue(result["publicDownloadVerified"])
            self.assertEqual(result["github"]["status"],"success")
            self.assertTrue((self.workspace/"requests/homepage-closeout.json").is_file())
            if c.GITEE_ACTION in actions:
                self.assertLess(events.index("mirror"),events.index("end-closeout"))
                self.assertEqual(result["gitee"]["status"],"blocked" if mirror_blocked else "success")
            else:
                self.assertEqual(result["gitee"]["status"],"blocked");send.assert_not_called()
            # Resume after a successful public milestone never invokes a fresh
            # publish command, even if main has advanced in closeout.
            result=c.run(self.plan,execute=True)
            self.assertTrue(result["github"]["reused"]);self.assertEqual(cmd.call_count,1)
        return result

    def test_publish_mirror_parallel_and_resume(self): self.check_run([c.GITHUB_ACTION,c.GITEE_ACTION])
    def test_partial_approval_mirror_not_called(self): self.check_run([c.GITHUB_ACTION])
    def test_mirror_403_not_publication_failure(self): self.check_run([c.GITHUB_ACTION,c.GITEE_ACTION],mirror_blocked=True)

    def test_homepage_receipt_keeps_metadata_and_visual_distinct(self):
        sc=self.accepted([c.GITHUB_ACTION])
        task=c.homepage_tasks(self.plan,*c.load_plan(self.plan)[1:],sc)
        raw={"requestId":task["requestId"],"scopeId":sc["scopeId"],"productTag":sc["productTag"],
             "checks":{k:{"result":"passed","observedAt":before(1),"evidence":"Synthetic Work fixture"} for k in task["required"]}}
        file=self.root/"homepage.json";p.write(file,raw)
        self.assertFalse(c.collect_homepage(self.plan,file)["complete"])
        p.write(self.workspace/"homepage-result.json",{"status":"metadata-verified","scopeId":sc["scopeId"]})
        self.assertTrue(c.collect_homepage(self.plan,file)["complete"])
        raw["requestId"]="wrong";p.write(file,raw)
        with self.assertRaisesRegex(ValueError,"receipt differs"):c.collect_homepage(self.plan,file)

    def test_exact_closeout_source_dry_run_and_scope_guard(self):
        self.accepted([c.GITHUB_ACTION,c.GITEE_ACTION,c.SOURCE_ACTION])
        repo=self.lock["repository"];product_target="d"*40;target="e"*40
        pr={"number":2,"merged":True,"merge_commit_sha":target,
            "base":{"ref":"main","sha":product_target,"repo":{"full_name":repo}},
            "head":{"ref":"codex/closeout-v1.0.57","repo":{"full_name":repo}}}
        paths=["README.md"]
        def git(*args):
            if args[0]=="cat-file":return ""
            if args[0]=="merge-base":return product_target
            if args[0]=="diff":return "\n".join(paths)
            raise AssertionError(args)
        with patch.object(c,"public_info",return_value=({},product_target,{})),\
             patch.object(p,"gh_json",side_effect=lambda args:[{"number":2}] if "pulls?" in args[-1] else pr),\
             patch.object(f,"remote_main",return_value=target),patch.object(p,"git",side_effect=git),\
             patch.object(c,"gitee_source_sync") as sync:
            self.assertFalse(c.sync_homepage_source(self.plan)["execute"]);sync.assert_not_called()
            c.sync_homepage_source(self.plan,True);sync.assert_called_once_with(target)
            paths.append("windows-app/AIBotBridge/Program.cs")
            with self.assertRaisesRegex(ValueError,"outside approved"):c.sync_homepage_source(self.plan,True)
            self.assertEqual(sync.call_count,1)

    def test_scope_disabled_tab5_and_lease(self):
        other=dict(self.lock,slots=["tab5-first"])
        with self.assertRaisesRegex(ValueError,"TAB5"):c.native_slots(other)
        with c.run_lease(self.workspace):
            with self.assertRaisesRegex(ValueError,"holds the plan lease"):
                with c.run_lease(self.workspace):pass
        with c.run_lease(self.workspace):pass

if __name__=="__main__":unittest.main()
