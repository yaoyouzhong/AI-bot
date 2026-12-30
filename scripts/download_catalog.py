"""Maintain the complete public download index; never publishes or uploads files."""
from __future__ import annotations

import argparse
import copy
import hashlib
import json
from pathlib import Path
import re
import urllib.request

from component_versions import release_target, desktop_platform, versions
from artifact_names import ESP_FLASH_TEMPLATE, TEMPLATES, names as artifact_names, match as match_artifact
from product_release import PRODUCT_ONLY_MARKER, valid_product_tag

ROOT = Path(__file__).resolve().parents[1]
REPO = "https://github.com/yaoyouzhong/AI-bot"
API = "https://api.github.com/repos/yaoyouzhong/AI-bot"
CATALOG = ROOT / "download-catalog.json"
HD_CATALOG = ROOT / "gallery-hd-downloads.json"
CENTER = REPO + "/blob/main/DOWNLOADS.md"
HD_GUIDE = REPO + "/blob/main/docs/GALLERY-HD.md"
FIRST_INSTALL_GUIDE = REPO + "/blob/main/docs/FIRST-INSTALL.zh.md"
INSTALL_DOWNLOADS = ("windows", "macos", "esp8266", "tab5-first", "tab5-upgrade")
# id: component, asset template, Chinese label, English label
SPECS = {
    "windows": ("bridge", TEMPLATES["windows"][0], "Windows 桥接 · Windows 10/11 x64", "Windows bridge · Windows 10/11 x64"),
    "macos": ("bridge", TEMPLATES["macos"][0], "Mac 桥接 · macOS 13+ / Apple Silicon", "Mac bridge · macOS 13+ / Apple Silicon"),
    "esp8266": ("esp8266", ESP_FLASH_TEMPLATE, "ESP8266 小屏 · 首刷／升级通用", "ESP8266 display · first install / upgrade"),
    "tab5-first": ("tab5", TEMPLATES["tab5-first"][0], "TAB5 · 出厂系统首次安装", "TAB5 · first install from factory system"),
    "tab5-upgrade": ("tab5", TEMPLATES["tab5-upgrade"][0], "TAB5 · 已有 AI-bot 升级", "TAB5 · upgrade existing AI-bot"),
    "calligraphy": ("gallery", TEMPLATES["calligraphy"][0], "每日书法 · 标准版", "Daily Calligraphy · standard"),
    "painting": ("gallery", TEMPLATES["painting"][0], "每日名画 · 标准版", "Daily Painting · standard"),
}
START, END = "<!-- downloads:start -->", "<!-- downloads:end -->"
# Public content editions; keep package versions/URLs/hashes untouched. These HD
# editions include the matching standard previews and guides. Unknown revisions
# retain their package version until their content edition is reviewed.
GALLERY_EDITIONS = {
    "painting": {"2026.10.14.1": "2026.1", "2026.10.16": "2026.1", "2026.11.12.1": "2026.2", "2026.12.07.3": "2026.3"},
    "calligraphy": {"2026.10.15.1": "2026.1", "2026.10.16": "2026.1", "2026.11.12.1": "2026.2", "2026.12.07.2": "2026.3"},
}


def gallery_edition(category, version):
    return GALLERY_EDITIONS.get(category, {}).get(version, version)


def request(url, method="GET"):
    req = urllib.request.Request(url, method=method, headers={"User-Agent": "AI-bot-download-check"})
    return urllib.request.urlopen(req, timeout=45)


def asset_url(item, filename=None):
    return f"{REPO}/releases/download/{item['tag']}/{filename or item['file']}"


def gallery_sidecar(key, version, tag, assets):
    """A product can add a gallery without replacing its original installer sums."""
    if key not in ("painting", "calligraphy") or not valid_product_tag(tag):
        return None
    name = artifact_names(key, version)[0]
    sidecar = name + ".sha256"
    if sidecar not in assets:
        return None
    if name not in assets:
        raise ValueError("Gallery checksum without its standard package")
    return sidecar


def checksum_name(item):
    if item.get("checksumFile") is not None:
        if item["checksumFile"] != item["file"] + ".sha256" or not item["file"].startswith("AI-bot-gallery-"):
            raise ValueError("Invalid gallery checksum filename")
        return item["checksumFile"]
    return item['file'] + '.sha256' if item['file'] == ESP_FLASH_TEMPLATE.format(version=item['version']) else 'SHA256SUMS.txt'


def display_size(size):
    return f"{size / 1024:.0f} KiB" if size < 1048576 else f"{size / 1048576:.0f} MiB"


def download_target(tag):
    """Gallery tags are independent of product/component version allocation."""
    if match := re.fullmatch(r"gallery-(\d{4}\.\d{2}\.\d{2}(?:\.\d+)?)", tag):
        return "gallery", match[1]
    return release_target(tag)


def validate(data):
    if data.get("schemaVersion") != 1 or set(data.get("downloads", {})) != set(SPECS):
        raise ValueError("Download index must contain all seven supported downloads")
    entries = data["downloads"]
    for key, (component, template, _, _) in SPECS.items():
        item = entries[key]
        version = item["version"]
        pattern = r"\d{4}\.\d{2}\.\d{2}(?:\.\d+)?" if component == "gallery" else r"\d+\.\d+\.\d+" + (r"-ui" if component == "tab5" else "")
        filenames = artifact_names(key, version)
        if key == 'esp8266':
            filenames = (ESP_FLASH_TEMPLATE.format(version=version), *filenames)
        if not re.fullmatch(pattern, version) or item["file"] not in filenames:
            raise ValueError(f"Wrong version/package for {key}")
        if "checksumFile" in item:
            if component != "gallery" or not valid_product_tag(item["tag"]) or not item["checksumFile"]:
                raise ValueError("Invalid gallery checksum scope")
            checksum_name(item)
        tag_component, tag_version = download_target(item["tag"])
        if tag_component == "gallery" and (component != "gallery" or tag_version != version):
            raise ValueError(f"Gallery tag and package disagree: {key}")
        if (component != "gallery" and not valid_product_tag(item["tag"]) and tag_component != "bundle"
                and (tag_component, tag_version) != (component, version)):
            raise ValueError(f"Tag and package disagree: {key}")
        if component in ("bridge", "esp8266") and tag_component == "bundle" and tag_version != version:
            raise ValueError(f"Legacy tag and package disagree: {key}")
        if not re.fullmatch(r"[0-9a-f]{64}", item["sha256"]) or not isinstance(item["size"], int) or item["size"] <= 0:
            raise ValueError(f"Missing size or SHA-256: {key}")
    # Desktop platforms may ship independently; first-install/OTA must still agree.
    for left, right in (("tab5-first", "tab5-upgrade"),):
        if any(entries[left][field] != entries[right][field] for field in ("tag", "version")):
            raise ValueError(f"Incomplete paired release: {left}, {right}")
    return data


def load():
    return validate(json.loads(CATALOG.read_text(encoding="utf-8")))


def validate_hd(data):
    """Normalize old shared identity and new independent identities without writing the index."""
    if data.get("schemaVersion") not in (1, 2) or set(data.get("collections", {})) != {"painting", "calligraphy"}:
        raise ValueError("HD index must contain both complete collections")
    legacy = data["schemaVersion"] == 1
    expected_fields = {"schemaVersion", "collections"} | ({"version", "tag"} if legacy else set())
    if set(data) != expected_fields:
        raise ValueError("Ambiguous HD index identity")
    collections = {}
    for key, original in data["collections"].items():
        item = dict(original)
        if legacy:
            if {"version", "tag", "manifestFile"} & item.keys():
                raise ValueError("Legacy HD index cannot override its shared identity")
            tag = data["tag"]
            item.update(version=data["version"], tag=tag,
                        manifestFile="HD-Gallery-parts-3.json" if tag.startswith("gallery-") else "HD-Gallery-parts.json")
        if set(item) != {"version", "tag", "manifestFile", "file", "size", "parts", "sha256"}:
            raise ValueError(f"Incomplete HD identity: {key}")
        component, version = download_target(item["tag"])
        if component == "gallery" and version != item["version"]:
            raise ValueError(f"HD gallery tag and package disagree: {key}")
        expected = artifact_names(key + "-hd", item["version"])
        if (item["file"] not in expected or type(item["size"]) is not int or item["size"] <= 0
                or type(item["parts"]) is not int or item["parts"] <= 0
                or not re.fullmatch(r"[0-9a-f]{64}", item["sha256"])
                or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]*\.json", item["manifestFile"])):
            raise ValueError(f"Invalid complete HD archive: {key}")
        collections[key] = item
    return {"schemaVersion": 2, "collections": collections}


def load_hd():
    return validate_hd(json.loads(HD_CATALOG.read_text(encoding="utf-8")))


def hd_archive(item, manifest):
    """Bind the selected archive and ordered part records to its complete identity."""
    if manifest.get("schema") != 1 or not isinstance(manifest.get("archives"), list):
        raise ValueError("Unsupported HD part manifest")
    archives = [a for a in manifest["archives"] if a["name"] == item["file"]]
    if len(archives) != 1:
        raise ValueError(f"Missing or ambiguous HD archive: {item['file']}")
    archive = archives[0]
    parts = archive["parts"]
    if not isinstance(parts, list) or not parts:
        raise ValueError("HD archive has no parts")
    if (archive.get("bytes"), archive.get("sha256"), len(parts)) != (item["size"], item["sha256"], item["parts"]):
        raise ValueError(f"Published HD manifest mismatch: {item['file']}")
    numbers = []
    for part in parts:
        match = re.fullmatch(re.escape(item["file"]) + r"\.part(\d{3,})", part["name"])
        if (not match or type(part["bytes"]) is not int or part["bytes"] <= 0
                or not re.fullmatch(r"[0-9a-f]{64}", part["sha256"])):
            raise ValueError(f"Invalid HD part: {item['file']}")
        numbers.append(int(match[1]))
    if (numbers != list(range(numbers[0], numbers[0] + len(numbers)))
            or numbers[0] < 1 or sum(part["bytes"] for part in parts) != item["size"]):
        raise ValueError(f"HD part order/size mismatch: {item['file']}")
    return archive


def prepare_hd_index(data, category, version, tag, original_size, original_sha256, manifest_path):
    """Preview a single-category index only after verifying the actual ordered parts."""
    if category not in ("painting", "calligraphy") or download_target(tag) != ("gallery", version):
        raise ValueError("Independent HD candidate requires its own gallery version/tag")
    manifest_path = Path(manifest_path)
    if manifest_path.is_symlink() or not manifest_path.is_file():
        raise ValueError("Expected local part manifest")
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    if len(manifest.get("archives", [])) != 1:
        raise ValueError("Expected one independent archive in the part manifest")
    archive = manifest["archives"][0]
    item = {"version": version, "tag": tag, "manifestFile": manifest_path.name,
            "file": archive["name"], "size": original_size, "parts": len(archive["parts"]),
            "sha256": original_sha256}
    preview = validate_hd(data)
    preview["collections"][category] = item
    preview = validate_hd(preview)
    archive = hd_archive(item, manifest)
    whole = hashlib.sha256()
    for part in archive["parts"]:
        path = manifest_path.parent / part["name"]
        if path.is_symlink() or not path.is_file() or path.stat().st_size != part["bytes"]:
            raise ValueError(f"Missing or invalid local HD part: {part['name']}")
        digest = hashlib.sha256()
        with path.open("rb") as stream:
            while block := stream.read(1024 * 1024):
                digest.update(block)
                whole.update(block)
        if digest.hexdigest() != part["sha256"]:
            raise ValueError(f"Local HD part hash mismatch: {part['name']}")
    if whole.hexdigest() != original_sha256:
        raise ValueError("Reassembled HD archive differs from the original")
    return preview


def public_releases():
    result = []
    for page in range(1, 101):
        with request(f"{API}/releases?per_page=100&page={page}") as response:
            batch = json.load(response)
        result.extend(r for r in batch if not r["draft"] and not r["prerelease"])
        if len(batch) < 100:
            return result
    raise ValueError("Release pagination limit reached")


def discover(releases):
    entries = {}
    for key, (component, template, _, _) in SPECS.items():
        candidates = []
        for release in releases:
            if release.get("draft") or release.get("prerelease"):
                continue
            try:
                tag_component, tag_version = download_target(release["tag_name"])
            except ValueError:
                continue
            product = valid_product_tag(release["tag_name"]) and PRODUCT_ONLY_MARKER in (release.get("body") or "")
            for asset in release["assets"]:
                compact = False
                if key == 'esp8266':
                    flash = re.fullmatch(r'AI-bot-esp8266-(\d+\.\d+\.\d+)-flash\.zip', asset['name'])
                    compact = flash is not None
                    match = (flash.group(1), 0) if flash else match_artifact(key, asset['name']) if product else None
                else:
                    match = match_artifact(key, asset["name"])
                if not match:
                    continue
                version, priority = match
                if tag_component == "gallery" and (component != "gallery" or tag_version != version):
                    continue
                if not product:
                    if component != "gallery" and tag_component != "bundle" and (tag_component, tag_version) != (component, version):
                        continue
                    if component in ("bridge", "esp8266") and tag_component == "bundle" and tag_version != version:
                        continue
                order = tuple(map(int, version.removesuffix("-ui").split(".")))
                candidates.append((order, compact, release["published_at"], -priority, release, asset, version))
        if not candidates:
            raise ValueError(f"No published package for {key}")
        _, _, _, _, release, asset, version = max(candidates, key=lambda c: c[:4])
        checksum = asset['name'] + '.sha256' if asset['name'] == ESP_FLASH_TEMPLATE.format(version=version) else 'SHA256SUMS.txt'
        names = [a["name"] for a in release["assets"]]
        sidecar = gallery_sidecar(key, version, release["tag_name"], names)
        if sidecar and (names.count(sidecar) != 1 or sidecar != asset["name"] + ".sha256"):
            raise ValueError("Ambiguous gallery checksum")
        if checksum not in names:
            raise ValueError(f"Missing checksum file for {key}")
        entries[key] = {"version": version, "tag": release["tag_name"], "file": asset["name"],
                        "size": asset["size"], "sha256": (asset.get("digest") or "").removeprefix("sha256:")}
        if sidecar:
            entries[key]["checksumFile"] = sidecar
    return validate({"schemaVersion": 1, "downloads": entries})


def update_index(releases, catalog):
    # Keep the original five Mac selections and their ordered history untouched.
    index = _native_index(releases, catalog, "macos", ("-macos-arm64.zip",))
    index["windows"] = _native_index(releases, catalog, "windows",
                                     ("-windows-x64-setup.exe", "-setup-win-x64.exe"))
    return index


def _native_index(releases, catalog, platform, suffixes):
    """Compact stable history. Keep ordering and competing formats for native tie breaks."""
    slots = (platform, "esp8266", "tab5-upgrade", "painting", "calligraphy")
    selected = [catalog["downloads"][key] for key in slots]
    stable = [r for r in releases if not r["draft"] and not r["prerelease"]]
    notes = {item["tag"] for item in selected[:3]}
    rows = []
    for release in stable:
        assets = release["assets"]
        packages = {a["name"] for a in assets if a["name"].endswith(
            suffixes + ("-flash.zip", "-firmware.zip", "-firmware-materials.zip", "-upgrade.zip"))
            or a["name"].startswith(("TAB5-upgrade-", "AI-bot-gallery-", "AI-bot-Daily")) and a["name"].endswith(".zip")}
        if not packages:
            continue
        wanted = packages | {name + ".sha256" for name in packages} | {"SHA256SUMS.txt"}
        tag = release["tag_name"]
        rows.append({"draft": False, "prerelease": False, "tag_name": tag,
                     "body": (release.get("body") or "") if tag in notes else "",
                     "assets": [{k: a[k] for k in ("name", "size", "browser_download_url")}
                                for a in assets if a["name"] in wanted]})
    payload = json.dumps(rows, ensure_ascii=False, separators=(",", ":"))
    return {"schema": 1, "head": stable[0]["id"], "files": [item["file"] for item in selected],
            "payload": payload, "sha256": hashlib.sha256(payload.encode()).hexdigest()}


def validate_update_index(data, index, *, releases=None):
    """Check committed native metadata; live verification also binds its head/history."""
    fields = {"schema", "head", "files", "payload", "sha256"}
    if (not isinstance(index, dict) or set(index) != fields | {"windows"}
            or len(json.dumps(index, ensure_ascii=False).encode()) > 512 * 1024):
        raise ValueError("Invalid native update index")
    for platform, entry in (("macos", index), ("windows", index["windows"])):
        slots = (platform, "esp8266", "tab5-upgrade", "painting", "calligraphy")
        selected = [data["downloads"][key] for key in slots]
        if (not isinstance(entry, dict)
                or set(entry) != fields | ({"windows"} if platform == "macos" else set())
                or type(entry["schema"]) is not int or entry["schema"] != 1
                or type(entry["head"]) is not int or entry["head"] <= 0
                or entry["head"] != index["head"]
                or entry["files"] != [item["file"] for item in selected]
                or not isinstance(entry["payload"], str)
                or not isinstance(entry["sha256"], str)
                or not re.fullmatch(r"[0-9a-f]{64}", entry["sha256"])
                or hashlib.sha256(entry["payload"].encode()).hexdigest() != entry["sha256"]):
            raise ValueError("Native update index identity/hash/selection mismatch")
        rows = json.loads(entry["payload"])
        if not isinstance(rows, list) or not rows:
            raise ValueError("Invalid native update history")
        packages = {}
        seen = set()
        for row in rows:
            if (not isinstance(row, dict) or set(row) != {"draft", "prerelease", "tag_name", "body", "assets"}
                    or row["draft"] is not False or row["prerelease"] is not False
                    or not isinstance(row["tag_name"], str)
                    or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]*", row["tag_name"])
                    or row["tag_name"] in seen or not isinstance(row["body"], str)
                    or not isinstance(row["assets"], list)):
                raise ValueError("Invalid native update release")
            seen.add(row["tag_name"])
            for asset in row["assets"]:
                if (not isinstance(asset, dict) or set(asset) != {"name", "size", "browser_download_url"}
                        or not isinstance(asset["name"], str)
                        or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]*", asset["name"])
                        or type(asset["size"]) is not int or asset["size"] <= 0
                        or asset["browser_download_url"] != asset_url({"tag": row["tag_name"]}, asset["name"])
                        or (row["tag_name"], asset["name"]) in packages):
                    raise ValueError("Invalid native update public asset")
                packages[row["tag_name"], asset["name"]] = asset
        for item in selected:
            pack = packages.get((item["tag"], item["file"]))
            if (pack is None or pack["size"] != item["size"]
                    or (item["tag"], checksum_name(item)) not in packages):
                raise ValueError("Native update package/checksum differs from catalog")
    if releases is not None and index != update_index(releases, data):
        raise ValueError("Native update index differs from public release head/history")
    return index


def check_update_index(data, *, releases=None):
    path = ROOT / "update-index.json"
    if path.is_symlink():
        raise ValueError("Unexpected update index link")
    return validate_update_index(data, json.loads(path.read_text(encoding="utf-8")), releases=releases)


def read_sums(item, filename="SHA256SUMS.txt"):
    with request(asset_url(item, filename)) as response:
        lines = response.read().decode("utf-8-sig").splitlines()
    sums = {}
    for line in lines:
        if match := re.fullmatch(r"([a-fA-F0-9]{64})\s+\*?(.+)", line):
            name = match[2]
            if name in sums:
                raise ValueError("Ambiguous published checksum: " + name)
            sums[name] = match[1].lower()
    return sums


def verify_hd_online(hd, releases, sums):
    stable = {r["tag_name"]: r for r in releases if not r.get("draft") and not r.get("prerelease")}
    manifests = {}
    for key, item in hd["collections"].items():
        tag = item["tag"]
        manifest_name = item["manifestFile"]
        if tag not in stable:
            raise ValueError(f"HD release is not public: {tag}")
        rows = stable[tag]["assets"]
        assets = {a["name"]: a for a in rows}
        if len(assets) != len(rows) or manifest_name not in assets or "SHA256SUMS.txt" not in assets:
            raise ValueError(f"Missing or ambiguous HD publication assets: {tag}")
        checksum = gallery_sidecar(key, item["version"], tag, assets) or "SHA256SUMS.txt"
        sum_key = (tag, checksum)
        if sum_key not in sums:
            sums[sum_key] = read_sums(item, checksum)
        checksums = sums[sum_key]
        def verify_asset(name, size, digest):
            asset = assets.get(name, {})
            if (asset.get("size") != size or checksums.get(name) != digest
                    or (asset.get("digest") and asset["digest"] != "sha256:" + digest)):
                raise ValueError(f"Published HD asset mismatch: {name}")
        identity = (tag, manifest_name)
        if identity not in manifests:
            with request(asset_url(item, manifest_name)) as response:
                raw = response.read()
            verify_asset(manifest_name, len(raw), hashlib.sha256(raw).hexdigest())
            manifests[identity] = json.loads(raw)
        archive = hd_archive(item, manifests[identity])
        for part in archive["parts"]:
            verify_asset(part["name"], part["bytes"], part["sha256"])
        print(f"OK HD {key}: complete archive and published part identities")


def verify_online(data, *, releases=None):
    if releases is None:
        releases = public_releases()
    latest = discover(releases)
    if latest != data:
        raise ValueError("Public downloads changed; run refresh and review the diff")
    from concurrent.futures import ThreadPoolExecutor
    entries=list(data["downloads"].items())
    unique={(item["tag"],checksum_name(item)):item for _,item in entries}
    def fetch(identity):
        checks=read_sums(unique[identity],identity[1])
        for key,item in entries:
            if (item["tag"],checksum_name(item))==identity and checks.get(item["file"])!=item["sha256"]:
                raise ValueError(f"Published checksum mismatch: {key}")
        return identity,checks

    def verify(entry):
        key,item=entry
        with request(asset_url(item), "HEAD") as response:
            if response.status != 200:
                raise ValueError(f"Download unavailable: {key}")
            length = response.headers.get("Content-Length")
            if length and int(length) != item["size"]:
                raise ValueError(f"Download size changed: {key}")
        print(f"OK {key}: public asset, checksum and download URL")
    with ThreadPoolExecutor(max_workers=4) as pool:
        sums=dict(pool.map(fetch,unique))
        list(pool.map(verify,entries))
    verify_hd_online(load_hd(), releases, sums)



def gallery_display_version(category, package_version, language="zh"):
    """Show content edition and package identity together when they differ."""
    edition = gallery_edition(category, package_version)
    if edition == package_version:
        return package_version
    return (f"{edition}（包 {package_version}）" if language == "zh"
            else f"{edition} (package {package_version})")

def table(data, language="zh", tag=None, *, install_only=False):
    entries = copy.deepcopy(data["downloads"])
    # Published product tags can group independently versioned downloads.
    # Keep the exact catalog rows, including verified asset sizes and names.
    changed = {key for key, item in entries.items() if item["tag"] == tag}
    if tag and not changed:
        component, version = download_target(tag)
        for key, (kind, template, _, _) in SPECS.items():
            if component != "gallery" and (kind == component or component == "bundle" and kind in ("bridge", "esp8266")):
                # Draft notes must not invent a download for an unselected platform.
                if (component == "bridge" and version == versions(ROOT)["bridge"]
                        and desktop_platform(ROOT) != "all" and key != desktop_platform(ROOT)):
                    continue
                entries[key] = {"tag": tag, "version": version, "file": template.format(version=version)}
                changed.add(key)
    zh = language == "zh"
    hd_catalog = {} if install_only else load_hd()
    hd = hd_catalog.get("collections", {})
    lines = ["| 用途 | 版本 | 下载 | SHA-256 |" if zh else "| Use | Version | Download | SHA-256 |", "| --- | --- | --- | --- |"]
    for key in INSTALL_DOWNLOADS if install_only else SPECS:
        spec = SPECS[key]
        item = entries[key]
        version = gallery_display_version(key, item["version"], language) + ((" · 本次发布" if zh else " · this release") if key in changed else "")
        label = "下载" if zh else "Download"
        if "size" in item:
            label += f" · {display_size(item['size'])}"
        lines.append(f"| {spec[2 if zh else 3]} | {version} | [{label}]({asset_url(item)}) | [SHA-256]({asset_url(item, checksum_name(item))}) |")
        if key in hd:
            collection = hd[key]
            title = spec[2].replace("标准版", "高清完整版") if zh else spec[3].replace("standard", "complete HD")
            label = ("下载" if zh else "Download") + f" · {collection['size'] / 1073741824:.2f} GiB"
            lines.append(f"| {title} | {gallery_display_version(key, collection['version'], language)} | [{label}]({HD_GUIDE}#download) | [SHA-256]({HD_GUIDE}#{key}) |")
    return "\n".join(lines)


def guidance(language):
    gallery = REPO + "/blob/main/docs/GALLERY-PACKS.md"
    if language == "zh":
        return f"[首次安装图文指南]({FIRST_INSTALL_GUIDE}) · [升级与排错]({REPO}/blob/main/docs/INSTALL.zh.md) · [书画精选图库]({gallery})"
    return f"[English quick start]({REPO}/blob/main/docs/QUICKSTART.en.md) · [Illustrated guide (中文)]({FIRST_INSTALL_GUIDE}) · [Artwork collections]({gallery})"


def block(data, language):
    rows = table(data, language).splitlines()
    app_title, gallery_title = ("程序与固件", "名画与书法") if language == "zh" else ("Apps and firmware", "Painting and calligraphy")
    apps = "\n".join(rows[:7])
    gallery = "\n".join(rows[:2] + rows[7:])
    gitee_label = "Gitee 最新程序与固件下载" if language == "zh" else "Latest app and firmware downloads on Gitee"
    gitee = f"[{gitee_label}](https://gitee.com/yaoyouzhong/ai-bot/releases)"
    return f"{START}\n### {app_title}\n\n{gitee}\n\n{apps}\n\n### {gallery_title}\n\n{gallery}\n\n{guidance(language)}\n{END}"


def sync(data, check=False):
    for lang, name, readme in (("zh", "DOWNLOADS.md", "README.md"), ("en", "DOWNLOADS.en.md", "README.en.md")):
        title = "# AI-bot 程序与固件下载\n\n[English](DOWNLOADS.en.md)" if lang == "zh" else "# AI-bot app and firmware downloads\n\n[简体中文](DOWNLOADS.md)"
        outputs = {ROOT / name: f"{title}\n\n{block(data, lang)}\n"}
        path = ROOT / readme
        text = path.read_text(encoding="utf-8")
        if text.count(START) != 1 or text.count(END) != 1:
            raise ValueError(f"Missing or duplicate generated download block in {readme}")
        outputs[path] = re.sub(re.escape(START) + r".*?" + re.escape(END), lambda _: block(data, lang), text, flags=re.S)
        for path, content in outputs.items():
            if check:
                if not path.exists() or path.read_text(encoding="utf-8") != content:
                    raise ValueError(f"Stale generated downloads: {path.name}; run sync")
            else:
                path.write_text(content, encoding="utf-8", newline="\n")
    if check:
        from homepage_release import check_catalog
        check_catalog(ROOT, data)


def release_intro(tag=None):
    center = (f"[首次安装图文 / Illustrated first install]({FIRST_INSTALL_GUIDE}) · "
              f"[完整下载中心]({CENTER}) · [All downloads]({REPO}/blob/main/DOWNLOADS.en.md)\n\n")
    if tag is None:
        return center
    labels = {
        "windows": "Windows 10/11 x64 安装器 / Windows installer",
        "macos": "Mac（Apple Silicon）/ Mac (Apple Silicon)",
        "esp8266": "ESP8266 小屏刷机包 / ESP8266 flash package",
        "tab5-first": "TAB5 首次安装 / TAB5 first install",
        "tab5-upgrade": "TAB5 已有 AI-bot 升级 / TAB5 upgrade",
    }
    entries = load()["downloads"]
    links = []
    for key in INSTALL_DOWNLOADS:
        item = entries[key]
        if item["tag"] != tag:
            continue
        size = display_size(item["size"])
        links.append(f"- [{labels[key]} · {size}]({asset_url(item)})")
    if not links:
        return center
    return "**推荐下载 / Recommended downloads**\n\n" + "\n".join(links) + "\n\n" + center


def verify_gitee_mirror(data):
    """Read-only mirror inventory/checksum gate, not a binary download proof."""
    from homepage_release import latest_tag
    tag = latest_tag(data)
    base = "https://gitee.com/yaoyouzhong/ai-bot"
    releases = []
    for page in range(1, 11):
        url = f"https://gitee.com/api/v5/repos/yaoyouzhong/ai-bot/releases?page={page}&per_page=100"
        with request(url) as response:
            rows = json.load(response)
        if not isinstance(rows, list):
            raise ValueError("Invalid Gitee public release response")
        releases.extend(rows)
        if len(rows) < 100:
            break
    else:
        raise ValueError("Gitee release list exceeds verification bound")
    stable = [r for r in releases if valid_product_tag(r["tag_name"]) and not r.get("prerelease") and not r.get("draft")]
    if not stable or max((r["tag_name"] for r in stable), key=lambda v: tuple(map(int, v[1:].split(".")))) != tag:
        raise ValueError("Gitee latest public product does not match the GitHub catalog")
    matches = [r for r in stable if r["tag_name"] == tag]
    if len(matches) != 1:
        raise ValueError("Gitee product release identity is ambiguous")
    expected = {data["downloads"][key]["file"]: data["downloads"][key]["sha256"] for key in INSTALL_DOWNLOADS}
    prefix = f"{base}/releases/download/{tag}/"
    attachments = {}
    for asset in matches[0]["assets"]:
        name, url = asset["name"], asset["browser_download_url"]
        if url in (f"{base}/archive/refs/tags/{tag}.zip", f"{base}/archive/refs/tags/{tag}.tar.gz") and name in (tag + ".zip", tag + ".tar.gz"):
            continue  # Gitee-generated Git archives, not uploaded payloads.
        if name in attachments or url != prefix + name:
            raise ValueError("Unexpected Gitee asset identity")
        attachments[name] = url
    if set(attachments) != set(expected) | {"SHA256SUMS.txt"}:
        raise ValueError("Gitee must contain only the current required app/firmware originals and SHA256SUMS")
    with request(attachments["SHA256SUMS.txt"]) as response:
        checksum = response.read(16385)
    if len(checksum) > 16384:
        raise ValueError("Unexpectedly large Gitee checksum manifest")
    records = {}
    for entry in checksum.decode("ascii").splitlines():
        digest, name = entry.split("  ", 1)
        if name in records or not re.fullmatch(r"[0-9a-f]{64}", digest):
            raise ValueError("Invalid Gitee checksum manifest")
        records[name] = digest
    if records != expected:
        raise ValueError("Gitee checksum manifest differs from the GitHub catalog")
    print(f"GITEE_MIRROR_METADATA_OK {tag} files={len(expected)}; asset bytes and public rendering not verified")


def main():
    global ROOT, CATALOG, HD_CATALOG
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, help="checkout containing the download documents")
    parser.add_argument("command", choices=("refresh", "sync", "check", "verify-online", "verify-gitee"))
    args = parser.parse_args()
    if args.root:
        ROOT = args.root.resolve()
        CATALOG = ROOT / "download-catalog.json"
        HD_CATALOG = ROOT / "gallery-hd-downloads.json"
    if args.command == "refresh":
        releases = public_releases()
        data = discover(releases)
        verify_online(data)
        index = ROOT / "update-index.json"
        if index.is_symlink():
            raise ValueError("Unexpected update index link")
        generated = validate_update_index(data, update_index(releases, data), releases=releases)
        index.write_text(json.dumps(generated, ensure_ascii=False) + "\n", encoding="utf-8")
        CATALOG.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    else:
        data = load()
        if args.command == "verify-online":
            releases = public_releases()
            verify_online(data, releases=releases)
            check_update_index(data, releases=releases)
        elif args.command == "verify-gitee":
            verify_gitee_mirror(data)
        else:
            sync(data, check=args.command == "check")
            if args.command == "check":
                check_update_index(data)
    print("DOWNLOAD_CATALOG_OK " + args.command)


if __name__ == "__main__":
    main()
