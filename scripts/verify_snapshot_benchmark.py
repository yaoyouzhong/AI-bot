"""Compare both real isolated source snapshots, normalized for PowerShell BOM/line order."""
import argparse,hashlib,json
from pathlib import Path
from collect_distribution_materials import filesystem_path

def read_verified(root):
    manifest=root/"SOURCE_FILES.sha256"
    rows={}
    for line in manifest.read_text(encoding="utf-8-sig").splitlines():
        digest,name=line.split("  ",1)
        target=(root/name).resolve()
        if name in rows or not target.is_relative_to(root.resolve()) or not target.is_file():
            raise ValueError("Invalid benchmark inventory")
        with filesystem_path(target).open("rb") as stream:
            if hashlib.file_digest(stream,"sha256").hexdigest()!=digest:
                raise ValueError("Benchmark snapshot bytes differ: "+name)
        rows[name]=digest
    actual={x.relative_to(filesystem_path(root)).as_posix() for x in filesystem_path(root).rglob("*") if x.is_file()}
    if actual!=set(rows)|{"SOURCE_FILES.sha256"}:raise ValueError("Benchmark snapshot inventory differs")
    return rows

def compare(root):
    legacy=read_verified(root/"legacy/src");batched=read_verified(root/"batched/src")
    if legacy!=batched:raise ValueError("Legacy and batched source manifests differ")
    result=json.loads((root/"benchmark.json").read_text(encoding="utf-8-sig"))
    result["exactManifestAndActualBytesMatch"]=True;result["files"]=len(legacy)
    (root/"benchmark.json").write_text(json.dumps(result,indent=2)+"\n",encoding="utf-8")
    print(json.dumps(result,indent=2))
    return result
if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument("root",type=Path)
    compare(parser.parse_args().root)
