"""Resource contracts; native UI/application behavior is checked by each desktop."""
import importlib.util
import json
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("generate_desktop_ui_resources", ROOT / "scripts/generate_desktop_ui_resources.py")
generator = importlib.util.module_from_spec(spec)
spec.loader.exec_module(generator)


class DesktopUiResources(unittest.TestCase):
    def test_generated_native_files_match_reviewed_catalog(self):
        for path, content in generator.outputs().items():
            self.assertEqual(path.read_text(encoding="utf-8"), content, str(path))

    def test_windows_copy_override_keeps_macos_source(self):
        generated = generator.outputs()
        self.assertIn('<value>Start on startup</value>', generated[ROOT / "windows-app/AIBotBridge/Resources/DesktopUi.en.resx"])
        self.assertIn('"desktop.launch_at_login" = "Launch at login";', generated[ROOT / "mac-app/Sources/AIBotBridge/Resources/en.lproj/DesktopUi.strings"])

    def test_macos_only_copy_stays_out_of_windows(self):
        generated = generator.outputs()
        mac = generated[ROOT / "mac-app/Sources/AIBotBridge/Resources/en.lproj/DesktopUi.strings"]
        windows = generated[ROOT / "windows-app/AIBotBridge/Resources/DesktopUi.en.resx"]
        self.assertIn('"features.current_check"', mac)
        self.assertNotIn('features.current_check', windows)
        self.assertIn("bring the original idle chat", mac)
        self.assertNotIn("bring the original idle chat", windows)

    def test_explicit_lookups_use_known_keys(self):
        catalog = json.loads((ROOT / "resources/desktop-ui.json").read_text(encoding="utf-8"))
        for directory in ["windows-app/AIBotBridge", "mac-app/Sources/AIBotBridge"]:
            entries = catalog["entries"] | (catalog.get("macEntries", {}) if directory.startswith("mac-app/") else {})
            for path in (ROOT / directory).rglob("*"):
                if path.suffix not in {".cs", ".swift"} or any(v in path.name for v in ["SelfTest", "Validation"]):
                    continue
                for key in re.findall(r'UiText\.(?:Get|get|Format|format|text|Message)\("([^"\n]+)"', path.read_text(encoding="utf-8-sig")):
                    # Computed keys use explicit namespaces and stable IDs. Native
                    # tests exercise their actual enum/field combinations.
                    known = key in entries or key.endswith(".") and any(value.startswith(key) for value in entries)
                    self.assertTrue(known, f"{path}: unknown resource key or namespace {key}")

    def test_language_policy_has_no_content_lookup(self):
        entries = json.loads((ROOT / "resources/desktop-ui.json").read_text(encoding="utf-8"))["entries"]
        self.assertEqual(entries["common.save"], {"zh-CN": "保存", "en": "Save"})
        self.assertEqual(entries["language.saved"]["en"], "Saved. Interface language updated.")
        self.assertNotIn("Restart", entries["language.description"]["en"])
        # Content-rendering/data/protocol paths must never receive a translation lookup.
        for name in ["windows-app/AIBotBridge/LocalizedTextResources.cs", "mac-app/Sources/AIBotBridge/LocalizedTextResources.swift", "windows-app/AIBotBridge/StatusSnapshot.cs", "mac-app/Sources/AIBotBridge/StatusModel.swift"]:
            self.assertNotIn("UiText.", (ROOT / name).read_text(encoding="utf-8"), name)


if __name__ == "__main__":
    unittest.main()
