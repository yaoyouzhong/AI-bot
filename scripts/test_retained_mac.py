"""Offline release metadata controls. No real publishing or installation."""
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import check_version
import release_pipeline as pipe
from component_versions import components


class RetainedMac(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.win = self.root / "windows-app/AIBotBridge/AIBotBridge.csproj"
        self.mac = self.root / "mac-app/Info.plist"
        self.win.parent.mkdir(parents=True)
        self.mac.parent.mkdir()
        self.win.write_text("<Version>0.6.53</Version>")
        self.mac.write_text("<plist><dict><key>CFBundleShortVersionString</key><string>0.6.52</string></dict></plist>")
        self.record = dict(version="0.6.52", tag="v1.0.61", file="AI-bot-bridge-v0.6.52-macos-arm64.zip",
                           size=20919220, sha256="19793411acca2ce338e2685823d2fc0c7a38a23602b0ca4ef17f49aaa9989809")
        self.bridge = dict(desktopPlatform="windows", retainedMac=dict(self.record,
                           plistSha256=hashlib.sha256(self.mac.read_bytes()).hexdigest(),
                           checksumsSha256="a04f8d91bbcd10c18a1d530483c523bde21858dafff9b112f47f3962174fd29a"))

    def check(self):
        config = components()
        config["bridge"] = self.bridge
        (self.root / "release-manifest.json").write_text(json.dumps(dict(schemaVersion=1, components=config)))
        (self.root / "download-catalog.json").write_text(json.dumps(dict(downloads=dict(macos=self.record))))
        check_version.check_bridge(self.root, "0.6.53")

    def test_published_pin(self):
        self.check()
        for key, value in dict(sha256="a"*64, version="0.6.51", tag="v1.0.60", size=1, file="other.zip").items():
            with self.subTest(key=key), patch.dict(self.record, {key: value}), self.assertRaises(SystemExit):
                self.check()
        with patch.dict(self.bridge["retainedMac"], sha256="a"*64), self.assertRaises(SystemExit):
            self.check()

    def test_sources(self):
        for key in ("all", "macos"):
            with patch.dict(self.bridge, desktopPlatform=key), self.assertRaises(SystemExit):
                self.check()
        self.win.write_text("<Version>0.6.51</Version>")
        with self.assertRaises(SystemExit):
            self.check()
        self.win.write_text("<Version>0.6.53</Version>")
        self.mac.write_text(self.mac.read_text() + " ")
        with self.assertRaises(SystemExit):
            self.check()
        self.bridge = dict(desktopPlatform="all")
        with self.assertRaises(SystemExit):
            self.check()
        self.mac.write_text(self.mac.read_text().replace("0.6.52", "0.6.53"))
        self.check()

    def test_missing_or_wrong_platform_stamp(self):
        with patch.object(pipe, "components", return_value={"bridge": self.bridge}), \
                patch.object(pipe, "desktop_platform", return_value="windows"), \
                patch.object(pipe, "ROOT", self.root), patch.object(pipe, "versions", return_value={"bridge":"0.6.53","esp8266":"0.5.12"}):
            self.check()
            raw = self.root / "raw"
            raw.mkdir()
            args = (raw, self.root/"out", "bridge", "windows", "a"*40)
            with self.assertRaisesRegex(ValueError, "stamped Windows-only"):
                pipe.assemble(*args)
            for key in pipe.selected_keys("bridge", "windows"):
                (raw / pipe.names(key, "0.6.53")[0]).write_bytes(b"fixture")
            pipe.stamp(raw, "a"*40, "macos")
            with self.assertRaisesRegex(ValueError, "Windows build receipt"):
                pipe.assemble(*args, require_stamps=True)


if __name__ == "__main__":
    unittest.main()
