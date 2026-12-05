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
import ssl
import stat
import subprocess
import sys
import tempfile
import time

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
    if not isinstance(manifest, dict) or not manifest:
        raise ValueError("Expected nonempty trusted transfer manifest")
    verified, missing, mismatch = [], [], []
    for name, record in sorted(manifest.items()):
        if (not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]*", name)
                or not isinstance(record, dict) or set(record) != {"bytes", "sha256"} or type(record["bytes"]) is not int
                or record["bytes"] < 0 or not isinstance(record["sha256"], str) or not SHA.fullmatch(record["sha256"])):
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


def publisher_probe(repository):
    """Normal authenticated REST metadata only, never a test release/upload."""
    from github_cli import run_cli
    if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repository):
        raise ValueError("Expected owner/repository")
    try:
        account = json.loads(run_cli(["api", "user"], timeout=30).stdout)
        repo = json.loads(run_cli(["api", "repos/" + repository], timeout=30).stdout)
    except (OSError, ValueError, subprocess.SubprocessError):
        raise ValueError("Publisher REST identity unavailable; use normal authorized sign-in or select another publisher") from None
    if not account.get("login") or repo.get("full_name", "").lower() != repository.lower() or repo.get("permissions", {}).get("push") is not True:
        raise ValueError("Publisher REST identity/repository write permission not confirmed")
    return {"publisherAccount": account["login"], "repository": repository,
            "metadataPermissionConfirmed": True, "uploadPermissionConfirmed": False}


def macos_keychain_status(keychain):
    """Read the OS status flags only; never unlock, request a private key or prompt."""
    import ctypes as c
    security = c.CDLL("/System/Library/Frameworks/Security.framework/Security")
    core = c.CDLL("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")
    ref = c.c_void_p()
    core.CFRelease.argtypes = [c.c_void_p]
    # The interaction flag is process-local, not a Keychain or system setting.
    security.SecKeychainSetUserInteractionAllowed.argtypes = [c.c_ubyte]
    if security.SecKeychainSetUserInteractionAllowed(0):
        return None
    security.SecKeychainOpen.argtypes = [c.c_char_p, c.POINTER(c.c_void_p)]
    security.SecKeychainCopyDefault.argtypes = [c.POINTER(c.c_void_p)]
    security.SecKeychainGetStatus.argtypes = [c.c_void_p, c.POINTER(c.c_uint32)]
    security.SecKeychainGetPath.argtypes = [c.c_void_p, c.POINTER(c.c_uint32), c.c_void_p]
    rc = security.SecKeychainOpen(os.fsencode(keychain), c.byref(ref)) if keychain else security.SecKeychainCopyDefault(c.byref(ref))
    if rc or not ref:
        return None
    try:
        status = c.c_uint32()
        if security.SecKeychainGetStatus(ref, c.byref(status)) or not status.value & 1:
            return None
        path = c.create_string_buffer(4096)
        size = c.c_uint32(len(path))
        if security.SecKeychainGetPath(ref, c.byref(size), path):
            return None
        return os.fsdecode(path.value)
    finally:
        core.CFRelease(ref)


def macos_pinned_local_certificate(keychain, fingerprint, expected_sha256):
    """Public certificate metadata only, not a trust or signing operation.

    The local self-issued certificate is explicitly pinned independently of
    the SHA-1 identifier used by codesign. Never change OS trust.
    """
    if not SHA.fullmatch(expected_sha256):
        return False
    certificates = subprocess.run(
        ["/usr/bin/security", "find-certificate", "-a", "-p", keychain],
        stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=10, check=True)
    matches = []
    for pem in re.findall(r"-----BEGIN CERTIFICATE-----[\s\S]+?-----END CERTIFICATE-----", certificates.stdout):
        der = ssl.PEM_cert_to_DER_cert(pem)
        if (hashlib.sha1(der).hexdigest() == fingerprint.lower()
                and hashlib.sha256(der).hexdigest() == expected_sha256):
            matches.append(pem)
    if len(matches) != 1:
        return False
    metadata = subprocess.run(
        ["/usr/bin/openssl", "x509", "-noout", "-subject", "-issuer", "-dates"],
        input=matches[0], capture_output=True, text=True, timeout=10, check=True)
    lines = [line for line in metadata.stdout.splitlines() if line]
    if len(lines) != 4 or any("=" not in line for line in lines):
        return False
    fields = dict(line.split("=", 1) for line in lines)
    if set(fields) != {"subject", "issuer", "notBefore", "notAfter"}:
        return False
    if not fields.get("subject") or fields.get("subject") != fields.get("issuer"):
        return False
    now = time.time()
    return (ssl.cert_time_to_seconds(fields["notBefore"]) <= now
            <= ssl.cert_time_to_seconds(fields["notAfter"]))


def macos_signing_probe(fingerprint, keychain=None, local_certificate_sha256=None):
    blocked = {"ready": False, "fixedSignature": True, "keychainStatus": "unavailable",
               "actualSigningVerified": False, "recovery": "Use the normal authorized Mac desktop signing session; retry this preflight or defer. Do not change signer or fall back to ad-hoc."}
    if sys.platform != "darwin" or not re.fullmatch(r"[0-9a-fA-F]{40}", fingerprint):
        return blocked
    try:
        available = macos_keychain_status(keychain)
        if not available:
            return blocked
        # Public identity metadata only, same official lookup used by the helper.
        identities = subprocess.run(["/usr/bin/security", "find-identity", "-v", "-p", "codesigning", available],
                                    stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=10, check=True)
        matches = re.findall(r"^\s*\d+\)\s+([0-9A-Fa-f]{40})\s+", identities.stdout, re.M)
        if fingerprint.lower() not in {identity.lower() for identity in matches}:
            unavailable = {**blocked, "keychainStatus": "pinned-identity-unavailable"}
            # Fixed self-signed local releases are documented as unnotarized.
            # They may be absent from the OS *trusted* identity list even
            # though codesign can use the exact identity. This opt-in is
            # limited to an independently pinned public certificate and the
            # single NOT_TRUSTED status; other certificate failures stay blocked.
            if not local_certificate_sha256 or not SHA.fullmatch(local_certificate_sha256):
                return unavailable
            all_identities = subprocess.run(
                ["/usr/bin/security", "find-identity", "-p", "codesigning", available],
                stdin=subprocess.DEVNULL, capture_output=True, text=True, timeout=10, check=True)
            matching = [line for line in all_identities.stdout.splitlines()
                        if re.match(r"^\s*\d+\)\s+" + re.escape(fingerprint) + r"\s+", line, re.I)]
            if (len(matching) != 1
                    or re.findall(r"CSSMERR_[A-Z0-9_]+", matching[0]) != ["CSSMERR_TP_NOT_TRUSTED"]
                    # Match the whole documented row, not a substring with
                    # another unknown status that happens not to use CSSMERR.
                    or not re.fullmatch(r'\s*\d+\)\s+[0-9A-Fa-f]{40}\s+"[^"\r\n]*"\s+\(CSSMERR_TP_NOT_TRUSTED\)\s*',
                                        matching[0])
                    or not macos_pinned_local_certificate(available, fingerprint, local_certificate_sha256)):
                return unavailable
            return {"ready": True, "fixedSignature": True, "keychainStatus": "pinned-local-identity-available",
                    "systemTrustStatus": "not-trusted", "actualSigningVerified": False,
                    "warning": "Explicitly pinned local self-issued certificate. OS trust is unchanged; actual exact codesign verification remains mandatory. No Gatekeeper or notarization claim."}
    except (OSError, AttributeError, KeyError, ValueError, subprocess.SubprocessError):
        return blocked
    return {"ready": True, "fixedSignature": True, "keychainStatus": "available",
            "actualSigningVerified": False, "warning": "Status only; existing exact codesign verification is still required."}


def native_probe(repo, source, platform, publisher=False, repository=None, require_fixed=True):
    if not re.fullmatch(r"[0-9a-f]{40}", source):
        raise ValueError("Expected complete source SHA")
    git=lambda *a: subprocess.check_output(["git","-C",str(repo),*a],text=True).strip()
    if git("rev-parse","HEAD")!=source or git("status","--porcelain"):
        raise ValueError("Expected clean exact source checkout")
    actual={"win32":"windows","darwin":"macos"}.get(sys.platform,"cloud")
    if platform!=actual:
        raise ValueError("Native platform mismatch")
    if platform=="macos" and require_fixed and os.environ.get("AIBOT_MAC_SIGN_MODE")!="fixed":
        raise ValueError("Explicit fixed-signature mode required; no fallback or signing performed")
    if publisher:
        try:
            identity_ready = bool(git("config","--get","user.name") and git("config","--get","user.email"))
        except subprocess.CalledProcessError:
            identity_ready = False
        if not identity_ready:
            raise ValueError("Publisher must configure its real checkout Git identity before release")
        if not repository:
            raise ValueError("Specify the intended publisher repository")
        publisher_status = publisher_probe(repository)
    # A real write/read/delete in isolated temporary task dir distinguishes help
    # output from an actual executable native-task receipt.
    with tempfile.TemporaryDirectory(prefix="release-probe-",dir=repo) as folder:
        f=Path(folder)/"probe.txt"; f.write_bytes(b"native-release-preflight")
        if f.read_bytes()!=b"native-release-preflight":
            raise ValueError("Native task write/read probe failed")
    return {"sourceCommit":source,"platform":actual,"localProbeExecuted":True,"cleanCheckout":True,
            "publisherIdentityChecked":publisher, **(publisher_status if publisher else {}),
            "fixedSignatureRequested":platform=="macos" and os.environ.get("AIBOT_MAC_SIGN_MODE")=="fixed","nativeAcceptance":False,"warning":"This local probe does not authorize or prove dispatch, signing, UAC, install or device work."}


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
    exact.update({"docs/INSTALL.zh.md", "docs/FIRST-INSTALL.zh.md", "docs/COMPONENT-VERSIONS.md",
                  "docs/UPDATES.zh.md", "docs/DOWNLOAD.zh.md", "docs/QUICKSTART.en.md"})
    impacted = sorted(path for path in paths if path not in exact and path not in version_only_paths)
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
    n=sub.add_parser("native-probe");n.add_argument("--repo",type=Path,required=True);n.add_argument("--source",required=True);n.add_argument("--platform",choices=["windows","macos","cloud"],required=True);n.add_argument("--publisher",action="store_true");n.add_argument("--repository");n.add_argument("--allow-nonfixed",action="store_true",help="CI/development candidate only; not fixed-signing acceptance")
    sub.add_parser("macos-signing").add_argument("--fingerprint",required=True)
    q=sub.add_parser("metadata-scope");q.add_argument("--repo",type=Path,required=True);q.add_argument("--base",required=True);q.add_argument("--head",required=True)
    args=ap.parse_args()
    if args.command=="windows-path": result=windows_path_budget(args.scratch)
    elif args.command=="transfer":
        manifest = json.loads(args.manifest.read_text(encoding="utf-8-sig"))
        result=transfer_check(manifest.get("files", manifest),args.target)
    elif args.command=="macos-signing":
        result=macos_signing_probe(args.fingerprint,os.environ.get("AIBOT_MAC_SIGN_KEYCHAIN"),
                                   os.environ.get("AIBOT_MAC_SIGN_LOCAL_CERT_SHA256"))
        print(json.dumps(result,indent=2))
        return 0 if result["ready"] else 75
    elif args.command=="machine-diagnostic": result=machine_diagnostic(args.root,args.manifest,args.manifest_sha256)
    elif args.command=="metadata-scope":
        for sha in (args.base,args.head):
            if not re.fullmatch(r"[0-9a-f]{40}",sha): raise ValueError("Expected full source SHAs")
        data=subprocess.check_output(["git","-C",str(args.repo),"diff","--no-renames","--name-only","-z",args.base,args.head])
        paths=[path.decode("utf-8") for path in data.split(b"\0") if path]
        verified=[]
        for path in paths:
            if path not in ("windows-app/AIBotBridge/AIBotBridge.csproj","mac-app/Info.plist"):
                continue
            reader=lambda sha: subprocess.check_output(["git","-C",str(args.repo),"show",sha+":"+path])
            if version_only(path,reader(args.base),reader(args.head)): verified.append(path)
        result=metadata_scope(paths,verified)
    else: result=native_probe(args.repo,args.source,args.platform,publisher=args.publisher,repository=args.repository,require_fixed=not args.allow_nonfixed)
    print(json.dumps(result,indent=2))
    return 0 if result.get("ready",True) else 2


if __name__=="__main__":
    try: sys.exit(main())
    except (OSError,ValueError,subprocess.CalledProcessError) as exc:
        print("PREFLIGHT_FAILED:",exc,file=sys.stderr);sys.exit(1)
