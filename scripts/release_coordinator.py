"""One frozen fast-path plan, native request/receipt exchange, and resumable release coordination.

The host (Dot Work, authorised release owner or CI) supplies actual authorization.
The local confirmation JSON is a scope-bound receipt, NOT an authorization token.
This entry point does not dispatch Work sessions, merge PRs, install or change
credentials. External writes require --execute and actual existing permission.
"""
from __future__ import annotations
import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time

import download_catalog as dc
import gitee_release_mirror as mirror
import product_promotion as pp
import release_fastpath as f
import release_pipeline as p
from artifact_names import name as artifact_name, ESP_FLASH_TEMPLATE
from component_versions import ROOT

MERGE_ACTION="github_merge_release_pr"
GITHUB_ACTION="github_publish_and_closeout"
CLOSEOUT_ACTION="github_merge_closeout_pr"
MEDIA_ACTION="approved_media_update"
GITEE_ACTION="gitee_sync"
# A mirror Git source push is independently explicit in the same approval.
SOURCE_ACTION="gitee_source_sync"

def require(ok,message):
    if not ok:raise ValueError(message)

def key_id(data,field):
    return p.canonical_id({k:v for k,v in data.items() if k!=field})

def native_slots(lock):
    slots=set(lock["slots"])
    require(slots and slots<={"windows","macos","esp8266"},"TAB5 external provenance requires existing separate release path")
    return sorted(slots|({"macos-source"} if "macos" in slots and "windows" not in slots else set()))

def expected_candidates(lock):
    result=[]
    slots=set(lock["slots"])
    if slots&{"windows","macos"}:
        result.append({"directory":"candidates/bridge","acceptance":"acceptance/bridge.json",
                       "sourceCommit":lock["sourceCommit"],"minimalBridgeAssets":True})
    if "esp8266" in slots:
        result.append({"directory":"candidates/esp8266","acceptance":"acceptance/esp8266.json","sourceCommit":lock["sourceCommit"]})
    return result

def init(lock_file,workspace,publisher_platform,publisher_account,gitee=False,gitee_source_sync=False,media_changed=False,media_paths=None):
    require(not workspace.exists(),"Use a new coordination workspace")
    lock=f.checked_lock(lock_file)
    require(publisher_platform in ("windows","macos","cloud") and bool(publisher_account),"Expected registered publisher")
    require(not gitee_source_sync or gitee,"Repository mirror requires Gitee mirror scope")
    media_paths=sorted(set(media_paths or []))
    require(all(re.fullmatch(r"docs/assets/[A-Za-z0-9_./-]+",path) and ".." not in Path(path).parts for path in media_paths),
            "Explicit affected media paths required under docs/assets")
    require(bool(media_paths)==media_changed,"Specify affected media paths iff media is changed")
    require(not gitee or lock["repository"].lower()=="yaoyouzhong/ai-bot","Gitee adapter limited to registered project")
    workspace.mkdir(parents=True)
    p.write(workspace/"lock.json",lock)
    plan={"schemaVersion":1,"repository":lock["repository"],"releasePr":lock["releasePr"],
          "publisher":{"platform":publisher_platform,"account":publisher_account},
          "candidates":expected_candidates(lock),
          "fastPath":{"lock":"lock.json","nativeReceipts":[f"native/{n}/native.json" for n in native_slots(lock)],
                      "binding":"binding.json","timing":"timing.json"},
          "coordinator":{"schemaVersion":1,"gitee":gitee,"giteeSourceSync":gitee_source_sync,"mediaChanged":media_changed,"mediaPaths":media_paths}}
    p.write(workspace/"plan.json",plan)
    return requests(workspace/"plan.json")

def load_plan(plan):
    plan=plan.resolve();data=p.read(plan);lock=f.checked_lock(plan.parent/"lock.json")
    c=data.get("coordinator")
    require(isinstance(c,dict) and set(c)=={"schemaVersion","gitee","giteeSourceSync","mediaChanged","mediaPaths"} and
            c["schemaVersion"]==1 and all(type(c[k]) is bool for k in ("gitee","giteeSourceSync","mediaChanged")),
            "Expected immutable coordinator plan")
    require(isinstance(c["mediaPaths"],list) and bool(c["mediaPaths"])==c["mediaChanged"] and
            all(re.fullmatch(r"docs/assets/[A-Za-z0-9_./-]+",x) and ".." not in Path(x).parts for x in c["mediaPaths"]),
            "Invalid affected media paths")
    require(data["repository"]==lock["repository"] and data["releasePr"]==lock["releasePr"] and
            data["candidates"]==expected_candidates(lock),"Plan differs from lock")
    require(data["fastPath"]=={"lock":"lock.json","nativeReceipts":[f"native/{n}/native.json" for n in native_slots(lock)],
                              "binding":"binding.json","timing":"timing.json"},"Unexpected coordinator path contract")
    return plan,data,lock

def request_for(data,lock,platform):
    require(platform in native_slots(lock),"Native task outside frozen scope")
    req={"schemaVersion":1,"type":"native-package","planId":p.canonical_id(data),
         "lockId":lock["lockId"],"sourceCommit":lock["sourceCommit"],"tree":lock["tree"],
         "versions":lock["versions"],"platform":platform,
         "inputFiles":["plan.json","lock.json",f"requests/{platform}.json"],
         "workingDirectory":"clean exact source checkout; transfer and result paths outside checkout",
         "command":["python","scripts/release_coordinator.py","native-run",
                    "{TRANSFER_ROOT}/plan.json",f"{{TRANSFER_ROOT}}/requests/{platform}.json","--drop","{RESULT_ROOT}"],
         "pathBindings":{"TRANSFER_ROOT":"absolute trusted input directory outside checkout",
                         "RESULT_ROOT":"new absolute output directory outside checkout"},
         "expectedFiles":sorted(f.expected_native_files(platform,lock)),
         "returnDirectory":f"native/{platform}"}
    req["requestId"]=key_id(req,"requestId")
    return req

def requests(plan):
    plan,data,lock=load_plan(plan)
    result=[]
    for platform in native_slots(lock):
        req=request_for(data,lock,platform)
        path=plan.parent/"requests"/(platform+".json")
        if path.exists():require(p.read(path)==req,"Existing request changed")
        else:p.write(path,req)
        result.append(req)
    return {"planId":p.canonical_id(data),"requests":result,
            "handoff":"Transfer the exact three input files to the registered native Work session; return its result directory by the supported file channel. No retyping or repeated authorization."}

def native_run(plan,request,drop,windows_cache=None):
    plan,data,lock=load_plan(plan)
    req=p.read(request);expected=request_for(data,lock,req["platform"])
    require(req==expected,"Native task request identity differs")
    require(not drop.exists() and not drop.resolve().is_relative_to(ROOT.resolve()),"Use a new result directory outside source checkout")
    drop.mkdir(parents=True)
    # Bind actual process and immutable native receipt; a failed process does
    # not receive a fabricated success result.
    result={"schemaVersion":1,"requestId":req["requestId"],"planId":req["planId"],
            "lockId":req["lockId"],"sourceCommit":req["sourceCommit"],"platform":req["platform"],
            "startedAt":f.utc_now(),"status":"failed"}
    try:
        f.native(plan.parent/"lock.json",req["platform"],drop/"raw",drop/"native.json",windows_cache=windows_cache)
        receipt=f.verified_receipt(drop/"native.json",lock)
        result.update(status="success",receiptId=receipt["receiptId"],files=receipt["files"])
    except (ValueError,OSError,subprocess.SubprocessError) as error:
        result["errorClass"]=type(error).__name__
        if isinstance(error,ValueError):result["reason"]=str(error)
        # Actionable blocked message is local and sanitized by native tool.
        native_record=drop/"native.json"
        if native_record.exists():result["exitCode"]=p.read(native_record).get("exitCode")
        raise
    finally:
        result["finishedAt"]=f.utc_now()
        result["resultId"]=key_id(result,"resultId")
        p.write(drop/"result.json",result)
    return result

def verify_drop(plan,data,lock,platform,drop):
    req=request_for(data,lock,platform)
    require(not drop.is_symlink() and drop.is_dir() and
            {x.name for x in drop.iterdir()}=={"result.json","native.json","native.log","raw"} and
            all(not (drop/n).is_symlink() for n in ("result.json","native.json","native.log","raw")),
            "Missing or linked native result directory")
    result=p.read(drop/"result.json")
    require(result.get("resultId")==key_id(result,"resultId") and result.get("status")=="success" and
            all(result.get(k)==req[k] for k in ("requestId","planId","lockId","sourceCommit","platform")),
            "Native task result differs or failed: "+platform)
    receipt=f.verified_receipt(drop/"native.json",lock)
    require(receipt["platform"]==platform and receipt["receiptId"]==result["receiptId"] and
            result["files"]==receipt["files"],"Native task receipt mismatch: "+platform)
    raw=drop/"raw";stamp=raw/("BUILD-SOURCE-"+platform+".json")
    p.file_record(stamp)
    require(p.read(stamp)=={"sourceCommit":lock["sourceCommit"],"platform":platform,"files":receipt["files"]},
            "Native build stamp differs: "+platform)
    require({path.name for path in raw.iterdir()}==set(receipt["files"])|{stamp.name},"Unexpected native result inventory")
    for name,expected in receipt["files"].items():
        require(p.file_record(raw/p.safe_name(name))==expected,"Transferred native bytes differ: "+name)
    return receipt,raw

def collect_one(plan,data,lock,platform):
    return verify_drop(plan,data,lock,platform,plan.parent/"native"/platform)

def import_native(plan,platform,drop):
    """Host adapter receives a real Work result folder and imports exact bytes."""
    plan,data,lock=load_plan(plan);drop=drop.resolve()
    receipt,_=verify_drop(plan,data,lock,platform,drop)
    destination=plan.parent/"native"/platform
    if destination.exists():
        try:
            old,_=verify_drop(plan,data,lock,platform,destination)
            require(old["receiptId"]==receipt["receiptId"],"Different successful native result; use a new candidate plan")
            return {"platform":platform,"receiptId":receipt["receiptId"],"reused":True}
        except (ValueError,OSError,KeyError,TypeError):
            # Do not replace a successful result or silently adopt other bytes.
            if (destination/"result.json").exists() and p.read(destination/"result.json").get("status")=="success":
                raise
            history=plan.parent/"native-history";history.mkdir(exist_ok=True)
            destination.replace(history/(platform+"-"+str(time.time_ns())))
    destination.parent.mkdir(parents=True,exist_ok=True)
    temporary=destination.with_name(platform+"-"+str(time.time_ns())+".partial")
    shutil.copytree(drop,temporary)
    verify_drop(plan,data,lock,platform,temporary)
    temporary.replace(destination)
    return {"platform":platform,"receiptId":receipt["receiptId"],"reused":False}

def import_acceptance(plan,component,receipt):
    """Accept independently recorded per-platform check files, never synthesize passes."""
    plan,data,lock=load_plan(plan)
    item=next((e for e in data["candidates"] if Path(e["directory"]).name==component),None)
    require(item is not None,"Acceptance outside frozen scope")
    directory=plan.parent/item["directory"]
    candidate,record,_=p.readiness(directory,receipt,expected_source=lock["sourceCommit"])
    dest=plan.parent/item["acceptance"]
    if dest.exists():
        _,old,_=p.readiness(directory,dest,expected_source=lock["sourceCommit"])
        merged=dict(old,checks={**old["checks"]})
        for check,new in record["checks"].items():
            current=merged["checks"].get(check)
            if current is not None and current!=new:
                require(f.parse_time(new["recordedAt"])>f.parse_time(current["recordedAt"]),
                        "Conflicting or stale acceptance receipt")
            merged["checks"][check]=new
        if merged==old:return {"candidateId":candidate["candidateId"],"reused":True}
        require(not (plan.parent/"binding.json").exists(),"Acceptance changed after binding; do not reuse authorization")
        history=plan.parent/"acceptance-history";history.mkdir(exist_ok=True)
        p.write(history/(component+"-"+str(time.time_ns())+".json"),old)
        record=merged
    elif (plan.parent/"binding.json").exists():
        raise ValueError("Acceptance missing after prior binding")
    p.write(dest,record)
    _,_,pending=p.readiness(directory,dest,expected_source=lock["sourceCommit"])
    return {"candidateId":candidate["candidateId"],"pending":pending,"reused":False}

def assemble(plan):
    plan,data,lock=load_plan(plan);f.check_checkout(lock)
    native=[collect_one(plan,data,lock,n) for n in native_slots(lock)]
    # All identity and byte checks before copying. Never overwrite conflicting
    # work from a different source; successful transfer/assembly can resume.
    combined=plan.parent/"raw-combined";combined.mkdir(exist_ok=True)
    expected={}
    for receipt,raw in native:
        names=set(receipt["files"])|{"BUILD-SOURCE-"+receipt["platform"]+".json"}
        for name in names:
            source=raw/name;record=p.file_record(source)
            require(name not in expected or expected[name]==record,"Conflicting native package: "+name)
            expected[name]=record
            target=combined/name
            if target.exists():require(p.file_record(target)==record,"Existing combined file differs")
            else:
                temp=target.with_suffix(target.suffix+".partial")
                if temp.exists():raise ValueError("Unfinished combined copy; inspect before retry")
                shutil.copyfile(source,temp)
                require(p.file_record(temp)==record,"Combined copy mismatch")
                temp.replace(target)
    require({x.name for x in combined.iterdir()}==set(expected),"Unexpected combined inventory")
    report=[]
    for item in data["candidates"]:
        component=Path(item["directory"]).name
        platform="all" if component!="bridge" or {"windows","macos"}<=set(lock["slots"]) else next(s for s in lock["slots"] if s in ("windows","macos"))
        candidate=p.assemble(combined,plan.parent/item["directory"],component,platform,lock["sourceCommit"],require_stamps=True)
        require(candidate["files"]["RELEASE-NOTES.md"]==lock["notes"][component],"Sealed notes differ from lock")
        # Real acceptance tasks are not recorded as passed by the assembler.
        # Return exact original hashes and paths for the native host.
        request={"schemaVersion":1,"type":"candidate-acceptance","planId":p.canonical_id(data),
                 "lockId":lock["lockId"],"sourceCommit":candidate["sourceCommit"],"candidateId":candidate["candidateId"],
                 "component":component,"desktopPlatform":platform,"directory":item["directory"],
                 "acceptancePath":item["acceptance"],"requiredChecks":candidate["requiredChecks"],
                 "files":candidate["files"],
                 "instructions":"Use existing actual required checks and release_pipeline.py record with observed evidence. Return same ACCEPTANCE JSON; do not mark unexecuted checks passed."}
        request["requestId"]=key_id(request,"requestId")
        path=plan.parent/"requests"/("accept-"+component+".json")
        if path.exists():require(p.read(path)==request,"Existing acceptance request differs")
        else:p.write(path,request)
        report.append(request)
    return {"acceptanceRequests":report}

def preflight(plan):
    """Read-only remote warmup before requesting approval. Not an authorization."""
    import homepage_release as home
    plan,data,lock=load_plan(plan)
    sc,_=read_scope(plan,data,lock)
    require(GITEE_ACTION in sc["actions"],"Dual-site preparation needs Gitee scope")
    catalog,local=candidate_mirror_catalog(plan,data,lock)
    require(mirror.expected_assets(catalog)==sc["mirrorAssets"],"Mirror scope changed")
    components=[pp.component_plan(e) for e in pp.release_entries(plan)[1]]
    product=pp.render_product(data["repository"],lock["productTag"][1:],components)
    for name,heading in home.HEADINGS.items():
        block=home.render(catalog,lock["productTag"],product["body"],name,data["repository"])
        home.replace_block((ROOT/name).read_text(encoding="utf-8"),heading,block)
    with run_lease(plan.parent),ThreadPoolExecutor(max_workers=3) as pool:
        cache=pool.submit(mirror.prepare,catalog,plan.parent/"mirror-cache",local)
        latest=pool.submit(mirror.Client(True).latest)
        public=pool.submit(dc.public_releases)
        require(dc.discover(public.result())==dc.load(),"Stale download catalog")
        current=latest.result()
        if current:
            require(current["tag_name"]==home.latest_tag(dc.load()),"Check Gitee baseline before approval")
        files=cache.result()
        require(set(files)==set(sc["mirrorAssets"]),"Incomplete mirror cache")
    return {"scopeId":sc["scopeId"],"originals":sorted(files),"readOnlyRemote":True,
            "writePermissionTested":False,"limitSeconds":600}


def budget(plan,watch=False):
    """A timing report only. Recheck approval and immutable scope before polling."""
    plan,data,lock=load_plan(plan)
    sc,_=read_scope(plan,data,lock)
    approval=read_confirmation(plan,sc)
    previous=None
    while True:
        result=measure(plan.parent,sc,approval)
        if not watch or result["complete"] or result["status"]=="overdue":
            return result
        state=(result["status"],result["missing"])
        if previous!=state:
            print(json.dumps(result),file=sys.stderr,flush=True)
            previous=state
        time.sleep(1)


def measure(root,sc,approval):
    start=f.parse_time(approval["confirmedAt"])
    def read(name):
        path=root/(name+".json")
        return p.read(path) if path.exists() else {}
    timing=read("timing")
    events={}
    if timing:
        require(timing.get("bindingId")==sc["bindingId"] and timing.get("confirmedAt")==approval["confirmedAt"],
                "Timing and approval differ")
        events["github"]=timing.get("publicDownloadVerifiedAt")
    for name,state in (("gitee-result","success"),("homepage-source","synced"),
                       ("homepage-result","metadata-verified"),("homepage-visual-receipt","complete")):
        record=read(name)
        if record.get("scopeId")!=sc["scopeId"] or record.get("status")!=state:
            continue
        if name=="gitee-result":
            proof=record.get("mirror",{})
            if not (proof.get("verifiedBytes") and proof.get("public") and proof.get("tag")==sc["productTag"]):
                continue
        events[name]=record.get("recordedAt")
    required=("github","gitee-result","homepage-source","homepage-result","homepage-visual-receipt")
    missing=[k for k in required if not events.get(k)]
    times={k:(f.parse_time(v)-start).total_seconds() for k,v in events.items() if v}
    require(all(t>=0 for t in times.values()),"Evidence predates approval")
    elapsed=(f.parse_time(f.utc_now())-start).total_seconds() if missing else max(times.values())
    return {"limitSeconds":600,"seconds":elapsed,"remaining":max(0,600-elapsed),
            "confirmedAt":approval["confirmedAt"],"complete":not missing,"missing":missing,
            "secondsByEvent":times,"status":"overdue" if elapsed>600 else "complete" if not missing
            else "warning" if elapsed>=480 else "pending"}


def status(plan):
    plan,data,lock=load_plan(plan)
    native={}
    for platform in native_slots(lock):
        try:
            receipt,_=collect_one(plan,data,lock,platform);native[platform]={"ready":True,"receiptId":receipt["receiptId"]}
        except (ValueError,OSError,KeyError,TypeError) as error:
            native[platform]={"ready":False,"errorClass":type(error).__name__}
    checks={}
    for item in data["candidates"]:
        directory=plan.parent/item["directory"];acceptance=plan.parent/item["acceptance"]
        if not directory.exists():pending=["candidate-assembly"]
        elif not acceptance.exists():pending=p.verify(directory)["requiredChecks"]
        else:_,_,pending=p.readiness(directory,acceptance,expected_source=lock["sourceCommit"])
        checks[item["directory"]]=pending
    public=False
    timing=plan.parent/"timing.json"
    if timing.exists() and (plan.parent/"binding.json").exists():
        record=p.read(timing);bound=p.read(plan.parent/"binding.json")
        public=bool(record.get("publicDownloadVerifiedAt") and record.get("bindingId")==bound.get("bindingId"))
    def state(name):
        path=plan.parent/name
        return p.read(path).get("status","unknown") if path.exists() else "pending"
    return {"planId":p.canonical_id(data),"native":native,"acceptancePending":checks,
            "publicMilestoneRecorded":public,"githubStatus":state("github-result.json"),
            "mirrorStatus":state("gitee-result.json"),"homepageMetadataStatus":state("homepage-result.json"),
            "homepageVisualStatus":state("homepage-visual-receipt.json")}

def candidate_mirror_catalog(plan,data,lock):
    """Frozen exact mirror whitelist: selected accepted originals + unchanged catalog."""
    from copy import deepcopy
    catalog=deepcopy(dc.load());locals={}
    for item in data["candidates"]:
        directory=plan.parent/item["directory"]
        candidate,acceptance,pending=p.readiness(directory,plan.parent/item["acceptance"],expected_source=lock["sourceCommit"])
        require(not pending,"Mirror scope requires accepted candidate")
        c=candidate["component"];v=candidate["version"]
        for slot in f.candidate_slots(candidate):
            actual_name=(ESP_FLASH_TEMPLATE.format(version=v) if slot=="esp8266" else artifact_name(slot,v))
            require(actual_name in candidate["files"],"Expected canonical original for mirror")
            record=candidate["files"][actual_name]
            catalog["downloads"][slot]={"tag":lock["productTag"],"version":v,"file":actual_name,
                                       "size":record["bytes"],"sha256":record["sha256"]}
            locals[actual_name]=directory/actual_name
    return catalog,locals

def expected_actions(data):
    actions=[MERGE_ACTION,GITHUB_ACTION,CLOSEOUT_ACTION]
    if data["coordinator"]["mediaChanged"]:actions.append(MEDIA_ACTION)
    if data["coordinator"]["gitee"]:actions.append(GITEE_ACTION)
    if data["coordinator"]["giteeSourceSync"]:actions.append(SOURCE_ACTION)
    return actions

def scope(plan):
    plan,data,lock=load_plan(plan)
    # Existing immutable binding gate, not a new or fake acceptance.
    binding=f.bind(plan)
    catalog,_=candidate_mirror_catalog(plan,data,lock)
    actions=expected_actions(data)
    components=[pp.component_plan(e) for e in pp.release_entries(plan)[1]]
    github_assets=pp.stage_product(components,plan.parent/"scope-payload")
    result={"schemaVersion":1,"planId":p.canonical_id(data),"bindingId":binding["bindingId"],
            "repository":data["repository"],"publisher":data["publisher"],"productTag":lock["productTag"],
            "sourceCommit":lock["sourceCommit"],"tree":lock["tree"],"releasePr":lock["releasePr"],
            "actions":actions,"mediaChanged":data["coordinator"]["mediaChanged"],
            "mediaPaths":data["coordinator"]["mediaPaths"],"githubAssets":github_assets,
            "mirrorAssets":mirror.expected_assets(catalog) if GITEE_ACTION in actions else None,
            "mirrorRepository":mirror.REPOSITORY if GITEE_ACTION in actions else None,
            "githubActionMeaning":"exact product/component tags, draft creation, accepted asset upload, public release, handoff PR and GitHub closeout PR only",
            "authorizationMeaning":"Scope record only. Host must verify real existing user authorization; not a token."}
    result["scopeId"]=key_id(result,"scopeId")
    path=plan.parent/"scope.json"
    if path.exists():require(p.read(path)==result,"Frozen authorization scope changed; do not reuse prior approval")
    else:p.write(path,result)
    merge={"schemaVersion":1,"type":"protected-release-merge","scopeId":result["scopeId"],
           "planId":result["planId"],"requiredApprovedAction":MERGE_ACTION,"repository":data["repository"],
           "releasePr":lock["releasePr"],"baseCommit":lock["baseCommit"],"sourceCommit":lock["sourceCommit"],"tree":lock["tree"],
           "instructions":"Host verifies actual user approval and all protected CI/review; normal merge preserving second parent; never admin override."}
    merge["requestId"]=key_id(merge,"requestId")
    merge_path=plan.parent/"requests"/"merge-release.json"
    if merge_path.exists():require(p.read(merge_path)==merge,"Existing protected merge request differs")
    else:p.write(merge_path,merge)
    return result

def read_scope(plan,data,lock):
    _,binding=f.verify_binding(plan,data,pp.release_entries(plan)[1])
    result=p.read(plan.parent/"scope.json")
    require(result.get("scopeId")==key_id(result,"scopeId") and result.get("bindingId")==binding["bindingId"] and
            result.get("planId")==p.canonical_id(data) and result.get("repository")==lock["repository"] and
            result.get("productTag")==lock["productTag"] and result.get("tree")==lock["tree"] and
            result.get("actions")==expected_actions(data) and result.get("publisher")==data["publisher"],
            "Authorization scope differs from verified current binding")
    return result,binding

def confirmation(plan,confirmed_at,authorization_ref,actions):
    """Record a real externally supplied approval; not a new permission mechanism."""
    plan,data,lock=load_plan(plan);f.parse_time(confirmed_at)
    sc,binding=read_scope(plan,data,lock)
    require(f.parse_time(confirmed_at)>=f.parse_time(lock["requestedAt"]),"Confirmation predates release request")
    require(re.fullmatch(r"[A-Za-z0-9_.:/-]{1,200}",authorization_ref),"Use nonsecret reference to actual host user approval")
    require(set(actions)<=set(sc["actions"]) and len(actions)==len(set(actions)) and actions,"Invalid approved action scope")
    result={"schemaVersion":1,"scopeId":sc["scopeId"],"bindingId":binding["bindingId"],
            "confirmedAt":confirmed_at,"externalAuthorizationRef":authorization_ref,"actions":sorted(actions),
            "meaning":"Host-verified approval record only; does not grant permission"}
    result["confirmationId"]=key_id(result,"confirmationId")
    path=plan.parent/"confirmation.json"
    if path.exists():require(p.read(path)==result,"Do not reset or expand original authorization")
    else:p.write(path,result)
    return result

def read_confirmation(plan,sc):
    rec=p.read(plan.parent/"confirmation.json")
    require(rec.get("confirmationId")==key_id(rec,"confirmationId") and rec.get("scopeId")==sc["scopeId"] and
            rec.get("bindingId")==sc["bindingId"] and set(rec["actions"])<=set(sc["actions"]),"Approval record differs")
    f.parse_time(rec["confirmedAt"])
    return rec

def public_info(plan,data,lock,sc):
    # Public, not authenticated, GitHub current release and exact tag commit.
    base="https://api.github.com/repos/"+data["repository"]
    with dc.request(base+"/releases/latest") as response:latest=json.load(response)
    require(latest.get("tag_name")==lock["productTag"] and not latest.get("draft") and not latest.get("prerelease"),
            "Expected actual GitHub public Latest")
    with dc.request(base+"/commits/"+lock["productTag"]) as response:commit=json.load(response)
    require(commit["commit"]["tree"]["sha"]==lock["tree"] and [x["sha"] for x in commit["parents"]]==[lock["baseCommit"],lock["sourceCommit"]],
            "Public product tag differs from exact accepted merge tree")
    catalog=dc.discover(dc.public_releases())
    if sc["mirrorAssets"] is not None:
        require(mirror.expected_assets(catalog)==sc["mirrorAssets"],"Actual GitHub five-asset catalog differs from approved mirror scope")
    # Verify public release manifest with real local original bytes. Never rely
    # solely on existing timing or on a local supplied receipt.
    components=[pp.component_plan(e) for e in pp.release_entries(plan)[1]]
    payload=plan.parent/"public-verification"
    manifest=pp.stage_product(components,payload)
    require(manifest==sc["githubAssets"],"Actual public manifest differs from approved scope")
    f.verify_public(data["repository"],lock["productTag"],manifest)
    return latest,commit["sha"],catalog

def gitee_source_sync(target):
    """Only a configured normal git remote, exact target, fast-forward only.
    Caller must have explicit existing SOURCE_ACTION approval, actual git
    credentials, and an already checked exact source object.
    """
    try:remote=p.git("remote","get-url","gitee").removesuffix(".git")
    except subprocess.CalledProcessError:raise ValueError("Existing authorised Gitee git remote unavailable; use the registered mirror session") from None
    require(remote in ("https://gitee.com/"+mirror.REPOSITORY,"git@gitee.com:"+mirror.REPOSITORY),
            "Configure the normal authorized Gitee remote; no credentials in URL")
    p.sha(target)
    p.git("cat-file","-e",target+"^{commit}")
    rows=p.git("ls-remote","gitee","refs/heads/main").split()
    require(len(rows)==2 and rows[1]=="refs/heads/main","Expected existing Gitee main")
    current=p.sha(rows[0])
    # Does not fetch or create a branch if history isn't present. Normal
    # supported git push refuses any non-fast-forward; no --force.
    try:p.git("cat-file","-e",current+"^{commit}")
    except subprocess.CalledProcessError:
        subprocess.run(["git","fetch","--no-tags","gitee","refs/heads/main"],cwd=ROOT,check=True)
    require(p.git("merge-base",current,target)==current,"Gitee main diverged; stop repository mirror")
    if current!=target:
        subprocess.run(["git","push","gitee",target+":refs/heads/main"],cwd=ROOT,check=True)
    require(p.git("ls-remote","gitee","refs/heads/main").split()[0]==target,"Gitee source sync not confirmed")

def prepare_unchanged(plan):
    plan,data,lock=load_plan(plan)
    require(data["coordinator"]["gitee"],"No Gitee scope")
    slots=set(dc.INSTALL_DOWNLOADS)-set(lock["slots"])
    catalog=dc.load()
    files=mirror.prepare(catalog,plan.parent/"mirror-cache",slots=slots)
    return {"readOnlyRemote":True,"verifiedLocalFiles":sorted(files)}

def write_result(root,name,status,extra=None):
    record={"schemaVersion":1,"status":status,"recordedAt":f.utc_now(),**(extra or {})}
    p.write(root/name,record)
    return record

def homepage_tasks(plan,data,lock,sc):
    # Existing closeout code creates actual PR; Dot owns protected review/merge
    # and authentic rendering/device sessions. Machine-readable handoff only.
    task={"schemaVersion":1,"planId":sc["planId"],"scopeId":sc["scopeId"],"productTag":lock["productTag"],
          "type":"release-closeout","required":["GitHub public download and merged closeout PR",
                "dual-site README/download-catalog/installation guidance actual rendering",
                "affected screenshot/video verification" if data["coordinator"]["mediaChanged"] else "accurate existing screenshot/video reuse decision"],
          "mediaChanged":data["coordinator"]["mediaChanged"],"mediaPaths":data["coordinator"]["mediaPaths"],
          "requiredApprovedActions":[CLOSEOUT_ACTION]+([MEDIA_ACTION] if data["coordinator"]["mediaChanged"] else []),
          "nonblockingForPublicDownload":True,
          "closeoutBranch":"codex/closeout-"+lock["productTag"],
          "resultPath":"homepage-visual-receipt.json",
          "mirrorSourceCommand":["python","scripts/release_coordinator.py","sync-homepage-source","plan.json","--execute"] if data["coordinator"]["giteeSourceSync"] else None,
          "metadataCommand":["python","scripts/release_coordinator.py","verify-homepage","plan.json"]}
    task["requestId"]=key_id(task,"requestId")
    path=plan.parent/"requests"/"homepage-closeout.json"
    if path.exists():require(p.read(path)==task,"Existing closeout request differs")
    else:p.write(path,task)
    return task

@contextmanager
def run_lease(root):
    # OS-owned lock, released even on process crash. No stale PID override,
    # and no need to ask a user to remove a lock after an interrupted run.
    with (root/"coordinator.lock").open("a+b") as handle:
        handle.seek(0,2)
        if handle.tell()==0:handle.write(b"\0");handle.flush()
        handle.seek(0)
        if os.name=="nt":
            import msvcrt
            try:msvcrt.locking(handle.fileno(),msvcrt.LK_NBLCK,1)
            except OSError:raise ValueError("Another coordinator run holds the plan lease") from None
        else:
            import fcntl
            try:fcntl.flock(handle.fileno(),fcntl.LOCK_EX|fcntl.LOCK_NB)
            except OSError:raise ValueError("Another coordinator run holds the plan lease") from None
        try:yield
        finally:
            if os.name=="nt":
                handle.seek(0);msvcrt.locking(handle.fileno(),msvcrt.LK_UNLCK,1)
            else:fcntl.flock(handle.fileno(),fcntl.LOCK_UN)

def run(plan,execute=False):
    plan,data,lock=load_plan(plan);sc,binding=read_scope(plan,data,lock)
    if not execute:
        return {"execute":False,"scope":sc,"status":status(plan),
                "writes":"none; run --execute only inside actual authorised host session"}
    approval=read_confirmation(plan,sc)
    require(GITHUB_ACTION in approval["actions"],"GitHub publication actions not approved")
    root=plan.parent;timing=root/"timing.json"
    # No duplicate live mutation from the same local plan, even on retries.
    with run_lease(root):
        def verified_milestone():
            if not timing.exists():return False
            record=p.read(timing)
            return bool(record.get("publicDownloadVerifiedAt") and record.get("bindingId")==binding["bindingId"] and
                        record.get("confirmedAt")==approval["confirmedAt"])
        def publish():
            log=root/("promote-"+str(time.time_ns())+".log")
            cmd=[sys.executable,str(ROOT/"scripts/release_pipeline.py"),"promote-set",str(plan),
                 "--execute","--publish","--commit-closeout","--confirmed-at",approval["confirmedAt"]]
            with log.open("xb") as stream:
                result=subprocess.run(cmd,cwd=ROOT,stdout=stream,stderr=subprocess.STDOUT)
            return write_result(root,"github-result.json","success" if result.returncode==0 else "failed",
                                {"exitCode":result.returncode,"publicMilestone":verified_milestone(),"log":p.file_record(log),"logName":log.name})
        cache_future=None
        def mirror_worker():
            if not data["coordinator"]["gitee"]:return write_result(root,"gitee-result.json","not-requested")
            if GITEE_ACTION not in approval["actions"]:return write_result(root,"gitee-result.json","blocked",{"reason":"Gitee action not approved"})
            try:
                if cache_future:
                    try:cache_future.result()
                    except (ValueError,OSError,subprocess.SubprocessError):
                        # Retry missing cache using actual public catalog; this
                        # is optional mirror preparation, never a GH blocker.
                        pass
                latest,target,catalog=public_info(plan,data,lock,sc)
                client=mirror.Client(execute=True)
                if not client.commit(target):
                    require(SOURCE_ACTION in approval["actions"],"Exact source not mirrored; Gitee repository sync not in approved scope")
                    gitee_source_sync(target)
                _,locals=candidate_mirror_catalog(plan,data,lock)
                def guard():
                    with dc.request("https://api.github.com/repos/"+data["repository"]+"/releases/latest") as response:
                        require(json.load(response).get("tag_name")==lock["productTag"],"GitHub Latest changed during mirror")
                result=mirror.sync(catalog,lock["productTag"],target,latest["name"],latest.get("body") or "",
                     root/"mirror-cache",local_files=locals,execute=True,client=client,latest_guard=guard)
                return write_result(root,"gitee-result.json","success",{"scopeId":sc["scopeId"],"mirror":result,"verifiedAt":f.utc_now()})
            except (ValueError,OSError,KeyError,TypeError,subprocess.SubprocessError,mirror.APIError) as error:
                return write_result(root,"gitee-result.json","blocked",{"errorClass":type(error).__name__,
                                    "reason":str(error) if isinstance(error,(ValueError,mirror.APIError)) else type(error).__name__})
        # Actual optional cache read starts independently of public promotion.
        # No early mirror mutation. Receipt and log remain internal.
        with ThreadPoolExecutor(max_workers=3) as pool:
            if GITEE_ACTION in approval["actions"] and not verified_milestone():
                cache_future=pool.submit(prepare_unchanged,plan)
            # Resume after known publication: don't re-publish or require main
            # still equals the old source; read actual public identity first.
            if verified_milestone():
                public_info(plan,data,lock,sc)
                previous=root/"github-result.json"
                old=p.read(previous) if previous.exists() else {}
                if old.get("status")=="success" and old.get("publicMilestone"):
                    gh={**old,"reused":True};publish_future=None
                else:
                    def closeout_retry():
                        try:
                            value=p.closeout(repository=data["repository"],commit=True,product_tag=lock["productTag"])
                            return write_result(root,"github-result.json","success",{"publicMilestone":True,"closeout":value})
                        except (ValueError,OSError,subprocess.SubprocessError) as error:
                            return write_result(root,"github-result.json","failed",{"publicMilestone":True,"errorClass":type(error).__name__})
                    publish_future=pool.submit(closeout_retry);gh=None
            else:
                publish_future=pool.submit(publish);gh=None
            while publish_future and not publish_future.done() and not verified_milestone():
                time.sleep(.2)
            if verified_milestone():
                mirror_future=pool.submit(mirror_worker)
                task=homepage_tasks(plan,data,lock,sc)
            else:
                mirror_future=None;task=None
            if publish_future:gh=publish_future.result()
            # Catch a milestone written just before child completion.
            if not mirror_future and verified_milestone():
                mirror_future=pool.submit(mirror_worker);task=homepage_tasks(plan,data,lock,sc)
            result=mirror_future.result() if mirror_future else {"status":"blocked","reason":"No verified public download"}
        return {"budget":measure(root,sc,approval),"github":gh,"publicDownloadVerified":verified_milestone(),"gitee":result,
                "homepageRequest":task,"confirmationId":approval["confirmationId"],
                "status":"public; follow-up retained" if verified_milestone() else "blocked-before-public"}

def sync_homepage_source(plan,execute=False):
    """Fast-forward exact, already merged version-specific closeout only."""
    import urllib.parse
    plan,data,lock=load_plan(plan);sc,binding=read_scope(plan,data,lock)
    require(data["coordinator"]["giteeSourceSync"],"No approved repository mirror scope in plan")
    if execute:
        approval=read_confirmation(plan,sc)
        require(SOURCE_ACTION in approval["actions"],"Repository mirror action not approved")
    _,product_target,_=public_info(plan,data,lock,sc)
    repo=data["repository"];owner=repo.split("/")[0];branch="codex/closeout-"+lock["productTag"]
    query=urllib.parse.urlencode({"state":"closed","head":owner+":"+branch,"base":"main","per_page":100})
    rows=p.gh_json(["api",f"repos/{repo}/pulls?"+query])
    require(isinstance(rows,list) and len(rows)==1,"Expected one version-specific closed closeout PR")
    actual=p.gh_json(["api",f"repos/{repo}/pulls/{rows[0]['number']}"])
    require(actual.get("merged") is True and actual["base"]["ref"]=="main" and
            actual["base"]["repo"]["full_name"].lower()==repo.lower() and
            actual["head"]["repo"]["full_name"].lower()==repo.lower() and actual["head"]["ref"]==branch and
            actual["base"]["sha"]==product_target,
            "Closeout merge is not the exact release follow-up; do not mirror unrelated commits")
    target=p.sha(actual["merge_commit_sha"])
    require(f.remote_main()==target,"GitHub main has advanced beyond exact closeout")
    try:p.git("cat-file","-e",target+"^{commit}")
    except subprocess.CalledProcessError:
        subprocess.run(["git","fetch","--no-tags","origin","refs/heads/main"],cwd=ROOT,check=True)
    require(p.git("merge-base",product_target,target)==product_target,"Closeout ancestry differs")
    # Exact named metadata plus explicit affected media paths; never sync
    # product code, unknown docs or unrelated assets as release closeout.
    allowed={"README.md","README.en.md","DOWNLOADS.md","DOWNLOADS.en.md","download-catalog.json","update-index.json",
             "docs/COMPONENT-VERSIONS.md","docs/FEATURES.zh.md","docs/FEATURES.en.md",
             "docs/FIRST-INSTALL.zh.md","docs/FIRST-INSTALL.en.md","docs/INSTALL.zh.md","docs/INSTALL.en.md",
             "docs/SCREENSHOTS.md","docs/UPDATES.md","docs/QUICKSTART.en.md"}
    if sc["mediaChanged"]:allowed|=set(sc["mediaPaths"])|{"licenses/materials.json"}
    paths=set(p.git("diff","--name-only",product_target,target).splitlines())
    require(paths and paths<=allowed,"Closeout changed files outside approved homepage/media scope")
    if execute:
        with run_lease(plan.parent):
            gitee_source_sync(target)
            write_result(plan.parent,"homepage-source.json","synced",
                         {"scopeId":sc["scopeId"],"sourceCommit":target,"releaseCommit":product_target})
    return {"execute":execute,"sourceCommit":target,"releaseCommit":product_target,"paths":sorted(paths),
            "repository":mirror.REPOSITORY,"closeoutPr":actual["number"]}

def verify_homepage(plan):
    plan,data,lock=load_plan(plan);sc,binding=read_scope(plan,data,lock)
    # Actual public metadata, never a fabricated media/visual pass. Serialize
    # the existing shared timing writer against the live coordinator run.
    with run_lease(plan.parent):
        record=f.finish(plan,"homepage")
        return write_result(plan.parent,"homepage-result.json","metadata-verified",{"scopeId":sc["scopeId"],**record})

def collect_homepage(plan,receipt):
    plan,data,lock=load_plan(plan);sc,binding=read_scope(plan,data,lock)
    task=homepage_tasks(plan,data,lock,sc)
    result=p.read(receipt)
    require(result.get("requestId")==task["requestId"] and result.get("scopeId")==sc["scopeId"] and
            result.get("productTag")==lock["productTag"],"Closeout receipt differs from scoped request")
    checks=result.get("checks",{})
    require(set(checks)==set(task["required"]),"Closeout receipt does not cover all required checks")
    for name,item in checks.items():
        require(item.get("result") in ("passed","reused","failed","blocked") and bool(item.get("evidence","").strip()),
                "Missing actual closeout evidence")
        f.parse_time(item["observedAt"])
        if item["result"]=="reused":
            require(not data["coordinator"]["mediaChanged"] and "reuse" in name and bool(item.get("reason","").strip()),
                    "Changed media cannot use the unchanged-media receipt")
    # This verifies the envelope and metadata receipt, not the truth of
    # a screenshot/video claim. The actual Work session supplies its evidence.
    metadata=plan.parent/"homepage-result.json"
    metadata_ok=metadata.exists() and p.read(metadata).get("scopeId")==sc["scopeId"] and p.read(metadata).get("status")=="metadata-verified"
    ready=metadata_ok and all(x["result"] in ("passed","reused") for x in checks.values())
    record={"scopeId":sc["scopeId"],"requestId":task["requestId"],"result":result,
            "metadataVerified":metadata_ok,"externalVisualEvidenceRecorded":True,"complete":ready}
    return write_result(plan.parent,"homepage-visual-receipt.json","complete" if ready else "pending",record)

def main():
    parser=argparse.ArgumentParser(description=__doc__);sub=parser.add_subparsers(dest="command",required=True)
    q=sub.add_parser("init");q.add_argument("lock_file",type=Path);q.add_argument("workspace",type=Path)
    q.add_argument("--publisher-platform",required=True);q.add_argument("--publisher-account",required=True)
    q.add_argument("--gitee",action="store_true");q.add_argument("--gitee-source-sync",action="store_true");q.add_argument("--media-changed",action="store_true");q.add_argument("--media-path",dest="media_paths",action="append")
    for cmd in ("budget","preflight","requests","assemble","status","scope","prepare-unchanged","run","verify-homepage","sync-homepage-source"):
        q=sub.add_parser(cmd);q.add_argument("plan",type=Path)
        if cmd=="budget":q.add_argument("--watch",action="store_true")
        if cmd in ("run","sync-homepage-source"):q.add_argument("--execute",action="store_true")
    q=sub.add_parser("collect-homepage");q.add_argument("plan",type=Path);q.add_argument("receipt",type=Path)
    q=sub.add_parser("import-native");q.add_argument("plan",type=Path);q.add_argument("platform");q.add_argument("drop",type=Path)
    q=sub.add_parser("import-acceptance");q.add_argument("plan",type=Path);q.add_argument("component");q.add_argument("receipt",type=Path)
    q=sub.add_parser("native-run");q.add_argument("plan",type=Path);q.add_argument("request",type=Path);q.add_argument("--drop",type=Path,required=True)
    q.add_argument("--windows-cache",type=Path)
    q=sub.add_parser("confirmation");q.add_argument("plan",type=Path);q.add_argument("--confirmed-at",required=True)
    q.add_argument("--authorization-ref",required=True);q.add_argument("--actions",nargs="+",required=True)
    args=vars(parser.parse_args());cmd=args.pop("command")
    handlers={"budget":budget,"preflight":preflight,"init":init,"requests":requests,"assemble":assemble,"status":status,"scope":scope,
              "prepare-unchanged":prepare_unchanged,"run":run,"native-run":native_run,"confirmation":confirmation,
              "verify-homepage":verify_homepage,"collect-homepage":collect_homepage,
              "import-native":import_native,"import-acceptance":import_acceptance,"sync-homepage-source":sync_homepage_source}
    try:
        result=handlers[cmd](**args)
        print(json.dumps(result,ensure_ascii=False,indent=2))
        if cmd=="budget" and result["status"]!="complete":return 2 if result["status"]=="overdue" else 1
        if cmd=="run" and args.get("execute") and not result["publicDownloadVerified"]:return 1
    except (ValueError,OSError,KeyError,TypeError,subprocess.SubprocessError,mirror.APIError) as error:
        print("COORDINATOR_BLOCKED: "+(str(error) if isinstance(error,(ValueError,mirror.APIError)) else type(error).__name__),file=sys.stderr);return 1
    return 0
if __name__=="__main__":sys.exit(main())
