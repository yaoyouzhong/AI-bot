#!/usr/bin/env python3
"""Verify metadata within each independently versioned component."""

from __future__ import annotations

import argparse
import hashlib
import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET
from artifact_names import name as artifact_name
from component_versions import components, desktop_platform, versions, release_target


ROOT = pathlib.Path(__file__).resolve().parents[1]


def check_retained_mac(root, version, mac_version):
    """Opt-in Windows-only releases pin the previous published Mac artifact."""
    bridge = components(root)["bridge"]
    platform = desktop_platform(root)
    if "retainedMac" not in bridge:
        if mac_version != version:
            raise SystemExit("mac-app/Info.plist version does not match VERSION")
        return
    if platform != "windows" or not isinstance(bridge["retainedMac"], dict):
        raise SystemExit("retainedMac requires an explicit Windows-only release")
    record = json.loads((root / "download-catalog.json").read_text(encoding="utf-8"))["downloads"]["macos"]
    prior = re.fullmatch(r"(\d+\.\d+\.)(\d+)", mac_version or "")
    if (not prior or version != prior[1] + str(int(prior[2]) + 1)
            or record["version"] != mac_version
            or record["file"] != artifact_name("macos", mac_version)
            or not re.fullmatch(r"v[0-9]+[.][0-9]+[.][0-9]+", record["tag"])
            or not re.fullmatch(r"[a-f0-9]{64}", record["sha256"])
            or type(record["size"]) is not int or record["size"] <= 0):
        raise SystemExit("Invalid retained Mac version or download")
    # Bind the catalog to the byte-for-byte, one-entry published checksum file.
    sums = f"{record['sha256']}  {record['file']}\n".encode("ascii")
    expected = dict(record, checksumsSha256=hashlib.sha256(sums).hexdigest(),
                    plistSha256=hashlib.sha256((root / "mac-app/Info.plist").read_bytes()).hexdigest())
    if bridge["retainedMac"] != expected:
        raise SystemExit("Retained Mac release pin mismatch")


def check_bridge(root, version):
    project = (root / "windows-app" / "AIBotBridge" / "AIBotBridge.csproj").read_text(
        encoding="utf-8"
    )
    match = re.search(r"<Version>([^<]+)</Version>", project)
    if not match or match.group(1) != version:
        raise SystemExit("AIBotBridge.csproj version does not match VERSION")

    plist = ET.parse(root / "mac-app" / "Info.plist").getroot()
    plist_dict = plist.find("dict")
    values = list(plist_dict) if plist_dict is not None else []
    mac_version = next(
        (values[index + 1].text for index, item in enumerate(values[:-1])
         if item.tag == "key" and item.text == "CFBundleShortVersionString"),
        None,
    )
    check_retained_mac(root, version, mac_version)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--tag", help="Optional tag such as v0.1.0")
    parser.add_argument("--component", choices=("bridge", "esp8266", "tab5", "all"), default="all")
    args = parser.parse_args()

    current = versions(ROOT)
    targets = set(current) if args.component == "all" else {args.component}
    if args.tag:
        component, tagged = release_target(args.tag, ROOT)
        target = "bridge" if component == "bundle" else component
        if tagged != current[target]:
            raise SystemExit(f"tag {args.tag!r} does not match {target} {current[target]}")
        if args.component != "all" and target not in targets:
            raise SystemExit("Tag component does not match --component")
        if args.component == "all":
            targets = {"bridge", "esp8266"} if component == "bundle" else {target}
    version = current["bridge"]

    if "bridge" in targets:
        check_bridge(ROOT, version)

    for component in sorted(targets):
        for name in components(ROOT)[component]["changelogs"]:
            text = (ROOT / name).read_text(encoding="utf-8")
            if not re.search(rf"^## {re.escape(current[component])} - \d{{4}}-\d{{2}}-\d{{2}}$", text, re.M):
                raise SystemExit(f"{name} has no section for {current[component]}")
        print(f"{component} version {current[component]} verified")
    return 0


if __name__ == "__main__":
    sys.exit(main())
