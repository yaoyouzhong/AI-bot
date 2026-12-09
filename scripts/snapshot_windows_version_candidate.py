"""Stage the version-only Windows candidate against the accepted bilingual tree.

This release-specific entry fails closed on any Windows code/installer/resource
change; normal development and future releases use package_windows_local.ps1.
"""
import argparse
import hashlib
from pathlib import Path
import subprocess
import zipfile
import io

from package_desktop_source import EXCLUDED

ROOT = Path(__file__).resolve().parents[1]
BASELINE = "32e6b386a10fe736c1b9622b4def746ecec66af0"
PROJECT = "windows-app/AIBotBridge/AIBotBridge.csproj"


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT)


def snapshot(source, output):
    if git("rev-parse", "HEAD").decode().strip() != source:
        raise ValueError("Checkout is not the requested candidate source")
    if git("status", "--porcelain", "--untracked-files=no").strip():
        raise ValueError("Commit reviewed source before packaging")
    subprocess.run(["git", "merge-base", "--is-ancestor", BASELINE, source], cwd=ROOT, check=True)
    old_version = git("show", BASELINE + ":VERSION").decode().strip()
    version = (ROOT / "VERSION").read_text().strip()
    if version != "0.6.44" or old_version != "0.6.43":
        raise ValueError("This narrow entry is only for the accepted 0.6.44 version candidate")
    changed = git("diff", "--name-only", BASELINE, source, "--", "windows-app", "resources", "licenses", "esp8266/src").decode().splitlines()
    if changed != [PROJECT]:
        raise ValueError("Windows inputs changed; new native validation is required")
    old = git("show", BASELINE + ":" + PROJECT)
    expected = old.replace(b"<Version>0.6.43</Version>", b"<Version>0.6.44</Version>")
    if old.count(b"<Version>0.6.43</Version>") != 1 or (ROOT / PROJECT).read_bytes() != expected:
        raise ValueError("Windows project changes exceed the version update")
    if output.exists():
        raise ValueError("Use a new isolated source output directory")
    output.mkdir(parents=True)
    inventory = []
    # Archive reads committed bytes, rather than a working directory or profile.
    with zipfile.ZipFile(io.BytesIO(git("archive", "--format=zip", source))) as archive:
        for entry in archive.infolist():
            if entry.is_dir() or EXCLUDED.match(entry.filename):
                continue
            relative = Path(entry.filename)
            if relative.is_absolute() or ".." in relative.parts or (entry.external_attr >> 16) & 0o170000 == 0o120000:
                raise ValueError("Invalid source archive entry")
            data = archive.read(entry)
            path = output / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)
            inventory.append(hashlib.sha256(data).hexdigest() + "  " + entry.filename)
    (output / "SOURCE_FILES.sha256").write_text("\n".join(sorted(inventory)) + "\n", encoding="utf-8")
    print(f"WINDOWS_VERSION_ONLY_SOURCE_OK source={source} acceptedBaseline={BASELINE} version={version}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    snapshot(args.source, args.output.resolve())
