"""Download completeness and component release isolation regressions."""
import copy
import io
import hashlib
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import download_catalog as catalog
from product_release import PRODUCT_ONLY_MARKER, valid_product_tag


class DownloadCatalogTests(unittest.TestCase):
    def setUp(self):
        self.data = catalog.load()

    def test_committed_native_index_is_checked_by_metadata_ci(self):
        catalog.check_update_index(self.data)

    def native_index_fixture(self):
        rows = self.releases()
        for number, row in enumerate(rows):
            row["id"] = 100 + number
            for asset in row["assets"]:
                asset.setdefault("size", 100)
                asset["browser_download_url"] = catalog.asset_url({"tag": row["tag_name"]}, asset["name"])
        return rows, catalog.update_index(rows, self.data)

    def test_native_index_rejects_bad_hash_selection_and_rehashed_public_url(self):
        rows, original = self.native_index_fixture()
        catalog.validate_update_index(self.data, original, releases=rows)
        for mode in ("mac-hash", "windows-hash", "platform", "url", "size", "checksum"):
            with self.subTest(mode=mode):
                index = copy.deepcopy(original)
                if mode == "mac-hash":
                    index["sha256"] = "0" * 64
                elif mode == "windows-hash":
                    index["windows"]["sha256"] = "0" * 64
                elif mode == "platform":
                    index["files"][0] = index["windows"]["files"][0]
                else:
                    parsed = json.loads(index["payload"])
                    target = self.data["downloads"]["macos"]
                    release = next(r for r in parsed if r["tag_name"] == target["tag"])
                    asset = next(a for a in release["assets"] if a["name"] == target["file"])
                    if mode == "url":
                        asset["browser_download_url"] = "https://example.invalid/" + asset["name"]
                    elif mode == "size":
                        asset["size"] += 1
                    else:
                        release["assets"] = [a for a in release["assets"] if a["name"] != catalog.checksum_name(target)]
                    index["payload"] = json.dumps(parsed)
                    index["sha256"] = hashlib.sha256(index["payload"].encode()).hexdigest()
                with self.assertRaises(ValueError):
                    catalog.validate_update_index(self.data, index)

    def test_native_index_live_head_and_history_cannot_be_self_attested(self):
        rows, index = self.native_index_fixture()
        changed = copy.deepcopy(index)
        changed["head"] = changed["windows"]["head"] = 999
        with self.assertRaisesRegex(ValueError, "public release"):
            catalog.validate_update_index(self.data, changed, releases=rows)
        changed = copy.deepcopy(index)
        parsed = json.loads(changed["payload"])
        parsed[0]["body"] += " changed"
        changed["payload"] = json.dumps(parsed)
        changed["sha256"] = hashlib.sha256(changed["payload"].encode()).hexdigest()
        with self.assertRaisesRegex(ValueError, "public release"):
            catalog.validate_update_index(self.data, changed, releases=rows)

    def test_native_index_check_command_requires_the_committed_file(self):
        with TemporaryDirectory() as temporary, patch.object(catalog, "ROOT", Path(temporary)):
            with self.assertRaises(FileNotFoundError):
                catalog.check_update_index(self.data)

    def test_update_index_stable_independent_and_compact(self):
        rows = self.releases()
        for i, row in enumerate(rows):
            row.update(id=100+i, body="notes")
            for asset in row["assets"]:
                asset.setdefault("size", 100)
                asset["browser_download_url"] = catalog.asset_url({"tag": row["tag_name"]}, asset["name"])
        hidden = [dict(rows[0], id=1, body="private", draft=True),
                  dict(rows[0], id=2, body="preview", prerelease=True)]
        index = catalog.update_index(hidden + rows, self.data)
        self.assertEqual(index["head"], 100)
        self.assertEqual(index["sha256"], hashlib.sha256(index["payload"].encode()).hexdigest())
        entries = json.loads(index["payload"])
        names = {a["name"] for item in entries for a in item["assets"]}
        self.assertNotIn("private", index["payload"])
        self.assertNotIn("preview", index["payload"])
        self.assertNotIn(self.data["downloads"]["windows"]["file"], names)
        win = index["windows"]
        self.assertEqual(win["head"], index["head"])
        self.assertEqual(win["files"], [self.data["downloads"]["windows"]["file"], *index["files"][1:]])
        self.assertEqual(win["sha256"], hashlib.sha256(win["payload"].encode()).hexdigest())
        win_names = {a["name"] for row in json.loads(win["payload"]) for a in row["assets"]}
        self.assertTrue(set(win["files"]) <= win_names)
        self.assertNotIn(index["files"][0], win_names)
        self.assertNotIn(self.data["downloads"]["tab5-first"]["file"], names)
        for key, name in zip(("macos", "esp8266", "tab5-upgrade", "painting", "calligraphy"), index["files"], strict=True):
            item = self.data["downloads"][key]
            self.assertEqual(name, item["file"])
            self.assertIn(name, names)
            self.assertIn(catalog.checksum_name(item), names)

    def test_gallery_checksum_is_separate_from_installer_sums(self):
        item = self.data["downloads"]["painting"]
        item.update(tag="v1.0.63", checksumFile=item["file"] + ".sha256")
        releases = self.releases()
        self.assertEqual(catalog.discover(releases), self.data)
        self.assertEqual(catalog.checksum_name(item), item["file"] + ".sha256")
        self.assertEqual(catalog.checksum_name(self.data["downloads"]["windows"]), "SHA256SUMS.txt")
        assets = next(r["assets"] for r in releases if r["tag_name"] == item["tag"])
        assets.append({"name": item["checksumFile"]})
        with self.assertRaisesRegex(ValueError, "Ambiguous"):
            catalog.discover(releases)
        item["checksumFile"] = "../unrelated"
        with self.assertRaisesRegex(ValueError, "checksum"):
            catalog.validate(self.data)

    def next_gallery_version(self):
        parts = max(tuple(map(int, self.data["downloads"][key]["version"].split(".")))
                    for key in ("painting", "calligraphy"))
        revision = parts[3] + 1 if len(parts) == 4 else 1
        return f"{parts[0]:04d}.{parts[1]:02d}.{parts[2]:02d}.{revision}"

    def releases(self):
        releases = {}
        for entry in self.data["downloads"].values():
            tag = entry["tag"]
            release = releases.setdefault(tag, {
                "tag_name": tag,
                "body": PRODUCT_ONLY_MARKER if valid_product_tag(tag) else "",
                "published_at": "2026-10-08",
                "draft": False,
                "prerelease": False,
                "assets": [{"name": "SHA256SUMS.txt"}],
            })
            release["assets"].append({"name": entry["file"], "size": entry["size"], "digest": "sha256:" + entry["sha256"]})
            if catalog.checksum_name(entry) != 'SHA256SUMS.txt':
                release['assets'].append({'name': catalog.checksum_name(entry)})
        return list(releases.values())

    def test_gitee_latest_programs_and_firmware_only_with_original_sha256(self):
        from homepage_release import latest_tag
        tag = latest_tag(self.data)
        base = "https://gitee.com/yaoyouzhong/ai-bot"
        expected = {self.data["downloads"][key]["file"]: self.data["downloads"][key]["sha256"]
                    for key in catalog.INSTALL_DOWNLOADS}
        assets = [{"name":n, "browser_download_url":f"{base}/releases/download/{tag}/{n}"}
                  for n in [*expected, "SHA256SUMS.txt"]]
        assets.append({"name":tag+".zip","browser_download_url":f"{base}/archive/refs/tags/{tag}.zip"})
        rows = [{"tag_name":tag,"prerelease":False,"assets":assets}]
        checksums = "".join(f"{digest}  {name}\n" for name,digest in expected.items()).encode()
        def check(releases=rows, manifest=checksums):
            with patch.object(catalog,"request",side_effect=[io.BytesIO(json.dumps(releases).encode()),io.BytesIO(manifest)]):
                catalog.verify_gitee_mirror(self.data)
        check()
        for bad in (assets[:-2], assets + [{"name":"gallery-hd.zip","browser_download_url":f"{base}/releases/download/{tag}/gallery-hd.zip"}],
                    assets + [assets[0]]):
            with self.assertRaises(ValueError):
                check([dict(rows[0],assets=bad)])
        with self.assertRaises(ValueError): check(manifest=checksums.replace(next(iter(expected.values())).encode(),b"0"*64,1))
        with self.assertRaises(ValueError): check([dict(rows[0],prerelease=True)])

    def test_independent_gallery_tag_updates_only_calligraphy_and_never_draft(self):
        version = self.next_gallery_version()
        tag = "gallery-" + version
        file = catalog.artifact_names("calligraphy", version)[0]
        item = {"version": version, "tag": tag, "file": file, "size": 123, "sha256": "a"*64}
        release = {"tag_name": tag, "published_at": "2027-01-01", "draft": False,
                   "prerelease": False, "assets": [{"name": file, "size": 123, "digest": "sha256:"+"a"*64},
                    {"name": "SHA256SUMS.txt"}, {"name": "AI-bot-bridge-v99.0.0-windows-x64-setup.exe", "size": 1, "digest": "sha256:"+"b"*64},
                    {"name": "AI-bot-gallery-painting-standard-2099.01.01.zip", "size": 1, "digest": "sha256:"+"b"*64}]}
        expected = copy.deepcopy(self.data)
        expected["downloads"]["calligraphy"] = item
        self.assertEqual(catalog.discover(self.releases() + [release]), expected)
        for flag in ("draft", "prerelease"):
            self.assertEqual(catalog.discover(self.releases() + [{**release, flag: True}]), self.data)
        for language in ("zh", "en"):
            self.assertEqual(catalog.table(self.data, language, tag=tag), catalog.table(self.data, language))
            before = catalog.table(self.data, language).splitlines()
            after = catalog.table(expected, language).splitlines()
            self.assertEqual([i for i,(a,b) in enumerate(zip(before,after)) if a != b], [7])

    def test_hd_legacy_normalization_and_mixed_version_are_isolated(self):
        legacy = json.loads(catalog.HD_CATALOG.read_text())
        normalized = catalog.validate_hd(legacy)
        self.assertEqual(catalog.validate_hd(normalized), normalized)
        if legacy["schemaVersion"] == 1:
            for key, item in legacy["collections"].items():
                entry = normalized["collections"][key]
                self.assertEqual({k: entry[k] for k in item}, item)
                self.assertEqual(entry["tag"], legacy["tag"])
        changed = copy.deepcopy(normalized)
        version = self.next_gallery_version()
        changed["collections"]["calligraphy"].update(version=version, tag="gallery-"+version,
            file=catalog.artifact_names("calligraphy-hd", version)[0], manifestFile="HD-Gallery-parts.json",
            size=6319924890, parts=6, sha256="a"*64)
        self.assertEqual(catalog.validate_hd(changed)["collections"]["painting"], normalized["collections"]["painting"])
        for language in ("zh", "en"):
            before = catalog.table(self.data, language).splitlines()
            with patch.object(catalog, "load_hd", return_value=catalog.validate_hd(changed)):
                after = catalog.table(self.data, language).splitlines()
            self.assertEqual([i for i,(a,b) in enumerate(zip(before,after)) if a != b], [8])
        for invalid in ({"manifestFile": "../wrong.json"}, {"tag": "gallery-2000.01.01"}, {"parts": 0},
                        {"file": normalized["collections"]["painting"]["file"]}):
            bad = copy.deepcopy(changed)
            bad["collections"]["calligraphy"].update(invalid)
            with self.assertRaises(ValueError):
                catalog.validate_hd(bad)

    def test_prepare_independent_hd_preview_checks_actual_six_parts(self):
        from upload_release_resumable import split
        with TemporaryDirectory() as root:
            root = Path(root)
            version = self.next_gallery_version()
            name = catalog.artifact_names("calligraphy-hd", version)[0]
            original = root/name
            original.write_bytes(b"abcdef"*10)
            parts = root/"parts"
            manifest = split([original],parts,10)
            path = parts/"HD-Gallery-parts.json"
            path.write_text(json.dumps(manifest))
            before = catalog.load_hd()
            sha = hashlib.sha256(original.read_bytes()).hexdigest()
            args = (before,"calligraphy",version,"gallery-"+version,60,sha,path)
            preview = catalog.prepare_hd_index(*args)
            self.assertEqual(preview["collections"]["painting"],before["collections"]["painting"])
            self.assertEqual(preview["collections"]["calligraphy"]["parts"],6)
            self.assertEqual(preview["collections"]["calligraphy"]["sha256"],sha)
            with self.assertRaisesRegex(ValueError,"Published HD manifest mismatch"):
                catalog.prepare_hd_index(before,"calligraphy",version,"gallery-"+version,60,"a"*64,path)
            broken = copy.deepcopy(manifest)
            broken["archives"][0]["parts"].reverse()
            path.write_text(json.dumps(broken))
            with self.assertRaisesRegex(ValueError,"order/size mismatch"):
                catalog.prepare_hd_index(*args)
            path.write_text(json.dumps(manifest))
            # Same-size corruption must be detected; no original is rewritten.
            part = parts/manifest["archives"][0]["parts"][2]["name"]
            part.write_bytes(b"x"*10)
            with self.assertRaisesRegex(ValueError,"hash mismatch"):
                catalog.prepare_hd_index(*args)
            self.assertEqual(original.read_bytes(),b"abcdef"*10)
            self.assertEqual(catalog.load_hd(),before)

    def test_hd_online_reads_separate_manifests_and_checks_published_parts(self):
        # Small synthetic release records only. Use old real manifest metadata and a new six-part fixture.
        old_manifest = json.loads((catalog.ROOT/"scripts/Gallery-HD-candidate.json").read_text())
        old = {"schemaVersion":1,"version":"2026.11.12.1","tag":"gallery-2026.11.12.1",
               "collections": {key: {"file": a["name"], "size": a["bytes"], "sha256": a["sha256"], "parts":len(a["parts"])}
                   for key, a in zip(("painting","calligraphy"),old_manifest["archives"])}}
        new = catalog.validate_hd(old)
        painting = new["collections"]["painting"]
        version = self.next_gallery_version()
        item = new["collections"]["calligraphy"]
        name = catalog.artifact_names("calligraphy-hd",version)[0]
        item.update(version=version,tag="gallery-"+version,manifestFile="HD-Gallery-parts.json",
                    file=name,size=60,parts=6,sha256="a"*64)
        new_manifest = {"schema":1,"archives":[{"name":name,"bytes":60,"sha256":"a"*64,
            "parts":[{"name":f"{name}.part{i:03d}","bytes":10,"sha256":"b"*64} for i in range(1,7)]}]}
        replies, releases = {}, []
        for entry, manifest in [(painting,old_manifest),(item,new_manifest)]:
            raw=json.dumps(manifest).encode()
            archive=catalog.hd_archive(entry,manifest)
            manifest_name=entry["manifestFile"]
            records=[{"name":manifest_name,"bytes":len(raw),"sha256":hashlib.sha256(raw).hexdigest()},*archive["parts"]]
            # Legacy server may not have digests; checksums still bind every part.
            assets=[{"name":r["name"],"size":r["bytes"],"digest":None if entry is painting else "sha256:"+r["sha256"]} for r in records]
            assets.append({"name":"SHA256SUMS.txt"})
            releases.append({"tag_name":entry["tag"],"assets":assets,"draft":False,"prerelease":False})
            replies[catalog.asset_url(entry,manifest_name)] = raw
            replies[catalog.asset_url(entry,"SHA256SUMS.txt")] = "".join(f"{r['sha256']}  {r['name']}\n" for r in records).encode()
        def request(url):
            return io.BytesIO(replies[url])
        with patch.object(catalog,"request",side_effect=request) as requests:
            catalog.verify_hd_online(catalog.validate_hd(new),releases,{})
            self.assertEqual(requests.call_count,4)
            migrated = copy.deepcopy(new)
            entry = migrated["collections"]["painting"]
            migrated_rows = copy.deepcopy(releases)
            row = migrated_rows[0]
            row["tag_name"] = entry["tag"] = "v1.0.63"
            name = catalog.artifact_names("painting", entry["version"])[0]
            row["assets"].extend([{"name": name}, {"name": name + ".sha256"}])
            replies[catalog.asset_url(entry,entry["manifestFile"])] = replies[catalog.asset_url(painting,painting["manifestFile"])]
            sidecar = catalog.asset_url(entry,name + ".sha256")
            replies[sidecar] = replies[catalog.asset_url(painting,"SHA256SUMS.txt")]
            catalog.verify_hd_online(migrated,migrated_rows,{})
            replies[sidecar] = b""
            with self.assertRaisesRegex(ValueError,"Published HD asset mismatch"):
                catalog.verify_hd_online(migrated,migrated_rows,{})
            releases[1]["assets"][1]["digest"] = "sha256:"+"c"*64
            with self.assertRaisesRegex(ValueError,"Published HD asset mismatch"):
                catalog.verify_hd_online(new,releases,{})
            releases[1]["draft"] = True
            with self.assertRaisesRegex(ValueError,"not public"):
                catalog.verify_hd_online(new,releases,{})

    def test_missing_download_and_mismatched_pair_are_rejected(self):
        for key in catalog.SPECS:
            data = copy.deepcopy(self.data)
            del data["downloads"][key]
            with self.assertRaises(ValueError):
                catalog.validate(data)
        data = copy.deepcopy(self.data)
        data["downloads"]["tab5-first"].update(version="99.0.0-ui", tag="tab5-v99.0.0-ui", file="TAB5-first-install-99.0.0-ui.zip")
        with self.assertRaisesRegex(ValueError, "Incomplete paired release"):
            catalog.validate(data)

    def test_gallery_content_editions_preserve_package_identity(self):
        before = copy.deepcopy(self.data)
        hd = catalog.load_hd()
        for language in ("zh", "en"):
            rows = catalog.table(self.data, language).splitlines()
            for key in ("painting", "calligraphy"):
                item = self.data["downloads"][key]
                index = next(i for i, row in enumerate(rows) if catalog.asset_url(item) in row)
                self.assertIn(catalog.gallery_display_version(key, item["version"], language), rows[index])
                self.assertIn(item["version"], rows[index])
                self.assertIn(catalog.gallery_display_version(key, hd["collections"][key]["version"], language), rows[index + 1])
                self.assertIn(hd["collections"][key]["version"], rows[index + 1])
                self.assertIn(item["file"], rows[index])
        self.assertEqual(before, self.data)
        for key in ("painting", "calligraphy"):
            self.assertEqual(catalog.gallery_edition(key, "2026.10.16"), "2026.1")
            self.assertEqual(catalog.gallery_edition(key, "2026.11.12.1"), "2026.2")
        self.assertEqual(catalog.gallery_edition("painting", "2026.10.18"), "2026.10.18")
        self.assertEqual(catalog.gallery_edition("windows", "0.6.8"), "0.6.8")

    def test_stable_discovery_ignores_drafts_prereleases_and_wrong_tags(self):
        releases = self.releases()
        for flags in ({"draft": True}, {"prerelease": True}, {"tag_name": "esp8266-v99.0.0"}):
            invalid = {"tag_name": "v99.0.0", "published_at": "2027-01-01", "draft": False, "prerelease": False,
                       "assets": [{"name": "AIBotBridge-99.0.0-setup-win-x64.exe", "size": 10, "digest": "sha256:" + "a"*64}], **flags}
            releases.append(invalid)
        self.assertEqual(catalog.discover(releases), self.data)

    def test_product_version_does_not_replace_independent_component_versions(self):
        releases = self.releases()
        replaced_files = {self.data['downloads'][key]['file'] for key in ('windows', 'tab5-first', 'tab5-upgrade')}
        for existing in releases:
            existing['assets'] = [asset for asset in existing['assets'] if asset['name'] not in replaced_files]
        bridge = 'AI-bot-bridge-v0.6.21-windows-x64-setup.exe'
        firmware = 'AI-bot-tab5-0.2.321-ui-upgrade.zip'
        first = 'AI-bot-tab5-0.2.321-ui-first-install.zip'
        def release(tag, names):
            return {'tag_name':tag, 'published_at':'2027-01-01', 'draft':False, 'prerelease':False,
                    'assets':[{'name':name, 'size':10, 'digest':'sha256:' + 'a'*64} for name in names]}
        releases += [release('bridge-v0.6.21', [bridge, 'SHA256SUMS.txt']),
                     release('tab5-v0.2.321-ui', [first, firmware, 'SHA256SUMS.txt']),
                     release('v0.6.22', [bridge, first, firmware, 'SHA256SUMS.txt'])]
        found = catalog.discover(releases)['downloads']
        self.assertEqual((found['windows']['version'], found['windows']['tag']), ('0.6.21', 'bridge-v0.6.21'))
        self.assertEqual((found['tab5-upgrade']['version'], found['tab5-upgrade']['tag']), ('0.2.321-ui', 'tab5-v0.2.321-ui'))
        self.assertEqual(found['macos'], self.data['downloads']['macos'])

    def test_windows_only_release_preserves_current_mac_download(self):
        releases = self.releases() + [{"tag_name": "v99.0.0", "published_at": "2020-01-01", "draft": False, "prerelease": False,
            "assets": [{"name": "AIBotBridge-99.0.0-setup-win-x64.exe", "size": 10, "digest": "sha256:"+"a"*64}, {"name": "SHA256SUMS.txt"}]}]
        result = catalog.discover(releases)
        self.assertEqual(result["downloads"]["windows"]["version"], "99.0.0")
        self.assertEqual(result["downloads"]["macos"], self.data["downloads"]["macos"])
        for language in ("zh", "en"):
            rendered = catalog.table(result, language, tag="v99.0.0")
            self.assertIn(catalog.asset_url(self.data["downloads"]["macos"]), rendered)
            self.assertNotIn("macos-arm64.zip", "\n".join(row for row in rendered.splitlines() if "v99.0.0" in row))
            self.assertEqual(rendered.count("本次发布" if language == "zh" else "this release"), 1)

    def test_single_product_discovers_independent_versions_and_esp_full_fallback(self):
        windows = "AI-bot-bridge-v99.0.1-windows-x64-setup.exe"
        full = "AI-bot-esp8266-9.0.1-firmware.zip"
        flash = "AI-bot-esp8266-9.0.1-flash.zip"
        product = {"tag_name": "v99.0.3", "body": PRODUCT_ONLY_MARKER, "published_at": "2027-01-01",
                   "draft": False, "prerelease": False}
        def selected(*files):
            product["assets"] = [{"name": name, "size": 10, "digest": "sha256:" + "a"*64} for name in files]
            return catalog.discover(self.releases() + [product])["downloads"]
        downloads = selected(windows, full, flash, flash + ".sha256", "SHA256SUMS.txt")
        self.assertEqual((downloads["windows"]["tag"], downloads["windows"]["version"]),
                         ("v99.0.3", "99.0.1"))
        self.assertEqual((downloads["esp8266"]["tag"], downloads["esp8266"]["file"]), ("v99.0.3", flash))
        rendered = catalog.table({"downloads": downloads}, "en", tag=product["tag_name"])
        for key in ("windows", "esp8266"):
            release_row = next(line for line in rendered.splitlines() if catalog.asset_url(downloads[key]) in line)
            self.assertIn(downloads[key]["version"] + " · this release", release_row)
            self.assertIn(catalog.display_size(downloads[key]["size"]), release_row)
        self.assertNotIn("99.0.3 · this release", rendered)
        self.assertEqual(selected(full, "SHA256SUMS.txt")["esp8266"]["file"], full)

    def test_gallery_table_exposes_exact_installed_package_versions(self):
        hd = catalog.load_hd()["collections"]
        for language, label in (("zh", "包"), ("en", "package")):
            rows = catalog.table(self.data, language).splitlines()
            for key in ("painting", "calligraphy"):
                standard = self.data["downloads"][key]
                index = next(i for i, row in enumerate(rows) if catalog.asset_url(standard) in row)
                for item, row in ((standard, rows[index]), (hd[key], rows[index+1])):
                    version = item["version"]
                    self.assertIn(version, row)
                    if catalog.gallery_edition(key, version) != version:
                        self.assertIn(f"{label} {version}", row)
            self.assertEqual(catalog.gallery_display_version("painting", "2099.01.01", language), "2099.01.01")

    def test_desktop_draft_links_only_the_selected_platform(self):
        version = "99.0.0"
        for platform, retained in (("windows", "macos"), ("macos", "windows")):
            with (self.subTest(platform=platform),
                  patch.object(catalog, "desktop_platform", return_value=platform),
                  patch.object(catalog, "versions", return_value={"bridge": version})):
                rendered = catalog.table(self.data, tag="v" + version)
                self.assertIn(catalog.asset_url(self.data["downloads"][retained]), rendered)
                self.assertIn(catalog.SPECS[platform][1].format(version=version), rendered)
                self.assertEqual(rendered.count("本次发布"), 1)

    def test_mac_only_release_preserves_current_windows_download(self):
        releases = self.releases() + [{"tag_name": "v99.0.0", "published_at": "2027-01-01", "draft": False, "prerelease": False,
            "assets": [{"name": "AI-bot-bridge-v99.0.0-macos-arm64.zip", "size": 10, "digest": "sha256:"+"b"*64}, {"name": "SHA256SUMS.txt"}]}]
        result = catalog.discover(releases)
        self.assertEqual(result["downloads"]["macos"]["version"], "99.0.0")
        self.assertEqual(result["downloads"]["windows"], self.data["downloads"]["windows"])

    def test_gallery_revision_is_discovered_and_preserves_other_components(self):
        version = self.next_gallery_version()
        release = {"tag_name": "tab5-v0.2.156-ui", "published_at": "2026-10-09", "draft": False,
                   "prerelease": False, "assets": [{"name": "SHA256SUMS.txt"}]}
        expected = copy.deepcopy(self.data)
        for key in ("painting", "calligraphy"):
            entry = expected["downloads"][key]
            entry.pop("checksumFile", None)  # The next release uses only its own aggregate sums.
            entry.update(version=version, tag=release["tag_name"],
                         file=catalog.SPECS[key][1].format(version=version))
            release["assets"].append({"name": entry["file"], "size": entry["size"],
                                      "digest": "sha256:" + entry["sha256"]})
        self.assertEqual(catalog.discover(self.releases() + [release]), expected)
        release["draft"] = True
        self.assertEqual(catalog.discover(self.releases() + [release]), self.data)

    def test_curated_gallery_names_are_discovered_without_changing_firmware(self):
        version = self.next_gallery_version()
        release = {"tag_name": "tab5-v0.2.156-ui", "published_at": "2026-10-09", "draft": False,
                   "prerelease": False, "assets": [{"name": "SHA256SUMS.txt"}]}
        expected = copy.deepcopy(self.data)
        for key in ("painting", "calligraphy"):
            entry = expected["downloads"][key]
            entry.pop("checksumFile", None)  # The next release uses only its own aggregate sums.
            entry.update(version=version, tag=release["tag_name"],
                         file=catalog.artifact_names(key, version)[1])
            release["assets"].append({"name": entry["file"], "size": entry["size"],
                                      "digest": "sha256:" + entry["sha256"]})
        self.assertEqual(catalog.discover(self.releases() + [release]), expected)
        release["draft"] = True
        self.assertEqual(catalog.discover(self.releases() + [release]), self.data)

    def test_missing_checksum_and_corrupt_published_checksum_are_rejected(self):
        releases = self.releases()
        releases[0]["assets"] = [a for a in releases[0]["assets"] if a["name"] != "SHA256SUMS.txt"]
        with self.assertRaisesRegex(ValueError, "Missing checksum"):
            catalog.discover(releases)
        with patch.object(catalog, "public_releases", return_value=self.releases()), patch.object(catalog, "request", return_value=io.BytesIO(b"invalid\n")):
            with self.assertRaisesRegex(ValueError, "checksum mismatch"):
                catalog.verify_online(self.data)

    def test_compact_firmware_requires_its_own_checksum(self):
        releases = self.releases()
        entry = self.data['downloads']['esp8266']
        if catalog.checksum_name(entry) == 'SHA256SUMS.txt':
            self.skipTest('No published compact package in catalog')
        self.assertEqual(catalog.discover(releases)['downloads']['esp8266'], entry)
        release = next(r for r in releases if r['tag_name'] == entry['tag'])
        release['assets'] = [a for a in release['assets'] if a['name'] != catalog.checksum_name(entry)]
        with self.assertRaisesRegex(ValueError, 'Missing checksum'):
            catalog.discover(releases)

    def test_component_release_changes_only_its_own_downloads(self):
        for tag, changed in (("v99.0.0", {"windows", "macos"}), ("esp8266-v99.0.0", {"esp8266"}),
                             ("tab5-v99.0.0-ui", {"tab5-first", "tab5-upgrade"})):
            rendered = catalog.table(self.data, tag=tag)
            for key, item in self.data["downloads"].items():
                if key not in changed:
                    self.assertIn(catalog.asset_url(item), rendered)
                else:
                    self.assertNotIn(catalog.asset_url(item), rendered)
            self.assertEqual(rendered.count("本次发布"), len(changed))
            self.assertEqual(rendered.count("[SHA-256]"), 9)
        self.assertEqual(self.data, catalog.load())

    def test_download_labels_use_matching_action_and_size_for_standard_and_hd(self):
        hd = catalog.load_hd()
        for language in ("zh", "en"):
            rows = catalog.table(self.data, language).splitlines()
            for key, collection in hd["collections"].items():
                standard = next(i for i, row in enumerate(rows) if catalog.asset_url(self.data["downloads"][key]) in row)
                row = rows[standard + 1]
                self.assertIn(catalog.HD_GUIDE + "#download", row)
                self.assertIn(catalog.HD_GUIDE + "#" + key, row)
                action = "下载" if language == "zh" else "Download"
                self.assertIn(f"[{action} · {collection['size'] / 1073741824:.2f} GiB]({catalog.HD_GUIDE}#download)", row)
                self.assertNotIn(".part", row)
                # Complete archives are merged locally, not single published ZIP assets.
                self.assertNotIn(catalog.asset_url(collection), row)
            for item in self.data["downloads"].values():
                size = f"{item['size'] / 1024:.0f} KiB" if item['size'] < 1048576 else f"{item['size'] / 1048576:.0f} MiB"
                self.assertIn(f"[{action} · {size}]({catalog.asset_url(item)})", "\n".join(rows))

    def test_readmes_and_centers_match_index(self):
        catalog.sync(self.data, check=True)

    def test_public_downloads_include_apps_firmware_and_artwork(self):
        entries = self.data["downloads"]
        for lang in ("zh", "en"):
            public = catalog.block(self.data, lang)
            for key in ("windows", "macos", "esp8266", "tab5-first", "tab5-upgrade"):
                self.assertIn(catalog.asset_url(entries[key]), public)
            self.assertEqual(public.count("[SHA-256]"), 9)
            for key in ("calligraphy", "painting"):
                self.assertIn(catalog.asset_url(entries[key]), public)
            self.assertIn(catalog.HD_GUIDE, public)
        releases = self.releases() + [{
            "tag_name": "esp8266-v99.0.0", "published_at": "2026-11-10",
            "assets": [{"name": "AI-bot-esp8266-99.0.0-firmware.zip", "size": 100, "digest": "sha256:" + "a" * 64},
                       {"name": "SHA256SUMS.txt"}],
        }]
        self.assertEqual(catalog.discover(releases)["downloads"]["esp8266"], entries["esp8266"])

    def test_canonical_names_win_over_compatibility_aliases_at_same_version(self):
        releases = self.releases()
        expected = copy.deepcopy(self.data)
        for key, entry in expected["downloads"].items():
            if key == 'esp8266' and catalog.checksum_name(entry) != 'SHA256SUMS.txt':
                continue
            entry["file"] = catalog.artifact_names(key, entry["version"])[0]
            release = next(r for r in releases if r["tag_name"] == entry["tag"])
            release["assets"].append({"name": entry["file"], "size": entry["size"], "digest": "sha256:" + entry["sha256"]})
        self.assertEqual(catalog.discover(releases), expected)

    def test_published_release_keeps_verified_sizes_without_reusing_draft_sizes(self):
        for key in ("windows", "macos", "esp8266", "tab5-first", "tab5-upgrade"):
            item = self.data["downloads"][key]
            for language in ("zh", "en"):
                rendered = catalog.table(self.data, language, tag=item["tag"])
                row = next(line for line in rendered.splitlines() if catalog.asset_url(item) in line)
                size = f"{item['size'] / 1024:.0f} KiB" if item['size'] < 1048576 else f"{item['size'] / 1048576:.0f} MiB"
                self.assertIn(size, row)
        draft = catalog.table(self.data, tag="v99.0.0")
        for line in draft.splitlines():
            if "v99.0.0" in line:
                self.assertNotIn("MiB", line)


if __name__ == "__main__":
    unittest.main()
