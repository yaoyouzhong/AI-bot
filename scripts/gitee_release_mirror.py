"""Idempotent Gitee mirror adapter with an exact five-product-asset whitelist.

Uses documented Gitee API v5 release/attach_files operations and the existing
public download catalog. Dry run and all tests perform no remote mutations.
No credentials on argv, no credential forwarding, no DELETE or replacement.
"""
from __future__ import annotations

from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import hashlib
import json
import os
import re
import threading
import urllib.error
import urllib.parse
import urllib.request
import uuid
import time

import download_catalog as dc
import release_pipeline as p
from product_release import valid_product_tag

REPOSITORY="yaoyouzhong/ai-bot"
API="https://gitee.com/api/v5/repos/"+REPOSITORY
PUBLIC="https://gitee.com/"+REPOSITORY
MAX_ATTACHMENT=100*1024*1024

class APIError(RuntimeError):
    def __init__(self,operation,status):
        self.status=status
        super().__init__(f"Gitee {operation}: HTTP {status}" if status else f"Gitee {operation}: request interrupted")

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self,*args,**kwargs):
        return None

class Client:
    def __init__(self,execute=False):
        self.execute=execute
        self.opener=urllib.request.build_opener(NoRedirect())
        self.token=os.environ.get("GITEE_TOKEN") if execute else None
        if execute and not self.token:
            raise ValueError("Authorized Gitee token binding unavailable; stop mirror writes")
    def request(self,method,path,*,fields=None,file=None,missing=False):
        if method!="GET" and not self.execute:
            raise ValueError("Gitee dry run refuses remote writes")
        if not path.startswith("/") or ".." in path or "://" in path:
            raise ValueError("Invalid Gitee API path")
        headers={"Accept":"application/json","User-Agent":"AI-bot-release-mirror"}
        if self.token:
            headers["Authorization"]="Bearer "+self.token
        data=None
        if fields is not None:
            data=urllib.parse.urlencode({k:str(v).lower() if isinstance(v,bool) else v for k,v in fields.items()}).encode("utf-8")
            headers["Content-Type"]="application/x-www-form-urlencoded"
        elif file is not None:
            name=p.safe_name(file.name)
            if file.stat().st_size>MAX_ATTACHMENT:
                raise ValueError("Gitee attachment exceeds supported limit")
            boundary="aibot-"+uuid.uuid4().hex
            head=(f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                  f"Content-Type: application/octet-stream\r\n\r\n").encode("ascii")
            data=head+file.read_bytes()+f"\r\n--{boundary}--\r\n".encode("ascii")
            headers["Content-Type"]="multipart/form-data; boundary="+boundary
        operation=method+" "+path.split("?")[0]
        req=urllib.request.Request(API+path,data=data,headers=headers,method=method)
        try:
            with self.opener.open(req,timeout=120) as response:
                return json.load(response)
        except urllib.error.HTTPError as error:
            if missing and error.code==404:
                return None
            # Never print response bodies, headers, credentials or CDN URLs.
            raise APIError(operation,error.code) from None
        except (OSError,ValueError):
            raise APIError(operation,None) from None
    def get_release(self,tag):
        return self.request("GET","/releases/tags/"+tag,missing=True)
    def latest(self):
        return self.request("GET","/releases/latest",missing=True)
    def commit(self,ref):
        if not re.fullmatch(r"[A-Za-z0-9_.-]+",ref):
            raise ValueError("Invalid Gitee commit ref")
        return self.request("GET","/commits/"+ref,missing=True)
    def attachments(self,release_id):
        return self.request("GET",f"/releases/{int(release_id)}/attach_files")
    def create(self,tag,target,title,body):
        return self.request("POST","/releases",fields={"tag_name":tag,"target_commitish":target,
                    "name":title,"body":body,"prerelease":True})
    def upload(self,release_id,file):
        return self.request("POST",f"/releases/{int(release_id)}/attach_files",file=file)
    def promote(self,release_id,tag,target,title,body):
        return self.request("PATCH",f"/releases/{int(release_id)}",fields={"tag_name":tag,
                      "target_commitish":target,"name":title,"body":body,"prerelease":False})

def expected_assets(catalog):
    result={}
    for slot in dc.INSTALL_DOWNLOADS:
        item=catalog["downloads"][slot]
        name=p.safe_name(item["file"])
        if name in result or not 0<item["size"]<=MAX_ATTACHMENT or not re.fullmatch(r"[0-9a-f]{64}",item["sha256"]):
            raise ValueError("Invalid expected Gitee package: "+slot)
        result[name]={"bytes":item["size"],"sha256":item["sha256"],"slot":slot,"githubTag":item["tag"]}
    if len(result)!=5: raise ValueError("Expected exactly five mirrored originals")
    return result

def sums_bytes(manifest):
    return "".join(f"{r['sha256']}  {name}\n" for name,r in sorted(manifest.items())).encode("ascii")

def download_file(url,target,expected,*,request=dc.request):
    # Public downloads only. No Gitee token on CDN/redirect requests.
    temp=target.with_name(target.name+"."+uuid.uuid4().hex+".partial")
    digest=hashlib.sha256(); count=0
    try:
        with request(url) as response,temp.open("xb") as stream:
            while True:
                chunk=response.read(1024*1024)
                if not chunk: break
                count+=len(chunk)
                if count>expected["bytes"]:raise ValueError("Public download size mismatch")
                digest.update(chunk);stream.write(chunk)
        if count!=expected["bytes"] or digest.hexdigest()!=expected["sha256"]:
            raise ValueError("Public download bytes mismatch: "+target.name)
        temp.replace(target)
    finally:
        if temp.exists():temp.unlink()

def prepare(catalog,cache,local_files=None,*,slots=None,request=dc.request):
    """Read-only service operations; content-addressed cache survives retries."""
    cache=Path(cache);cache.mkdir(parents=True,exist_ok=True)
    local_files=local_files or {}
    manifest=expected_assets(catalog)
    def one(item):
        name,expected=item
        if slots is not None and expected["slot"] not in slots:return (name,None)
        target=cache/expected["sha256"]/name
        target.parent.mkdir(parents=True,exist_ok=True)
        record={k:expected[k] for k in ("bytes","sha256")}
        if target.exists():
            if p.file_record(target)!=record:raise ValueError("Existing mirror cache differs: "+name)
            return name,target
        if name in local_files:
            source=Path(local_files[name])
            if p.file_record(source)!=record:raise ValueError("Accepted original differs from public catalog: "+name)
            import shutil
            temporary=target.with_suffix(target.suffix+".partial")
            if temporary.exists():raise ValueError("Unfinished local mirror copy; inspect before retry")
            shutil.copyfile(source,temporary)
            if p.file_record(temporary)!=record:raise ValueError("Mirror copy corruption: "+name)
            temporary.replace(target)
        else:
            download_file(dc.asset_url(catalog["downloads"][expected["slot"]]),target,record,request=request)
        return name,target
    with ThreadPoolExecutor(max_workers=3) as pool:
        return {n:path for n,path in pool.map(one,manifest.items()) if path is not None}

def release_identity(tag,target,catalog):
    if not valid_product_tag(tag):raise ValueError("Invalid frozen product tag")
    p.sha(target)
    manifest=expected_assets(catalog)
    return p.canonical_id({"tag":tag,"target":target,"assets":manifest})

class ShortDownload(ValueError):
    """Fewer bytes than the frozen length. Never treat this as a valid digest."""


def verify_attachment(tag,asset,expected,*,request=dc.request):
    name=p.safe_name(asset["name"])
    url=PUBLIC+"/releases/download/"+tag+"/"+name
    if asset.get("browser_download_url")!=url or asset.get("size")!=expected["bytes"]:
        raise ValueError("Gitee attachment identity/size mismatch: "+name)
    digest=hashlib.sha256(); count=0
    # The socket timeout alone is reset by every small read. Bound the
    # sustained slow-download case too. Never promote an unverified file.
    deadline=time.monotonic()+120
    with request(url) as response:
        read=getattr(response,"read1",response.read)
        while True:
            chunk=read(256*1024)
            if time.monotonic()>deadline:
                raise TimeoutError("Gitee readback exceeded 120s: "+name)
            if not chunk:break
            count+=len(chunk)
            if count>expected["bytes"]:raise ValueError("Gitee download too large: "+name)
            digest.update(chunk)
    if count < expected["bytes"]:
        raise ShortDownload(f"Incomplete Gitee download: {name} ({count}/{expected['bytes']} bytes)")
    if digest.hexdigest()!=expected["sha256"]:
        raise ValueError("Gitee download digest mismatch: "+name)

def sync(catalog,tag,target,title,body,cache,*,local_files=None,execute=False,client=None,request=dc.request,latest_guard=None):
    """Call only after GitHub public Latest is verified and actual scope authorised."""
    from homepage_release import latest_tag
    if latest_tag(catalog)!=tag:
        raise ValueError("Gitee mirror must follow the actual GitHub public Latest catalog")
    identity=release_identity(tag,target,catalog)
    marker="<!-- aibot-gitee-mirror:"+identity+" -->"
    manifest=expected_assets(catalog)
    expected={name:{k:item[k] for k in ("bytes","sha256")} for name,item in manifest.items()}
    checksum=sums_bytes(manifest)
    expected["SHA256SUMS.txt"]={"bytes":len(checksum),"sha256":hashlib.sha256(checksum).hexdigest()}
    report={"tag":tag,"target":target,"mirrorId":identity,"expected":expected,"execute":execute}
    client=client or Client(execute=execute)
    release=client.get_release(tag)
    if not execute:
        # Dry-run checks identity and inventory only; no downloads or writes.
        report["remoteExists"]=release is not None
        report["remotePrerelease"]=None if release is None else release.get("prerelease")
        report["verifiedBytes"]=False
        if release:
            require_identity=release["tag_name"]==tag and release.get("target_commitish")==target
            rows=client.attachments(release["id"])
            by_name={a["name"]:a for a in rows}
            report["targetMatches"]=require_identity
            report["missingNames"]=sorted(set(expected)-set(by_name))
            report["unexpectedNames"]=sorted(set(by_name)-set(expected))
            report["sizeMismatches"]=sorted(n for n in set(expected)&set(by_name) if by_name[n].get("size")!=expected[n]["bytes"])
            report["duplicateNames"]=len(rows)!=len(by_name)
        return report
    def guard_latest():
        latest=client.latest()
        if latest and valid_product_tag(latest.get("tag_name","")) and tuple(map(int,latest["tag_name"][1:].split(".")))>tuple(map(int,tag[1:].split("."))):
            raise ValueError("Newer Gitee product already exists; do not promote older mirror")
        if latest_guard:latest_guard()
    guard_latest()
    commit=client.commit(target)
    if not commit or commit.get("sha")!=target:
        raise ValueError("Exact GitHub release source not mirrored to Gitee; sync repository first")
    tag_commit=client.commit(tag)
    if tag_commit is not None and tag_commit.get("sha")!=target:
        raise ValueError("Existing Gitee tag points to a different source; never move it")
    full_body=body.rstrip()+"\n\n"+marker+"\n"
    def require_identity(value):
        if not value or value["tag_name"]!=tag or value.get("target_commitish")!=target:
            raise ValueError("Gitee mirror release identity differs")
    def inventory(release_id):
        rows=client.attachments(release_id)
        if not isinstance(rows,list):raise ValueError("Invalid Gitee attachments response")
        assets={p.safe_name(asset["name"]):asset for asset in rows}
        if len(assets)!=len(rows) or set(assets)-set(expected):
            raise ValueError("Unexpected or duplicate Gitee attachment; do not replace")
        return assets
    if release is not None:
        require_identity(release)
        if not tag_commit or tag_commit.get("sha")!=target:
            raise ValueError("Existing Gitee tag source is not exact")
        assets=inventory(release["id"])
        if release.get("prerelease") is not True:
            if set(assets)!=set(expected):
                raise ValueError("Already public Gitee release is incomplete; do not change public attachment inventory")
            # Idempotent retry: verify mirror itself, no GitHub downloads, no
            # creation, no PATCH and no upload.
            with ThreadPoolExecutor(max_workers=3) as pool:
                list(pool.map(lambda item:verify_attachment(tag,item[1],expected[item[0]],request=request),assets.items()))
            report.update(remoteId=release["id"],verifiedBytes=True,public=True,reused=True)
            return report
        if marker not in (release.get("body") or ""):
            raise ValueError("Existing incomplete release lacks this exact mirror reservation")
    else:
        assets={}
    # Prepare only missing originals, verify local cache before any new create.
    slots={record["slot"] for name,record in manifest.items() if name not in assets}
    files=prepare(catalog,cache,local_files,slots=slots,request=request)
    if "SHA256SUMS.txt" not in assets:
        checksum_path=Path(cache)/expected["SHA256SUMS.txt"]["sha256"]/"SHA256SUMS.txt"
        checksum_path.parent.mkdir(parents=True,exist_ok=True)
        if checksum_path.exists() and p.file_record(checksum_path)!=expected["SHA256SUMS.txt"]:
            raise ValueError("Existing mirror checksum differs")
        if not checksum_path.exists():checksum_path.write_bytes(checksum)
        files["SHA256SUMS.txt"]=checksum_path
    if release is None:
        guard_latest()
        # On response loss, re-read same tag; never blindly create another release.
        try: client.create(tag,target,title,full_body)
        except APIError as error:
            if error.status in (401,403):raise
            if client.get_release(tag) is None:raise
        release=client.get_release(tag)
        require_identity(release)
        if release.get("prerelease") is not True or marker not in (release.get("body") or ""):
            raise ValueError("Gitee did not retain exact incomplete mirror as prerelease; stop")
    actual_tag=client.commit(tag)
    if not actual_tag or actual_tag.get("sha")!=target:
        raise ValueError("Gitee tag source is not exact")
    release_id=release["id"]
    stopped=threading.Event()
    def one(name):
        if stopped.is_set():raise ValueError("Mirror stopped after another asset failed")
        try:
            current=inventory(release_id)
            if name not in current:
                # Recheck own immutable file immediately before use.
                if p.file_record(files[name])!=expected[name]:raise ValueError("Mirror file changed: "+name)
                try:client.upload(release_id,files[name])
                except APIError as error:
                    if error.status in (401,403):raise
                    if name not in inventory(release_id):raise
                current=inventory(release_id)
            if name not in current:raise ValueError("Uploaded file not visible: "+name)
            verify_attachment(tag,current[name],expected[name],request=request)
        except Exception:
            stopped.set();raise
    # All binaries in parallel; checksum deferred until they are all verified.
    with ThreadPoolExecutor(max_workers=3) as pool:
        list(pool.map(one,sorted(manifest)))
    one("SHA256SUMS.txt")
    if set(inventory(release_id))!=set(expected):raise ValueError("Gitee mirror inventory differs after upload")
    guard_latest()
    if release.get("prerelease") is True:
        try:client.promote(release_id,tag,target,title,full_body)
        except APIError as error:
            if error.status in (401,403):raise
            actual=client.get_release(tag)
            if not actual or actual.get("prerelease") is not False:raise
    final=client.get_release(tag)
    require_identity(final)
    if final.get("prerelease") is not False:
        raise ValueError("Mirror remained incomplete")
    report.update(remoteId=release_id,verifiedBytes=True,public=True)
    return report

if __name__=="__main__":
    # Deliberately only expose read-only metadata inspection as a standalone
    # entry point. Actual mutation is invoked by scoped coordinator only.
    import argparse
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tag",required=True)
    args=parser.parse_args()
    with dc.request("https://api.github.com/repos/yaoyouzhong/AI-bot/commits/"+args.tag) as response:
        target=json.load(response)["sha"]
    public_catalog=dc.discover(dc.public_releases())
    print(json.dumps(sync(public_catalog,args.tag,target,"","",Path("."),execute=False),indent=2))
