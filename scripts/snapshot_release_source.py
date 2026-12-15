"""Batch the existing bridge release source audit and snapshot without weakening checks.

Use in the already-clean isolated package worker. All input checks remain
required; isolated snapshot may be prepared in parallel but is never accepted if
a check fails. This command does not build, install, sign or publish.
"""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import argparse
import hashlib
import json
import re
import shutil
import subprocess
import sys
import time

from collect_distribution_materials import HISTORICAL_TAB5_SOURCE, filesystem_path

EXCLUDED = re.compile(
    r"^(?:tab5/|windows-app/AIBotBridge/Assets/DailyArt/|docs/art-guides/|"
    r"docs/development/(?:CALLIGRAPHY-ORIGINALS|ART-LOOKING-AUDIT|TAB5-CALLIGRAPHY-ORIGINALS)|"
    r"docs/TAB5-(?:CALLIGRAPHY|PAINTING|CHINESE-ART)-|"
    r"scripts/(?:prepare_daily_art|verify_daily_art_year)\.py$)", re.I
)
AUDITS=(
    ("scripts/download_catalog.py","check"),
    ("scripts/test_download_catalog.py",),
    ("scripts/check_version.py","--component","bridge"),
    ("scripts/check_public_content.py",),
    ("scripts/collect_distribution_materials.py","verify"),
    ("scripts/test_release_packaging.py",),
)

def git(repo,*args):
    return subprocess.check_output(["git","-C",str(repo),*args])

def clean_source(repo):
    source=git(repo,"rev-parse","HEAD").decode().strip()
    if not re.fullmatch(r"[0-9a-f]{40}",source) or git(repo,"status","--porcelain","-z"):
        raise ValueError("Expected clean isolated source checkout")
    return source

def inventory(repo):
    files=git(repo,"ls-files","-z","--cached","--others","--exclude-standard").decode("utf-8").split("\0")
    names=sorted({n for n in files if n and not EXCLUDED.match(n)})
    if not names or len({n.casefold() for n in names})!=len(names):
        raise ValueError("Empty inventory or case-colliding release source paths")
    # Full-tree audits still check these bytes. They never enter archive_source.
    # Filter after collision detection so excluded paths cannot mask collisions.
    selected = [name for name in names if not (
        name.lower().endswith(".zip") and HISTORICAL_TAB5_SOURCE.fullmatch(name)
    )]
    if not selected:
        raise ValueError("Empty bridge snapshot")
    return selected

def copy_snapshot(repo,output,names):
    # Batch within one Python process and hash the *actual copied* file bytes
    # as before. A single I/O stream was faster than 4-way copy on cloud.
    output.mkdir(parents=True)
    entries={}
    for name in names:
        origin=repo/name;target=output/name
        if not origin.is_file() or origin.is_symlink() or not origin.resolve().is_relative_to(repo):
            raise ValueError("Missing or linked release source: "+name)
        if not target.resolve().is_relative_to(output):
            raise ValueError("Escaped snapshot: "+name)
        original=filesystem_path(origin);destination=filesystem_path(target)
        destination.parent.mkdir(parents=True,exist_ok=True)
        shutil.copyfile(original,destination)
        with destination.open("rb") as stream:
            entries[name]=hashlib.file_digest(stream,"sha256").hexdigest()
    actual={p.relative_to(filesystem_path(output)).as_posix() for p in filesystem_path(output).rglob("*") if p.is_file()}
    if actual!=set(names):raise ValueError("Snapshot inventory mismatch")
    (output/"SOURCE_FILES.sha256").write_text("".join(f"{entries[n]}  {n}\n" for n in names),encoding="utf-8",newline="\n")
    return entries

def snapshot(repo,output):
    repo=repo.resolve();output=output.resolve()
    if output.exists():raise ValueError("Use a new isolated snapshot path")
    source=clean_source(repo)
    names=inventory(repo)
    def audit(command):
        start=time.monotonic()
        result=subprocess.run([sys.executable,*command],cwd=repo,capture_output=True,text=True,encoding="utf-8",errors="replace")
        return command,result,round(time.monotonic()-start,3)
    start=time.monotonic()
    # The copy is independent of these read-only/fixture checks. No build may
    # consume it until every future has completed successfully.
    with ThreadPoolExecutor(max_workers=4) as pool:
        audits=[pool.submit(audit,command) for command in AUDITS]
        copied=pool.submit(copy_snapshot,repo,output,names)
        for future in audits:
            command,result,elapsed=future.result()
            print(result.stdout,end="")
            print(result.stderr,end="",file=sys.stderr)
            print("SOURCE_AUDIT_PHASE",command[0],f"exit={result.returncode}; seconds={elapsed}")
            result.check_returncode()
        entries=copied.result()
    if clean_source(repo)!=source:
        raise ValueError("Release source changed during parallel audit")
    print("SOURCE_SNAPSHOT_AUDIT_OK",json.dumps({"source":source,"files":len(entries),
                  "seconds":round(time.monotonic()-start,3)}))
    return entries

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo",type=Path,required=True);parser.add_argument("--output",type=Path,required=True)
    args=parser.parse_args();snapshot(args.repo,args.output)
if __name__=="__main__":main()
