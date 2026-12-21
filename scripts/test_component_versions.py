"""Regress independent version lines, tag routing and per-component payloads."""
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile

import check_version
from component_versions import ROOT, components, versions, release_target
from prepare_release_assets import prepare, user_payload, validate_tab5


class ComponentVersionTests(unittest.TestCase):
    def test_independent_versions_and_tag_routing(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            records = components()
            records["bridge"].pop("retainedMac", None)  # Synthetic dual-platform release
            records["bridge"]["desktopPlatform"] = "all"
            (root / "release-manifest.json").write_text(json.dumps({"schemaVersion": 1, "components": records}))
            expected = {"bridge": "2.0.0", "esp8266": "0.5.0", "tab5": "0.2.89-ui"}
            for name, record in records.items():
                path = root / record["versionFile"]
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(expected[name])
                for filename in record["changelogs"]:
                    path = root / filename
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_text(f"## {expected[name]} - 2026-10-03\n\n- Fixture.\n")
            self.assertEqual(expected, versions(root))
            for component, tag in (("bridge", "v2.0.0"), ("esp8266", "esp8266-v0.5.0"), ("tab5", "tab5-v0.2.89-ui")):
                self.assertEqual((component, expected[component]), release_target(tag, root))
            self.assertEqual(("bridge", "2.0.0"), release_target("bridge-v2.0.0", root))
            self.assertEqual(("bundle", "0.5.0"), release_target("v0.5.0", root))
            self.assertEqual(("bridge", "0.5.1"), release_target("v0.5.1", root))
            self.assertEqual(("bridge", "0.6.10"), release_target("v0.6.10", root))
            for tag in ("tab5-vbroken", "unknown-v2.0.0", "esp8266-v../0.5.0"):
                with self.assertRaises(ValueError):
                    release_target(tag, root)
            project = root / "windows-app/AIBotBridge/AIBotBridge.csproj"
            project.parent.mkdir(parents=True)
            project.write_text("<Project><Version>2.0.0</Version></Project>")
            plist = root / "mac-app/Info.plist"
            plist.parent.mkdir()
            plist.write_text("<plist><dict><key>CFBundleShortVersionString</key><string>2.0.0</string></dict></plist>")
            with patch.object(check_version, "ROOT", root), patch.object(sys, "argv", ["check_version", "--tag", "v2.0.0"]):
                self.assertEqual(0, check_version.main())
            with patch.object(check_version, "ROOT", root), patch.object(sys, "argv", ["check_version", "--tag", "esp8266-v2.0.0"]):
                with self.assertRaises(SystemExit):
                    check_version.main()
            # An unrelated bridge release still being prepared must not block an ESP tag.
            project.unlink()
            plist.unlink()
            for filename in records["bridge"]["changelogs"]:
                (root/filename).unlink()
            with patch.object(check_version, "ROOT", root), patch.object(sys, "argv", ["check_version", "--tag", "esp8266-v0.5.0"]):
                self.assertEqual(0, check_version.main())


class ComponentPayloadTests(unittest.TestCase):
    current = {"bridge": "0.6.0", "esp8266": "0.5.0", "tab5": "0.2.89-ui"}
    bridge_names = ["AIBotBridge-0.6.0-setup-win-x64.exe", "AIBotBridge-0.6.0-local-candidate-win-x64.zip",
                    "AIBotBridge-0.6.0-local-candidate-macos-arm64.zip", "AI-bot-0.6.0-source.zip"]
    esp_names = ["AI-bot-0.5.0-firmware-materials.zip"]

    def seed(self, directory, names):
        for name in names:
            data = name.encode()
            if name.endswith("-macos-arm64.zip"):
                with zipfile.ZipFile(directory / name, "w") as archive:
                    archive.writestr("README.md", data)
                data = (directory / name).read_bytes()
            else:
                (directory / name).write_bytes(data)
            (directory / (name+".sha256")).write_text(f"{hashlib.sha256(data).hexdigest()}  {name}\n")

    def test_bridge_only_and_esp_only_need_no_other_component_packages(self):
        for component, names, count in (("bridge", self.bridge_names, 3), ("esp8266", self.esp_names, 3)):
            with self.subTest(component=component), tempfile.TemporaryDirectory() as temp:
                directory = Path(temp) / "audit"
                directory.mkdir()
                self.seed(directory, names)
                prepare(directory, self.current[component], "a"*40, component=component, versions=self.current)
                output = Path(temp) / "public"
                user_payload(directory, output, component)
                self.assertEqual(count, len(list(output.iterdir())))
                self.assertFalse(any("source.zip" in p.name or p.suffix == ".sha256" for p in output.iterdir()))
                for line in (output / "SHA256SUMS.txt").read_text().splitlines():
                    expected, filename = line.split("  ", 1)
                    self.assertEqual(expected, hashlib.sha256((output / filename).read_bytes()).hexdigest())

    def test_canonical_packages_keep_only_firmware_update_alias(self):
        from artifact_names import COMPONENT_KEYS, name, names
        for component in ("bridge", "esp8266"):
            with self.subTest(component=component), tempfile.TemporaryDirectory() as temp:
                directory = Path(temp) / "audit"
                directory.mkdir()
                version = self.current[component]
                self.seed(directory, [name(key, version) for key in COMPONENT_KEYS[component]])
                prepare(directory, version, "a"*40, component=component, versions=self.current)
                output = Path(temp) / "public"
                user_payload(directory, output, component)
                key = "windows" if component == "bridge" else "esp8266"
                canonical, legacy = names(key, version)[:2]
                self.assertEqual((output / canonical).read_bytes(), (directory / canonical).read_bytes())
                if component == "esp8266":
                    self.assertEqual((output / canonical).read_bytes(), (output / legacy).read_bytes())
                else:
                    self.assertFalse((output / legacy).exists())
                self.assertFalse(any("local-candidate" in path.name for path in output.iterdir()))

    def test_legacy_bundle_uses_independent_firmware_name(self):
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp)
            self.seed(directory, self.bridge_names+self.esp_names)
            prepare(directory, "0.6.0", "a"*40, versions=self.current)
            record = json.loads((directory/"BUILD.json").read_text())
            self.assertEqual(self.current, record["componentVersions"])

    def test_payload_rejects_added_files_or_rewritten_hashes(self):
        for change in ("extra", "rewrite"):
            with self.subTest(change=change), tempfile.TemporaryDirectory() as temp:
                directory = Path(temp) / "audit"
                directory.mkdir()
                self.seed(directory, self.esp_names)
                prepare(directory, "0.5.0", "a"*40, component="esp8266", versions=self.current)
                if change == "extra":
                    (directory/"private.txt").write_text("unexpected")
                else:
                    name = self.esp_names[0]
                    data = b"rewritten package"
                    (directory/name).write_bytes(data)
                    (directory/(name+".sha256")).write_text(f"{hashlib.sha256(data).hexdigest()}  {name}\n")
                output = Path(temp)/"public"
                with self.assertRaises(ValueError):
                    user_payload(directory, output, "esp8266")
                self.assertFalse(output.exists())

    def test_tab5_image_notes_factory_and_public_source_must_match(self):
        version = "0.2.89-ui"
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            directory = root/"audit"
            directory.mkdir()
            image = bytearray(128)
            image[48:48+len(version)] = version.encode()
            sha = hashlib.sha256(image).hexdigest()
            notes = {"version": version, "sha256": sha}
            with zipfile.ZipFile(directory/f"TAB5-upgrade-{version}.zip", "w") as z:
                z.writestr("aibot_tab5.bin", image)
                z.writestr("aibot_tab5.bin.notes.json", json.dumps(notes))
            first = {"version": version, "imageSha256": sha, "segments": [{"name": "application.bin", "sha256": sha, "offset": 0, "size": len(image)}]}
            with zipfile.ZipFile(directory/f"TAB5-first-install-{version}.zip", "w") as z:
                z.writestr("factory.bin", image)
                z.writestr("manifest.json", json.dumps(first))
            source = root/f"docs/development/TAB5-{version}-source.zip"
            source.parent.mkdir(parents=True)
            with zipfile.ZipFile(source, "w") as z:
                z.writestr("SOURCE-MANIFEST.json", json.dumps({"version": version, "applicationSha256": sha}))
            with patch("prepare_release_assets.ROOT", root):
                validate_tab5(directory, version)
                external = root / "candidate-source.zip"
                source.rename(external)
                validate_tab5(directory, version, source=external)
                with zipfile.ZipFile(source, "w") as z:
                    z.writestr("SOURCE-MANIFEST.json", json.dumps({"version": version, "applicationSha256": "wrong"}))
                with self.assertRaises(ValueError):
                    validate_tab5(directory, version, source=source)
                notes["version"] = "0.2.90-ui"
                with zipfile.ZipFile(directory/f"TAB5-upgrade-{version}.zip", "w") as z:
                    z.writestr("aibot_tab5.bin", image)
                    z.writestr("aibot_tab5.bin.notes.json", json.dumps(notes))
                with self.assertRaises(ValueError):
                    validate_tab5(directory, version, source=external)


if __name__ == "__main__":
    unittest.main()
