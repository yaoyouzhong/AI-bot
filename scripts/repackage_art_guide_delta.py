"""Repackage one verified full gallery after a reviewed text-only change.

Never install or publish. Keep the original standard previews and HD source
bytes, and use the production guide validator on the installed pack's rows.
"""
import argparse
import copy
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import stat
import subprocess
import zipfile

from artifact_names import name as artifact_name
from package_daily_art import ROOT, encode, select_guides

MAX_FILE = 2 * 1024**3
MAX_HD = 16 * 1024**3
GUIDES = "guides.zh.json"


def require(ok, message):
    if not ok:
        raise ValueError(message)


def hash_file(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def safe_name(name):
    p = PurePosixPath(name)
    require(name and not p.is_absolute() and p.as_posix() == name and len(name) <= 240
            and all(x not in (".", "..") and not x.endswith((" ", "."))
                    and not re.search(r'[\\:<>"|?*\x00-\x1f]', x)
                    and not re.match(r"(?i)^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\.|$)", x)
                    for x in p.parts), "Unsafe package path")
    return p


def file_at(root, name):
    p = root.joinpath(*safe_name(name).parts)
    require(p.is_file() and root in p.resolve().parents and not p.is_symlink(), "Missing or unsafe package member: " + name)
    require(p.stat().st_size <= MAX_FILE, "Package member too large: " + name)
    return p


def valid_hashes(hashes):
    require(isinstance(hashes, dict) and len({n.casefold() for n in hashes}) == len(hashes),
            "Duplicate package path")
    for n, h in hashes.items():
        safe_name(n)
        require(isinstance(h, str) and re.fullmatch("[0-9a-fA-F]{64}", h), "Invalid member checksum")


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def verify_directory(root, hashes):
    valid_hashes(hashes)
    for name, sha in hashes.items():
        require(hash_file(file_at(root, name)) == sha.lower(), "Source checksum mismatch: " + name)


def verify_zip(path, hashes, prefix="", extra=()):
    with zipfile.ZipFile(path) as z:
        entries = z.infolist()
        names = [x.filename for x in entries]
        require(len(names) == len(set(n.casefold() for n in names)) and
                set(names) == {prefix+n for n in hashes} | set(extra), "Archive inventory mismatch")
        for entry in entries:
            require(not entry.is_dir() and not stat.S_ISLNK(entry.external_attr >> 16)
                    and entry.file_size <= MAX_FILE, "Invalid archive member")
        for n, sha in hashes.items():
            with z.open(prefix+n) as f:
                require(hashlib.file_digest(f, "sha256").hexdigest() == sha.lower(), "Archive member mismatch: " + n)


def stream_member(z, name, path, expected):
    h = hashlib.sha256()
    with path.open("rb") as src, z.open(name,"w",force_zip64=True) as dst:
        while data := src.read(1024*1024):
            h.update(data)
            dst.write(data)
    require(h.hexdigest() == expected.lower(), "Source changed during packaging: " + name)


def guide_delta(old_doc, new_doc, old_pack, works, old_version, version, category, expected_changes, annual_ids):
    def by_id(d):
        rows = d["works"]
        result = {w["id"]:w for w in rows}
        require(len(result) == len(rows), "Duplicate guide identities")
        return result
    before, after, packed = map(by_id, (old_doc, new_doc, old_pack))
    require(before.keys() == after.keys() and set(packed) == {w["id"] for w in works}, "Guide inventory changed")
    changes = {k for k in before if before[k] != after[k]}
    require(len(changes) == expected_changes and changes <= packed.keys() and not changes & annual_ids,
            "Unexpected changed work count or annual scope")
    affected = [w for w in works if w["id"] in changes]
    require(all(w["category"] == category for w in affected), "Another category changed")
    old_selected = by_id(select_guides(old_doc, affected, old_version))
    new_selected = by_id(select_guides(new_doc, affected, version))
    result = copy.deepcopy(old_pack)
    result["edition"] = "pack-" + version
    for row in result["works"]:
        k = row["id"]
        if k not in changes:
            continue
        fields = {name for name in before[k].keys() | after[k].keys()
                  if before[k].get(name) != after[k].get(name)}
        require(fields <= {"transcription","sources","overview","research"}, "Unexpected guide edit")
        require(before[k]["transcription"]["status"] == "not_available" and
                after[k]["transcription"]["status"] in ("source_verified","reference_verified"), "Unexpected review transition")
        for field in fields & {"transcription","sources","overview"}:
            require(row.get(field) == old_selected[k].get(field), "Installed guide differs from reviewed baseline: " + k + "/" + field)
            row[field] = copy.deepcopy(new_selected[k][field])
    # Validate every original installed row and the complete resulting library,
    # including the 62 annual-only rows. Do not weaken the looking evidence rule.
    select_guides(old_pack, works, old_version)
    select_guides(result, works, version)
    require(sum(a != b for a,b in zip(old_pack["works"],result["works"])) == expected_changes,
            "Text delta count differs")
    return result


def standard(args, output):
    root = args.old_standard.resolve()
    manifest = read_json(file_at(root,"PACK.json"))
    require(manifest["schemaVersion"] == 2 and manifest["version"] == args.old_version
            and manifest["category"] == args.category and manifest.get("collection") == "full"
            and manifest["works"] == args.expected_works and manifest["frames"] == args.expected_frames,
            "Installed standard identity differs")
    require(tuple(map(int,args.version.split("."))) > tuple(map(int,args.old_version.split("."))), "Version must increase")
    hashes = manifest["files"]
    require("PACK.json" not in hashes and GUIDES in hashes and "annual-index.json" in hashes,"Invalid standard manifest")
    verify_directory(root, hashes)
    works = read_json(file_at(root,"catalog.json"))
    frame_names = [f for w in works for f in w["frames"] + w["portraitFrames"]]
    require(len(works) == args.expected_works and len(frame_names) == len(set(frame_names)) == args.expected_frames
            and all(w["category"] == args.category for w in works) and set(frame_names) <= hashes.keys(),
            "Standard frame or category identity differs")
    annual = read_json(file_at(root,"annual-index.json"))
    require(annual["schema"]==1 and annual["category"]==args.category
            and len(annual["ids"])==len(set(annual["ids"])) and set(annual["ids"]) <= {w["id"] for w in works},
            "Annual index differs")
    old_doc=json.loads(subprocess.check_output(["git","show",args.base_ref+":docs/art-guides/catalog.zh.json"],cwd=ROOT))
    new_doc=read_json(args.catalog)
    result=guide_delta(old_doc,new_doc,read_json(file_at(root,GUIDES)),works,args.old_version,
                       args.version,args.category,args.expected_changes,set(annual["ids"]))
    guide_bytes=encode(result)
    require(len(guide_bytes)<=8*1024*1024,"Guide package exceeds limit")
    updates={GUIDES:guide_bytes}
    if "README.md" in hashes:
        previous=file_at(root,"README.md").read_bytes()
        changed=previous.replace(args.old_version.encode(),args.version.encode())
        if previous!=changed:
            updates["README.md"]=changed
    new_manifest=copy.deepcopy(manifest)
    new_manifest["version"]=args.version
    new_manifest["files"].update({n:hashlib.sha256(b).hexdigest() for n,b in updates.items()})
    target=output/artifact_name(args.category,args.version)
    if args.new_standard:
        target=args.new_standard.resolve()
        require(hash_file(target)==args.new_standard_sha.lower(),"New standard ZIP checksum differs")
        with zipfile.ZipFile(target) as z:
            supplied=json.loads(z.read("PACK.json"))
            require({k:v for k,v in supplied.items() if k!="files"}==
                    {k:v for k,v in new_manifest.items() if k!="files"} and
                    supplied["files"].keys()==hashes.keys(),"New standard manifest identity differs")
            require(all(supplied["files"][n]==h for n,h in hashes.items() if n not in updates),
                    "New standard changed an unaffected member")
            require(json.loads(z.read(GUIDES))==result,"New standard guide rows differ")
            if "README.md" in updates:
                require(z.read("README.md") in (updates["README.md"],file_at(root,"README.md").read_bytes()),"Unexpected README change")
            new_manifest=supplied
    else:
        with zipfile.ZipFile(target,"x",compression=zipfile.ZIP_STORED,allowZip64=True) as z:
            z.writestr("PACK.json",encode(new_manifest))
            for n,h in hashes.items():
                if n in updates:
                    z.writestr(n,updates[n])
                else:
                    stream_member(z,n,file_at(root,n),h)
    verify_zip(target,new_manifest["files"],extra=("PACK.json",))
    with zipfile.ZipFile(target) as z:
        require(json.loads(z.read(GUIDES))==result, "New standard rows differ")
    return target,new_manifest,works,manifest


def hd(args, output, standard_zip, manifest, works, verified_old_standard):
    root=args.old_hd.resolve()
    lines=file_at(root,"SHA256SUMS.txt").read_text(encoding="utf-8-sig").splitlines()
    hashes={}
    for line in lines:
        require(re.fullmatch(r"[0-9a-fA-F]{64}  .+",line) and line[66:] not in hashes,"Bad HD checksum listing")
        hashes[line[66:]]=line[:64]
    require("desktop-originals.json" not in hashes and "SHA256SUMS.txt" not in hashes
            and {"standard.zip","catalog.json","desktop-index.relative.json"} <= hashes.keys(),
            "HD must be the verified portable complete-pack contents, not a local absolute-path index")
    # The production importer removes the verified embedded archive after
    # installation. In that layout, authenticate all retained HD members and
    # compare the HD preview mapping against the separately verified standard
    # source. Do not claim the removed archive's original ZIP hash was checked.
    embedded = root / "standard.zip"
    has_embedded = embedded.exists() or embedded.is_symlink()
    if has_embedded:
        verify_directory(root, hashes)
        with zipfile.ZipFile(file_at(root,"standard.zip")) as z:
            old_manifest=json.loads(z.read("PACK.json"))
    else:
        require((root / "standard").is_dir() and (root / "desktop-originals.json").is_file(),
                "Missing embedded standard in a non-installed HD directory")
        verify_directory(root,{n:h for n,h in hashes.items() if n!="standard.zip"})
        old_manifest=verified_old_standard
        print("Installed HD: removed archive unavailable; retained HD files and independently verified standard mapping checked")
    catalog=read_json(file_at(root,"catalog.json"))
    require(catalog["schema"]==1 and catalog["category"]==args.category
            and len(catalog["works"])==len(works),"HD category or work count differs")
    old_edition=catalog["edition"]
    edition_version=old_edition.removesuffix("-full")
    suffix="-full" if old_edition.endswith("-full") else ""
    artifact_name(args.category+"-hd",edition_version)
    require(tuple(map(int,args.version.split("."))) > tuple(map(int,edition_version.split("."))),"HD version must increase")
    # The embedded old standard may have an earlier text edition, but must
    # carry the identical works and preview hashes.
    require(old_manifest["category"]==args.category and old_manifest.get("collection")=="full"
            and old_manifest["works"]==len(works),"Old embedded standard mismatch")
    require(all(old_manifest["files"].get(f)==manifest["files"][f]
                for w in works for f in w["frames"]+w["portraitFrames"]),"Embedded standard preview hash differs")
    frames={f:(w["id"],w["workId"]) for w in works for f in w["frames"]}
    require({w["id"]:w["workId"] for w in catalog["works"]}=={w["id"]:w["workId"] for w in works},"HD identity mismatch")
    index=read_json(file_at(root,"desktop-index.relative.json"))
    require(index["schema"]==1 and len(index["pages"])==len(frames),"HD index page count mismatch")
    for source in index["sources"].values():
        require(source["path"] in hashes and source["sha256"].lower()==hashes[source["path"]].lower(),"HD source index checksum mismatch")
    seen=set()
    for p in index["pages"]:
        f=p["frame"]
        require(p["category"]==args.category and f not in seen and frames.get(f)==(p["id"],p["workId"])
                and p["previewSha256"].lower()==manifest["files"][f].lower()
                and p["previewSha256"].lower()==old_manifest["files"][f].lower()
                and all(part["source"] in index["sources"] for part in p["parts"]),
                "HD page differs from verified standard preview")
        seen.add(f)
    require(seen==frames.keys(),"Incomplete HD mapping")
    catalog["edition"]=args.version+suffix
    updates={"catalog.json":encode(catalog)}
    if "README.md" in hashes:
        raw=file_at(root,"README.md").read_bytes()
        versions=sorted({old_edition.encode(),old_manifest["version"].encode()},key=len,reverse=True)
        updates["README.md"]=re.sub(b"|".join(re.escape(x) for x in versions),lambda m: (args.version+suffix).encode() if m.group()==old_edition.encode() else args.version.encode(),raw)
    new_hashes=dict(hashes)
    new_hashes.update({n:hashlib.sha256(b).hexdigest() for n,b in updates.items()})
    new_hashes["standard.zip"]=hash_file(standard_zip)
    prefix=artifact_name(args.category+"-hd",args.version).removesuffix(".zip")+"/"
    target=output/artifact_name(args.category+"-hd",args.version)
    total=sum((standard_zip.stat().st_size if n=="standard.zip" else len(updates[n]) if n in updates else file_at(root,n).stat().st_size) for n in hashes)
    require(total <= MAX_HD and standard_zip.stat().st_size <= MAX_FILE and len(hashes)+1 <= 20000,"HD importer size/count bound exceeded")
    if args.new_hd:
        target=args.new_hd.resolve()
        require(hash_file(target)==args.new_hd_sha.lower(),"New HD ZIP checksum differs")
        with zipfile.ZipFile(target) as z:
            names=z.namelist()
            require(bool(names) and "/" in names[0],"HD archive root missing")
            prefix=safe_name(names[0].split("/",1)[0]).as_posix()+"/"
            require(json.loads(z.read(prefix+"catalog.json"))==catalog,"New HD catalog differs")
            # Serialization and LF/CRLF can differ; the permitted version
            # change must nevertheless be the only README text change.
            supplied=z.read(prefix+"catalog.json")
            new_hashes["catalog.json"]=hashlib.sha256(supplied).hexdigest()
            if "README.md" in updates:
                supplied=z.read(prefix+"README.md")
                require(supplied.replace(b"\r\n",b"\n")==updates["README.md"].replace(b"\r\n",b"\n"),
                        "New HD README differs")
                new_hashes["README.md"]=hashlib.sha256(supplied).hexdigest()
            lines=z.read(prefix+"SHA256SUMS.txt").decode("utf-8-sig").splitlines()
            listed={}
            for line in lines:
                require(re.fullmatch(r"[0-9a-fA-F]{64}  .+",line) and line[66:] not in listed,"Bad new HD checksum listing")
                listed[line[66:]]=line[:64].lower()
            require(listed=={n:h.lower() for n,h in new_hashes.items()},"New HD manifest differs")
        verify_zip(target,new_hashes,prefix,extra=(prefix+"SHA256SUMS.txt",))
        return target
    with zipfile.ZipFile(target,"x",compression=zipfile.ZIP_STORED,allowZip64=True) as z:
        for n,h in new_hashes.items():
            if n in updates:
                z.writestr(prefix+n,updates[n])
            else:
                stream_member(z,prefix+n,standard_zip if n=="standard.zip" else file_at(root,n),h)
        z.writestr(prefix+"SHA256SUMS.txt","".join(f"{h}  {n}\n" for n,h in new_hashes.items()))
    verify_zip(target,new_hashes,prefix,extra=(prefix+"SHA256SUMS.txt",))
    return target


def main(args):
    for version in (args.old_version,args.version):
        artifact_name(args.category,version)
    require(not args.output.exists(),"Use a new output directory")
    require(not args.new_standard or re.fullmatch(r"[0-9a-fA-F]{64}",args.new_standard_sha or ""),"Existing new standard requires its SHA-256")
    require(not args.new_hd or (args.old_hd and args.new_standard and re.fullmatch(r"[0-9a-fA-F]{64}",args.new_hd_sha or "")),"Existing new HD requires verified old HD, existing new standard and SHA-256")
    args.output.mkdir(parents=True)
    std,manifest,works,verified_old_standard=standard(args,args.output)
    files=[std]
    if args.old_hd:
        files.append(hd(args,args.output,std,manifest,works,verified_old_standard))
    receipts=[]
    for file in files:
        sha=hash_file(file)
        receipts.append(dict(file=file.name,bytes=file.stat().st_size,sha256=sha))
        (args.output/(file.name+".sha256")).write_text(f"{sha}  {file.name}\n",encoding="ascii")
    (args.output/"validation.json").write_bytes(encode({"version":args.version,"category":args.category,
        "works":args.expected_works,"frames":args.expected_frames,"changedGuides":args.expected_changes,"files":receipts}))
    print(json.dumps(receipts,ensure_ascii=False))


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--old-standard",type=Path,required=True)
    p.add_argument("--new-standard",type=Path,help="Optionally verify already generated candidate instead of re-creating")
    p.add_argument("--new-standard-sha")
    p.add_argument("--old-hd",type=Path,help="Portable HD contents or installed directory with original SHA256SUMS")
    p.add_argument("--new-hd",type=Path,help="Verify existing HD candidate without rebuilding")
    p.add_argument("--new-hd-sha")
    p.add_argument("--catalog",type=Path,default=ROOT/"docs/art-guides/catalog.zh.json")
    p.add_argument("--base-ref",required=True)
    p.add_argument("--category",choices=("painting","calligraphy"),required=True)
    p.add_argument("--old-version",required=True)
    p.add_argument("--version",required=True)
    p.add_argument("--expected-changes",type=int,required=True)
    p.add_argument("--expected-works",type=int,required=True)
    p.add_argument("--expected-frames",type=int,required=True)
    p.add_argument("--output",required=True,type=Path)
    main(p.parse_args())
