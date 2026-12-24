"""Opt-in fast release contract. Uses the existing immutable candidate and promotion path.

No command here grants authorization. freeze/bind are read-only remotely; native
build performs no installation or publication. promote-set checks the live PR
and CI before any remote mutation, and the target again before publication.
"""
from __future__ import annotations

import argparse
from datetime import datetime, timezone
from contextlib import contextmanager
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import time

import ci_scope
import release_pipeline as pipeline
from component_versions import ROOT, versions, desktop_platform
from product_release import valid_product_tag, next_product_version
from artifact_names import name as artifact_name, ESP_FLASH_TEMPLATE

NATIVE_MARKERS = {
    "windows": ("LOCAL_WINDOWS_PREFLIGHT_OK ", "LOCAL_RELEASE_SNAPSHOT_OK ", "WINDOWS_INSTALLER_OK ",
                "WINDOWS_ARCHIVE_BYTES_OK ", "PUBLIC_SELF_TEST_DESKTOP_OK ", "UNPACKED_CHECK_OK", "LOCAL_WINDOWS_PACKAGE_OK "),
    "macos": ("MAC_PACKAGE_PREFLIGHT_OK ", "MAC_PACKAGE_VERIFIED ", "MAC_RELEASE_SCRATCH_CLEAN_OK ", "MAC_PACKAGE_OK "),
    "macos-source": ("DESKTOP_SOURCE_PACKAGE_OK ",),
    "esp8266": ("ESP8266_PACKAGE_OK ",),
}

def require(ok, message):
    if not ok:
        raise ValueError(message)

def utc_now():
    return datetime.now(timezone.utc).isoformat()

def parse_time(value):
    stamp = datetime.fromisoformat(value.replace("Z", "+00:00"))
    require(stamp.tzinfo is not None and stamp.utcoffset().total_seconds() == 0,
            "Use the actual UTC event timestamp")
    require(stamp <= datetime.now(timezone.utc), "Event timestamp is in the future")
    return stamp

def identity(data, field):
    return pipeline.canonical_id({k:v for k,v in data.items() if k != field})

def clean_source(source=None):
    head = pipeline.sha(pipeline.git("rev-parse", "HEAD"))
    require(source is None or source == head, "Not the exact source checkout")
    require(not pipeline.git("status", "--porcelain"), "Expected clean source checkout")
    return head

def remote_main():
    rows = pipeline.git("ls-remote", "origin", "refs/heads/main").split()
    require(len(rows) == 2 and rows[1] == "refs/heads/main", "Could not resolve remote main")
    return pipeline.sha(rows[0])

def repository_check(repository):
    require(re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+",repository),
            "Invalid repository")
    require(pipeline.git("remote", "get-url", "origin").removesuffix(".git") in
            (f"https://github.com/{repository}", f"git@github.com:{repository}"),
            "Git remote and requested repository disagree")

def checked_lock(path):
    lock = pipeline.read(path)
    require(lock.get("schemaVersion")==1 and lock.get("lockId")==identity(lock,"lockId"),
            "Release lock identity mismatch")
    require(valid_product_tag(lock["productTag"]), "Invalid frozen product version")
    pipeline.sha(lock["sourceCommit"]); pipeline.sha(lock["baseCommit"]); pipeline.sha(lock["tree"])
    parse_time(lock["requestedAt"]); parse_time(lock["frozenAt"])
    require(parse_time(lock["requestedAt"]) <= parse_time(lock["frozenAt"]), "Invalid request chronology")
    return lock

def freeze(output, repository, base, pr, product_tag, requested_at):
    require(not output.exists(), "Use a new release lock")
    repository_check(repository)
    source = clean_source()
    base = pipeline.sha(base)
    require(base == remote_main(), "Release base must be current remote main")
    require(pipeline.git("merge-base", base, source)==base and base!=source,
            "Release head must contain the frozen base")
    require(type(pr) is int and pr > 0 and valid_product_tag(product_tag), "Expected release PR and product version")
    parse_time(requested_at)
    pr_data=pipeline.gh_json(["api",f"repos/{repository}/pulls/{pr}"])
    require(pr_data["state"]=="open" and pr_data["head"]["sha"]==source and
            pr_data["base"]["sha"]==base and pr_data["base"]["ref"]=="main" and
            pr_data["base"]["repo"]["full_name"].lower()==repository.lower() and
            pr_data["head"]["repo"]["full_name"].lower()==repository.lower(),
            "Expected the exact open release PR")
    from product_promotion import product_tags, public_releases
    require(product_tag=="v"+next_product_version(product_tags()),"Frozen product version is not the next version")
    require(not any(r.get("draft") and valid_product_tag(r.get("tag_name",""))
                    for r in public_releases(repository)), "Resolve the outstanding product draft before freezing")
    # Versions and final notes are checked from the actual source tree, not from
    # a late registration or from an old build. No source files are modified.
    subprocess.run([sys.executable, str(ROOT/"scripts/check_version.py"), "--component","all"], cwd=ROOT, check=True)
    from download_catalog import load
    old = load()["downloads"]
    current = versions()
    scope = pipeline.release_scope()
    slots = sorted(k for k,row in scope["components"].items() if row["pending"])
    require(slots, "No registered pending release")
    require("tab5-first" not in slots and "tab5-upgrade" not in slots,
            "TAB5 external build requires its existing full provenance/acceptance path; fast path not enabled")
    # Require selected versions to be new, rather than reusing an already
    # published filename. The online scope is independently checked at promotion.
    require(all(current["bridge" if k in ("windows","macos") else k] != old[k]["version"] for k in slots),
            "Formal component version has not been registered")
    selected = {"bridge" if k in ("windows","macos") else k for k in slots}
    from component_versions import components
    import tempfile
    note_records={}
    with tempfile.TemporaryDirectory() as temp:
        for component in sorted(selected):
            tag = components()[component]["tagPrefix"]+current[component]
            note=Path(temp)/f"{component}.md"
            subprocess.run([sys.executable,str(ROOT/"scripts/extract_release_notes.py"),tag,
                            str(note),"--require-final"],cwd=ROOT,check=True)
            note_records[component]=pipeline.file_record(note)
    lock = {"schemaVersion":1,"repository":repository,"baseCommit":base,"sourceCommit":source,
            "tree":pipeline.git("rev-parse",source+"^{tree}"),"releasePr":pr,"productTag":product_tag,
            "versions":current,"desktopPlatform":desktop_platform(),"slots":slots,"notes":note_records,
            "requestedAt":requested_at,"frozenAt":utc_now()}
    lock["lockId"] = identity(lock,"lockId")
    pipeline.write(output,lock)
    return lock

def check_checkout(lock):
    clean_source(lock["sourceCommit"])
    require(pipeline.git("rev-parse","HEAD^{tree}")==lock["tree"] and versions()==lock["versions"] and
            desktop_platform()==lock["desktopPlatform"], "Frozen source or registered versions changed")

def markers_ok(platform, exit_code, log, source=None):
    if exit_code != 0:
        return False
    lines=log.splitlines()
    markers=NATIVE_MARKERS[platform]
    positions=[]
    for marker in markers:
        matches=[i for i,line in enumerate(lines) if (line.startswith(marker) if marker.endswith(" ") else line==marker)]
        if len(matches)!=1: return False
        positions.append(matches[0])
    if positions!=sorted(positions): return False
    if platform in ("windows","macos") and source and not lines[positions[0]].startswith(markers[0]+"source="+source+";"):
        return False
    if platform=="macos":
        return ("fixedSignatureMode=fixed" in lines[positions[0]] and "signing=certificate" in lines[positions[1]])
    return True

def expected_native_files(platform,lock):
    v=lock["versions"]
    keys={"windows":("windows","windows-zip","bridge-source"),"macos":("macos",),
          "macos-source":("bridge-source",),"esp8266":("esp8266",)}[platform]
    archives=[artifact_name(k,v["esp8266" if platform=="esp8266" else "bridge"]) for k in keys]
    if platform=="esp8266": archives.append(ESP_FLASH_TEMPLATE.format(version=v["esp8266"]))
    return {name+suffix for name in archives for suffix in ("",".sha256")}

def native(lock_path, platform, output, receipt, windows_cache=None):
    lock=checked_lock(lock_path)
    repository_check(lock["repository"])
    check_checkout(lock)
    require(not output.exists() and not receipt.exists() and receipt.suffix==".json", "Use new native output and JSON receipt paths")
    require(receipt.resolve().parent != output.resolve() and not receipt.resolve().is_relative_to(output.resolve()),
            "Keep receipts outside raw candidate output")
    expected = {"windows":"win32","macos":"darwin"}
    if platform in expected:
        require(sys.platform==expected[platform], "Actual native OS required")
    slots=lock["slots"]
    require(platform in slots or platform=="macos-source" and "macos" in slots and "windows" not in slots,
            "Platform outside locked release scope")
    script = ROOT/"scripts"
    output = output.resolve()
    commands = {
        "windows": ["powershell","-NoProfile","-File",str(script/"package_windows_local.ps1"),"-OutputDirectory",str(output)],
        "macos": ["bash",str(script/"package_macos.sh"),str(output)],
        "macos-source": [sys.executable,str(script/"package_desktop_source.py"),str(output)],
        "esp8266": [sys.executable,str(script/"package_esp8266_local.py"),str(output)],
    }
    if windows_cache:
        require(platform=="windows","Windows cache applies only to Windows packaging")
        commands["windows"] += ["-DependencyCacheDirectory",str(windows_cache.resolve())]
    env = dict(os.environ,AIBOT_RELEASE_SOURCE=lock["sourceCommit"])
    if platform == "macos":
        require(env.get("AIBOT_MAC_SIGN_MODE")=="fixed", "Fixed signature mode required")
    receipt.parent.mkdir(parents=True,exist_ok=True)
    log = receipt.with_suffix(".log")
    require(not log.exists(), "Use a new native log")
    start, tick=utc_now(),time.monotonic()
    # The log stays internal, not in a public release asset. Do not reconstruct
    # a successful stamp from stdout on a failed/aborted worker.
    with log.open("xb") as stream:
        result=subprocess.run(commands[platform],cwd=ROOT,env=env,stdout=stream,stderr=subprocess.STDOUT)
    ok=markers_ok(platform,result.returncode,log.read_text(encoding="utf-8",errors="replace"),lock["sourceCommit"])
    data={"schemaVersion":1,"lockId":lock["lockId"],"platform":platform,"sourceCommit":lock["sourceCommit"],
          "tree":lock["tree"],"versions":lock["versions"],"startedAt":start,"finishedAt":utc_now(),
          "durationSeconds":round(time.monotonic()-tick,3),"exitCode":result.returncode,
          "success":False,"log":pipeline.file_record(log),"logName":log.name}
    # Preserve the actual failure evidence even when the final marker is missing.
    pipeline.write(receipt,data)
    require(ok,"Native process failed, final marker missing/ambiguous, or fixed signing not verified; receipt retained")
    check_checkout(lock)
    files={p.name:pipeline.file_record(p) for p in output.iterdir()}
    require(set(files)==expected_native_files(platform,lock),"Native output inventory mismatch")
    pipeline.stamp(output,lock["sourceCommit"],platform)
    data.update(success=True,files=files)
    data["receiptId"]=identity(data,"receiptId")
    pipeline.write(receipt,data)
    return data

def verified_receipt(path,lock):
    data=pipeline.read(path)
    require(data.get("schemaVersion")==1 and data.get("receiptId")==identity(data,"receiptId") and
            data.get("success") is True and data.get("exitCode")==0 and
            data.get("lockId")==lock["lockId"] and data.get("sourceCommit")==lock["sourceCommit"] and
            data.get("tree")==lock["tree"] and data.get("versions")==lock["versions"], "Native receipt missing, failed or changed")
    require(data["platform"] in NATIVE_MARKERS, "Unknown native platform")
    require(set(data["files"])==expected_native_files(data["platform"],lock),"Unexpected native receipt file inventory")
    require(parse_time(lock["frozenAt"])<=parse_time(data["startedAt"])<=parse_time(data["finishedAt"]),
            "Invalid native chronology")
    log=path.parent/pipeline.safe_name(data["logName"])
    require(pipeline.file_record(log)==data["log"] and markers_ok(data["platform"],0,log.read_text(encoding="utf-8",errors="replace"),lock["sourceCommit"]),
            "Native log changed or incomplete")
    return data

def candidate_slots(candidate):
    if candidate["component"]=="bridge":
        return {"windows","macos"} if candidate["desktopPlatform"]=="all" else {candidate["desktopPlatform"]}
    if candidate["component"]=="esp8266": return {"esp8266"}
    raise ValueError("External TAB5 provenance not supported by fast path")

def bind_data(plan,data,entries,lock):
    from product_promotion import component_plan
    fast=data["fastPath"]
    paths=[(plan.parent/p).resolve() for p in fast["nativeReceipts"]]
    receipts=[verified_receipt(p,lock) for p in paths]
    slots=set(lock["slots"])
    needed=slots|({"macos-source"} if "macos" in slots and "windows" not in slots else set())
    require(len(receipts)==len(needed) and {r["platform"] for r in receipts}==needed,
            "Missing or duplicate native receipts")
    records={}
    acceptance_times=[]
    for item in entries:
        component=component_plan(item)
        c=component["candidate"]
        for check in component["acceptance"]["checks"].values():
            require("recordedAt" in check,"Fast path requires recorded acceptance timestamps")
            acceptance_times.append(parse_time(check["recordedAt"]))
        require(not component["pending"] and c["sourceCommit"]==lock["sourceCommit"] and
                c["version"]==lock["versions"][c["component"]], "Candidate source/version/acceptance mismatch")
        require(not candidate_slots(c)&set(records), "Duplicate candidate platform")
        for slot in candidate_slots(c):
            records[slot]=c["candidateId"]
        require(c["files"]["RELEASE-NOTES.md"]==lock["notes"][c["component"]], "Candidate release notes differ from frozen source")
        build=pipeline.read(item["directory"]/"BUILD.json")
        if "macos" in candidate_slots(c):
            from prepare_release_assets import mac_signing
            from artifact_names import resolve
            mac=item["directory"]/resolve(item["directory"],"macos",c["version"])
            require("certificate signed" in mac_signing(mac),"Fast path requires the actual certificate-signed Mac archive")
        require(build["componentVersions"]==lock["versions"], "Candidate registered versions mismatch")
        for name in build["packageHashes"]:
            # Every package and sidecar comes from the actual successful native
            # worker. No synthetic zip, rewritten BUILD source or guessed stamp.
            for asset in (name,name+".sha256"):
                matching=[r["files"][asset] for r in receipts if asset in r["files"]]
                require(len(matching)==1 and matching[0]==c["files"][asset],
                        "Candidate differs from successful native receipt: "+asset)
    require(set(records)==slots,"Candidate coverage differs from locked release scope")
    return {"schemaVersion":1,"lockId":lock["lockId"],"planId":pipeline.canonical_id(data),
            "candidates":records,"acceptanceRecordedAt":max(acceptance_times).isoformat(),
            "acceptances":[pipeline.file_record(item["acceptance"]) for item in entries],
            "nativeReceipts":[{"id":r["receiptId"],"platform":r["platform"],"startedAt":r["startedAt"],
                               "finishedAt":r["finishedAt"],"durationSeconds":r["durationSeconds"]} for r in receipts]}

def bind(plan):
    from product_promotion import release_entries
    plan=plan.resolve()
    data,entries=release_entries(plan)
    lock=checked_lock((plan.parent/data["fastPath"]["lock"]).resolve())
    require(data["repository"]==lock["repository"] and data.get("releasePr")==lock["releasePr"],
            "Plan differs from frozen repository or PR")
    binding=bind_data(plan,data,entries,lock)
    output=plan.parent/data["fastPath"]["binding"]
    if output.exists():
        old=pipeline.read(output)
        binding["boundAt"]=old["boundAt"]
        binding["bindingId"]=identity(binding,"bindingId")
        require(old==binding,"Binding changed; create a new candidate plan")
        return old
    binding["boundAt"]=utc_now()
    binding["bindingId"]=identity(binding,"bindingId")
    pipeline.write(output,binding)
    return binding

def verify_binding(plan,data,entries):
    plan=plan.resolve()
    lock=checked_lock((plan.parent/data["fastPath"]["lock"]).resolve())
    require(data["repository"]==lock["repository"] and data.get("releasePr")==lock["releasePr"],
            "Plan differs from frozen repository or PR")
    actual=bind_data(plan,data,entries,lock)
    stored=pipeline.read(plan.parent/data["fastPath"]["binding"])
    actual["boundAt"]=stored["boundAt"]
    parse_time(actual["boundAt"])
    actual["bindingId"]=identity(actual,"bindingId")
    require(stored==actual,
            "Candidate/acceptance/plan changed after binding")
    return lock,actual

def live_gate(lock):
    repository=lock["repository"]
    repository_check(repository)
    target=clean_source()
    before=lock["baseCommit"]; source=lock["sourceCommit"]
    require(remote_main()==target,"main moved")
    require(pipeline.git("show","-s","--format=%P",target).split()==[before,source],
            "Final main must retain the real release head and frozen base")
    require(pipeline.git("rev-parse","HEAD^{tree}")==lock["tree"]==
            pipeline.git("rev-parse",source+"^{tree}") and versions()==lock["versions"],
            "Frozen source or final merge tree changed")
    pr=pipeline.gh_json(["api",f"repos/{repository}/pulls/{lock['releasePr']}"])
    require(pr["merged"] is True and pr["state"]=="closed" and pr["merge_commit_sha"]==target and
            pr["base"]["ref"]=="main" and pr["base"]["sha"]==before and pr["head"]["sha"]==source and
            pr["base"]["repo"]["full_name"].lower()==repository.lower() and
            pr["head"]["repo"]["full_name"].lower()==repository.lower(),"GitHub PR identity mismatch")
    # Include every required native job from the actual merged diff, not just
    # platforms selected for delivery. A skipped required job is not success.
    scope=ci_scope.changed(before,target)
    required={k for k in ("windows","macos","firmware") if scope[k]}
    required|={"firmware" if k=="esp8266" else k for k in lock["slots"]}
    require(ci_scope.ancestor_native_jobs(repository,target,required) is True,
            "Missing successful recent exact-tree protected CI")
    return target

def assert_target(target):
    require(pipeline.git("rev-parse","HEAD")==target and remote_main()==target, "main moved during promotion")

class Clock:
    """Actual UTC event times and monotonic durations; retry never resets confirmation."""
    def __init__(self,path,lock,binding,confirmed_at):
        self.path=path
        self.data={"schemaVersion":1,"lockId":lock["lockId"],"bindingId":binding["bindingId"],
                   "requestedAt":lock["requestedAt"],"frozenAt":lock["frozenAt"],"boundAt":binding["boundAt"],
                   "acceptanceRecordedAt":binding["acceptanceRecordedAt"],
                   "requestToAcceptanceRecordedSeconds":(parse_time(binding["acceptanceRecordedAt"])-parse_time(lock["requestedAt"])).total_seconds(),
                   "nativeReceipts":binding["nativeReceipts"],"confirmedAt":None,"events":[]}
        if path.exists():
            stored=pipeline.read(path)
            require(stored["lockId"]==lock["lockId"] and stored["bindingId"]==binding["bindingId"],
                    "Timing record belongs to a different candidate")
            self.data=stored
        if confirmed_at:
            require(parse_time(confirmed_at)>=parse_time(lock["requestedAt"]),"Confirmation predates request")
            require(self.data["confirmedAt"] in (None,confirmed_at),"Cannot reset original confirmation time")
            self.data["confirmedAt"]=confirmed_at
        pipeline.write(path,self.data)
    def public_verified(self,published_at):
        parsed=parse_time(published_at)
        require(self.data["confirmedAt"] and parsed>=parse_time(self.data["confirmedAt"]),"Publication predates actual confirmation")
        require(self.data.get("publishedAt") in (None,published_at),"Publication timestamp changed")
        self.data["publishedAt"]=published_at
        # Preserve the first verified time, including across a closeout retry.
        if "publicDownloadVerifiedAt" not in self.data:
            self.data["publicDownloadVerifiedAt"]=utc_now()
        verified=parse_time(self.data["publicDownloadVerifiedAt"])
        self.data["confirmationToDownloadSeconds"]=(verified-parse_time(self.data["confirmedAt"])).total_seconds()
        self.data["requestToDownloadSeconds"]=(verified-parse_time(self.data["requestedAt"])).total_seconds()
        pipeline.write(self.path,self.data)
    def event(self,name,started,elapsed,status="success",**extra):
        self.data["events"].append({"stage":name,"startedAt":started,"finishedAt":utc_now(),
                                    "durationSeconds":round(elapsed,3),"status":status,**extra})
        pipeline.write(self.path,self.data)

    @contextmanager
    def stage(self,name):
        started,tick=utc_now(),time.monotonic()
        try:
            yield
        except BaseException as error:
            self.event(name,started,time.monotonic()-tick,"failed",errorClass=type(error).__name__)
            raise
        else:
            self.event(name,started,time.monotonic()-tick)

def verify_public(repository, tag, manifest, *, cli_latest=None):
    """Public (unauthenticated) Latest, actual download URLs and checksum file."""
    from download_catalog import request
    if cli_latest is None:
        with request(f"https://api.github.com/repos/{repository}/releases/latest") as response:
            latest=json.load(response)
    else:
        # Independently check the guest-facing Latest redirect even during API limits.
        latest = cli_latest
        with request(f"https://github.com/{repository}/releases/latest", "HEAD") as response:
            require(response.status == 200 and response.geturl() == f"https://github.com/{repository}/releases/tag/{tag}",
                    "Public Latest redirect differs")
    require(latest.get("tag_name")==tag and not latest.get("draft") and not latest.get("prerelease"),
            "Expected public Latest release")
    pipeline.verify_remote(latest,manifest)
    base=f"https://github.com/{repository}/releases/download/{tag}/"
    expected=manifest["SHA256SUMS.txt"]
    with request(base+"SHA256SUMS.txt") as response:
        raw=response.read(expected["bytes"]+1)
    require(len(raw)==expected["bytes"] and hashlib.sha256(raw).hexdigest()==expected["sha256"],
            "Public checksum download differs")
    def head(item):
        name,expected=item
        with request(base+pipeline.safe_name(name),"HEAD") as response:
            require(response.status==200 and response.headers.get("Content-Length")==str(expected["bytes"]),
                    "Public asset unavailable or wrong size: "+name)
    with ThreadPoolExecutor(max_workers=4) as pool:
        list(pool.map(head,manifest.items()))
    return latest["published_at"]

def verify_sites(catalog,repository,request):
    """Check both live branches in parallel, including the actual download pages."""
    from homepage_release import check_catalog
    from download_catalog import block
    import tempfile
    bases=(f"https://raw.githubusercontent.com/{repository}/main/",
           "https://gitee.com/yaoyouzhong/ai-bot/raw/main/")
    names=("download-catalog.json","README.md","README.en.md","DOWNLOADS.md","DOWNLOADS.en.md")
    def fetch(url):
        with request(url) as response:
            data=response.read(2*1024*1024+1)
        require(len(data)<=2*1024*1024,"Unexpected public homepage document size")
        return data
    with ThreadPoolExecutor(max_workers=5) as pool:
        jobs={(base,name):pool.submit(fetch,base+name) for base in bases for name in names}
        for base in bases:
            with tempfile.TemporaryDirectory() as temp:
                root=Path(temp)
                for name in names:
                    content=jobs[base,name].result()
                    require(content==jobs[bases[0],name].result(),"Site content differs: "+name)
                    (root/name).write_bytes(content)
                require(pipeline.read(root/names[0])==catalog,"Public download catalog stale")
                check_catalog(root,catalog,repository)
                for lang,readme,downloads in (("zh",names[1],names[3]),("en",names[2],names[4])):
                    expected=block(catalog,lang)
                    for name in (readme,downloads):
                        require(expected in (root/name).read_text(encoding="utf8"),"Download links stale: "+name)


def finish(plan,kind):
    """Read-only, post-public metadata checks; does not claim visual/device acceptance."""
    from product_promotion import release_entries
    from download_catalog import discover, public_releases, verify_gitee_mirror, request
    from homepage_release import latest_tag
    plan=plan.resolve()
    data,entries=release_entries(plan)
    lock,binding=verify_binding(plan,data,entries)
    clock=Clock(plan.parent/data["fastPath"]["timing"],lock,binding,None)
    require(clock.data.get("publicDownloadVerifiedAt"), "Public download not yet verified")
    with clock.stage(kind+"_metadata_verified"):
        catalog=discover(public_releases())
        require(latest_tag(catalog)==lock["productTag"],"Latest catalog no longer belongs to this release")
        if kind=="gitee":
            verify_gitee_mirror(catalog)
        else:
            # Public raw documents on both sites, rather than an unmerged local PR.
            verify_sites(catalog,lock["repository"],request)
    field=kind+"MetadataVerifiedAt"
    if field not in clock.data: clock.data[field]=utc_now()
    clock.data[kind+"RequestToMetadataSeconds"]=(parse_time(clock.data[field])-parse_time(lock["requestedAt"])).total_seconds()
    pipeline.write(clock.path,clock.data)
    return {field:clock.data[field], "metadataOnly":True,
            "remaining":"Actual mirror binary availability, visual/media/installation guide checks and device acceptance as applicable; record separately"}

def main():
    p=argparse.ArgumentParser(description=__doc__)
    sub=p.add_subparsers(dest="command",required=True)
    s=sub.add_parser("freeze"); s.add_argument("output",type=Path); s.add_argument("--repository",required=True)
    s.add_argument("--base",required=True); s.add_argument("--pr",type=int,required=True)
    s.add_argument("--product-tag",required=True); s.add_argument("--requested-at",required=True)
    s=sub.add_parser("native"); s.add_argument("lock_path",type=Path); s.add_argument("platform",choices=NATIVE_MARKERS)
    s.add_argument("output",type=Path); s.add_argument("receipt",type=Path); s.add_argument("--windows-cache",type=Path)
    s=sub.add_parser("bind"); s.add_argument("plan",type=Path)
    s=sub.add_parser("finish"); s.add_argument("plan",type=Path); s.add_argument("kind",choices=("gitee","homepage"))
    args=vars(p.parse_args()); command=args.pop("command")
    try:
        print(json.dumps({"freeze":freeze,"native":native,"bind":bind,"finish":finish}[command](**args),indent=2))
    except (ValueError,KeyError,TypeError,OSError,subprocess.SubprocessError) as error:
        print("FAST_PATH_BLOCKED: "+(str(error) if isinstance(error,ValueError) else type(error).__name__),file=sys.stderr)
        return 1
    return 0

if __name__=="__main__":
    sys.exit(main())
