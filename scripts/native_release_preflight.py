"""Read-only release diagnostics and local handoff preflight; never deploys or uploads.

A source identity/byte check is not an OS signature, ACL, automated dispatch,
device or installer acceptance. No privileged action or trust/config change.
"""
import argparse
import hashlib
import json
import ntpath
import os
from pathlib import Path, PurePosixPath
import re
import stat
import subprocess
import sys
import tempfile

SHA = re.compile(r"[0-9a-f]{64}")
REQUIRED = {"aibotbridge.exe", "aibotbridge.dll", "aibotbridge.deps.json", "aibotbridge.runtimeconfig.json"}
PAYLOAD_DIRS = {"assets", "runtimes", "loginhelper", "licenses"}
# Derived from AppPaths.BeginPublicSelfTest, FirmwareFlasher.PrepareToolAsync and
# the pinned esptool 4.9.1 compact ZIP (esptool-windows-amd64/esptool.exe).
FLASH_RELATIVE = ntpath.join("artifacts", "public-profile-"+"0"*32, "local", "AI-bot",
                             "flash-tools", "run-"+"0"*32, "esptool-windows-amd64", "esptool.exe")


def windows_path_budget(scratch):
    from bundle_flash_tool import VERSION
    if VERSION != "4.9.1":
        raise ValueError("Reconfirm pinned flash tool path before native release")
    if not ntpath.isabs(scratch):
        raise ValueError("Expected absolute Windows scratch path")
    paths = [ntpath.join(scratch, suffix, FLASH_RELATIVE) for suffix in ("src", "zip")]
    length = max(len(path.encode("utf-16-le"))//2 for path in paths)
    # Traditional Win32 MAX_PATH includes the terminating NUL.
    return {"projectedPathCharacters": length, "maximumWithoutNul": 259, "ready": length <= 259}


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def safe(path):
    st = path.lstat()
    if stat.S_ISLNK(st.st_mode) or getattr(st, "st_file_attributes", 0) & getattr(stat, "FILE_ATTRIBUTE_REPARSE_POINT", 1024):
        raise ValueError("Refusing linked/reparse-point payload path")
    return st


def file_record(path):
    st = safe(path)
    if not stat.S_ISREG(st.st_mode):
        raise ValueError("Expected regular payload file")
    return {"bytes": st.st_size, "sha256": digest(path)}


def transfer_check(manifest, target):
    if (target.exists() or target.is_symlink()) and not stat.S_ISDIR(safe(target).st_mode):
        raise ValueError("Expected private regular transfer directory")
    if not manifest:
        raise ValueError("Empty transfer manifest")
    verified, missing, mismatch = [], [], []
    for name, record in sorted(manifest.items()):
        if (not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]*", name)
                or set(record) != {"bytes", "sha256"} or type(record["bytes"]) is not int
                or record["bytes"] < 0 or not SHA.fullmatch(record["sha256"])):
            raise ValueError("Invalid transfer manifest entry")
        path = target / name
        if path.is_symlink() or path.exists():
            if file_record(path) == record:
                verified.append(name)
            else:
                mismatch.append(name)
        else:
            missing.append(name)
    return {"verified": verified, "missing": missing, "mismatch": mismatch,
            "ready": not (missing or mismatch), "warning": "Retain mismatches for review; no overwrite, transfer or mutation performed."}


def machine_member(name):
    parts = name.split("/")
    first = parts[0].lower()
    return (first in PAYLOAD_DIRS and len(parts)>1) or (len(parts)==1 and
            (first in REQUIRED or first.endswith(".dll") or first in ("license","third_party_notices.md")))


def parse_machine_inventory(manifest_path, expected_sha):
    if not SHA.fullmatch(expected_sha) or file_record(manifest_path)["sha256"] != expected_sha:
        raise ValueError("Expected trusted manifest SHA-256")
    expected = {}
    for line in manifest_path.read_text(encoding="utf-8-sig").splitlines():
        h, name = line.split("  ", 1)
        name = name.replace("\\", "/")
        parts = name.split("/")
        if not SHA.fullmatch(h.lower()) or any(p in ("", ".", "..") or ":" in p for p in parts) or "\0" in name:
            raise ValueError("Invalid manifest member")
        if machine_member(name):
            key = name.lower()
            if key in expected:
                raise ValueError("Duplicate machine manifest member")
            expected[key] = h.lower()
    if not REQUIRED <= set(expected):
        raise ValueError("Missing required machine payload entries")
    return expected


def machine_diagnostic(root, manifest_path, expected_sha):
    if not stat.S_ISDIR(safe(root).st_mode):
        raise ValueError("Expected regular machine directory")
    expected = parse_machine_inventory(manifest_path, expected_sha)
    actual = {}
    def visit(directory, prefix=""):
        for path in directory.iterdir():
            name = prefix + path.name
            if not prefix and not (machine_member(name) or name.lower() in PAYLOAD_DIRS):
                continue  # Do not inspect unrelated files, profiles or other trees.
            st = safe(path)
            if stat.S_ISDIR(st.st_mode):
                if not prefix and name.lower() not in PAYLOAD_DIRS:
                    raise ValueError("Unexpected directory in machine payload")
                visit(path,name+"/")
            elif stat.S_ISREG(st.st_mode):
                if name.lower() in actual:
                    raise ValueError("Duplicate machine payload member")
                if len(actual)>=10000:
                    raise ValueError("Machine payload count exceeded")
                actual[name.lower()] = file_record(path)
            else:
                raise ValueError("Unexpected machine payload entry")
    visit(root)
    extras=sorted(set(actual)-set(expected))
    missing=sorted(set(expected)-set(actual))
    mismatches=sorted(k for k in set(actual)&set(expected) if actual[k]["sha256"]!=expected[k])
    return {"expected":len(expected),"actual":len(actual),"extras":extras,"extraRecords":{name:actual[name] for name in extras},"missing":missing,"hashMismatches":mismatches,
        "ready":not(extras or missing or mismatches),"diagnosticOnly":True,
        "warning":"Not an ACL/signature/identity check or repair authorization. No move/delete; retain strict machine guard."}


def native_probe(repo, source, platform, publisher=False):
    if not re.fullmatch(r"[0-9a-f]{40}", source):
        raise ValueError("Expected complete source SHA")
    git=lambda *a: subprocess.check_output(["git","-C",str(repo),*a],text=True).strip()
    if git("rev-parse","HEAD")!=source or git("status","--porcelain"):
        raise ValueError("Expected clean exact source checkout")
    actual={"win32":"windows","darwin":"macos"}.get(sys.platform,"cloud")
    if platform!=actual:
        raise ValueError("Native platform mismatch")
    if platform=="macos" and os.environ.get("AIBOT_MAC_SIGN_MODE")!="fixed":
        raise ValueError("Explicit fixed-signature mode required; no fallback or signing performed")
    if publisher:
        try:
            identity_ready = bool(git("config","--get","user.name") and git("config","--get","user.email"))
        except subprocess.CalledProcessError:
            identity_ready = False
        if not identity_ready:
            raise ValueError("Publisher must configure its real checkout Git identity before release")
        subprocess.run(["gh","--version"],check=True,stdout=subprocess.DEVNULL)
    # A real write/read/delete in isolated temporary task dir distinguishes help
    # output from an actual executable native-task receipt.
    with tempfile.TemporaryDirectory(prefix="release-probe-",dir=repo) as folder:
        f=Path(folder)/"probe.txt"; f.write_bytes(b"native-release-preflight")
        if f.read_bytes()!=b"native-release-preflight":
            raise ValueError("Native task write/read probe failed")
    return {"sourceCommit":source,"platform":actual,"localProbeExecuted":True,"cleanCheckout":True,
            "publisherIdentityChecked":publisher,"nativeAcceptance":False,"warning":"This local probe does not authorize or prove dispatch, signing, UAC, install or device work."}


def version_only(path, before, after):
    patterns = {
        "windows-app/AIBotBridge/AIBotBridge.csproj": rb"(<Version>)[0-9]+\.[0-9]+\.[0-9]+(</Version>)",
        "mac-app/Info.plist": rb"(<key>CFBundleShortVersionString</key>\s*<string>)[0-9]+\.[0-9]+\.[0-9]+(</string>)",
    }
    pattern = patterns.get(path)
    if not pattern: return False
    left, a = re.subn(pattern, rb"\g<1>VERSION\g<2>", before)
    right, b = re.subn(pattern, rb"\g<1>VERSION\g<2>", after)
    return a == b == 1 and left == right


def metadata_scope(paths, version_only_paths=()):
    # Conservative evidence triage only; package/tooling or product source edits
    # require new scope review. Never turns off CI or accepts a new binary.
    exact = {"VERSION","CHANGELOG.md","CHANGELOG.zh.md","README.md","README.en.md",
             "DOWNLOADS.md","DOWNLOADS.en.md","download-catalog.json","release-manifest.json","versions/TAB5"}
    version_only_paths=set(version_only_paths)
    impacted = sorted(path for path in paths if path not in exact and not path.startswith("docs/") and path not in version_only_paths)
    changed_runtime=sorted(path for path in impacted if not path.startswith(("scripts/","licenses/",".github/","ops/")))
    return {"metadataOnly": not impacted, "productSourcePathsUnchanged":not changed_runtime,
            "versionOnlyFiles":sorted(version_only_paths),"requiresFreshSourceReview": impacted,
            "changedRuntimePaths":changed_runtime,
            "warning":"Source-regression evidence may be reviewed for reuse only; mandatory CI, packaging/tooling review, native package smoke, exact source/asset identity and uncovered paths remain required."}


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    sub=ap.add_subparsers(dest="command",required=True)
    w=sub.add_parser("windows-path");w.add_argument("--scratch",required=True)
    t=sub.add_parser("transfer");t.add_argument("--manifest",type=Path,required=True);t.add_argument("--target",type=Path,required=True)
    m=sub.add_parser("machine-diagnostic");m.add_argument("--root",type=Path,required=True);m.add_argument("--manifest",type=Path,required=True);m.add_argument("--manifest-sha256",required=True)
    n=sub.add_parser("native-probe");n.add_argument("--repo",type=Path,required=True);n.add_argument("--source",required=True);n.add_argument("--platform",choices=["windows","macos","cloud"],required=True);n.add_argument("--publisher",action="store_true")
    q=sub.add_parser("metadata-scope");q.add_argument("--repo",type=Path,required=True);q.add_argument("--base",required=True);q.add_argument("--head",required=True)
    args=ap.parse_args()
    if args.command=="windows-path": result=windows_path_budget(args.scratch)
    elif args.command=="transfer": result=transfer_check(json.loads(args.manifest.read_text()),args.target)
    elif args.command=="machine-diagnostic": result=machine_diagnostic(args.root,args.manifest,args.manifest_sha256)
    elif args.command=="metadata-scope":
        for sha in (args.base,args.head):
            if not re.fullmatch(r"[0-9a-f]{40}",sha): raise ValueError("Expected full source SHAs")
        data=subprocess.check_output(["git","-C",str(args.repo),"diff","--name-only","-z",args.base,args.head])
        paths=[path.decode("utf-8") for path in data.split(b"\0") if path]
        verified=[]
        for path in paths:
            if path not in ("windows-app/AIBotBridge/AIBotBridge.csproj","mac-app/Info.plist"):
                continue
            reader=lambda sha: subprocess.check_output(["git","-C",str(args.repo),"show",sha+":"+path])
            if version_only(path,reader(args.base),reader(args.head)): verified.append(path)
        result=metadata_scope(paths,verified)
    else: result=native_probe(args.repo,args.source,args.platform,publisher=args.publisher)
    print(json.dumps(result,indent=2))
    return 0 if result.get("ready",True) else 2


if __name__=="__main__":
    try: sys.exit(main())
    except (OSError,ValueError,subprocess.CalledProcessError) as exc:
        print("PREFLIGHT_FAILED:",exc,file=sys.stderr);sys.exit(1)
