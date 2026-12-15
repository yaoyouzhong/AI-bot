#!/usr/bin/env python3
"""Verify the frozen TAB5 source inventory, replay the source overlay, and verify resulting files.

No dependencies are downloaded and no device is accessed. Destination must not exist.
"""
import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import subprocess
import zipfile

HERE = Path(__file__).resolve().parent


def digest(data):
    return hashlib.sha256(data).hexdigest()


def file_digest(path):
    return digest(path.read_bytes())


def require(predicate, message):
    if not predicate:
        raise RuntimeError(message)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("destination", type=Path)
    args = parser.parse_args()
    manifest = json.loads((HERE / "overlay-manifest.json").read_text(encoding="utf-8"))
    require(not args.destination.exists(), "Use a new isolated destination")
    require(file_digest(args.archive) == manifest["basis"]["sha256"], "Wrong baseline archive")
    overlay = HERE / manifest["overlay"]["path"]
    require(file_digest(overlay) == manifest["overlay"]["sha256"], "Wrong overlay")
    with zipfile.ZipFile(args.archive) as archive:
        require(archive.testzip() is None, "ZIP CRC failure")
        entries = [item.filename for item in archive.infolist() if not item.is_dir()]
        for name in entries:
            path = PurePosixPath(name)
            require(not path.is_absolute() and ".." not in path.parts, "Unsafe archive member")
        inventory_bytes = archive.read("FILES.sha256")
        require(digest(inventory_bytes) == manifest["basis"]["inventorySha256"], "Wrong inventory")
        inventory = {}
        for line in inventory_bytes.decode("utf-8").splitlines():
            checksum, path = line.split("  ", 1)
            require(path not in inventory, f"Duplicate member: {path}")
            inventory[path] = checksum
        require(len(inventory) == manifest["basis"]["membersVerified"], "Wrong member count")
        require(len(entries) == len(set(entries)) and set(entries) == set(inventory) | {"FILES.sha256"}, "Wrong member set")
        for path, checksum in inventory.items():
            require(digest(archive.read(path)) == checksum, f"Bad source member: {path}")
        archive.extractall(args.destination)
    source = args.destination.resolve() / "source"
    changed = manifest["overlay"]["files"]
    for row in changed:
        path = source / row["path"]
        expected = row["beforeSha256"]
        require(file_digest(path) == expected if expected else not path.exists(), f"Wrong preimage: {path}")
    subprocess.run(["git", "apply", "--check", str(overlay)], cwd=source, check=True)
    subprocess.run(["git", "apply", str(overlay)], cwd=source, check=True)
    changed_paths = {"source/" + row["path"]: row["afterSha256"] for row in changed}
    for path, checksum in (inventory | changed_paths).items():
        require(file_digest(args.destination / path) == checksum, f"Wrong postimage: {path}")
    target = manifest["target"]
    records = (HERE / "SOURCE-SHA256.txt").read_bytes()
    require(digest(records) == target["sourceInventorySha256"], "Inventory mismatch")
    expected = {path: value for value, path in (line.split("  ", 1) for line in records.decode().splitlines())}
    actual = {p.relative_to(source).as_posix(): file_digest(p) for p in source.rglob("*") if p.is_file()}
    require(actual == expected and len(actual) == target["sourceFiles"], "Source snapshot mismatch")
    for name, checksum in manifest["sdkPatches"].items():
        require(file_digest(HERE / name) == checksum, "SDK patch mismatch")
        (args.destination / name).write_bytes((HERE / name).read_bytes())
    print(json.dumps({"verifiedSourceFiles": len(actual)}))
    print(json.dumps({"status": "passed", "baselineSha256": manifest["basis"]["sha256"],
                      "overlaySha256": manifest["overlay"]["sha256"], "baselineMembers": len(inventory),
                      "verifiedPostimages": len(inventory | changed_paths)}, indent=2))


if __name__ == "__main__":
    main()
