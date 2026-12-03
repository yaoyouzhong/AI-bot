"""Check provenance against real Git commits and trailer formatting."""

from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


CHECKER = Path(__file__).with_name("check_commit_origin.py").resolve()
PLATFORM = "AutoLoop-Source-Platform:"
DEVICE = "AutoLoop-Source-Device:"


class CommitOriginTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.repo = Path(temporary.name)
        self.git("init", "-q")
        self.base = self.commit()

    def git(self, *arguments, message=None):
        result = subprocess.run(
            ["git", "-c", "user.name=Origin Fixture", "-c", "user.email=origin@example.invalid",
             "-c", f"core.hooksPath={self.repo / 'empty-hooks'}", *arguments],
            cwd=self.repo, text=True, input=message, capture_output=True, check=True,
        )
        return result.stdout.strip()

    def commit(self, *trailers):
        message = "Fixture commit\n\n" + "\n".join(trailers)
        self.git("commit", "--allow-empty", "--no-gpg-sign", "--cleanup=verbatim", "-F", "-", message=message)
        return self.git("rev-parse", "HEAD")

    def check(self, base, head):
        return subprocess.run(
            [sys.executable, str(CHECKER), "--base", base, "--head", head],
            cwd=self.repo, text=True, capture_output=True,
        )

    def test_one_platform_and_device_per_commit(self):
        self.commit(f"{PLATFORM} windows", f"{DEVICE} office-windows")
        self.commit(f"{PLATFORM} macos", f"{DEVICE} office-mac")
        head = self.commit(f"{PLATFORM} cloud", f"{DEVICE} codex-cloud-aibot")
        result = self.check(self.base, head)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("Commit origin verified: 3", result.stdout)

    def test_missing_or_duplicate_fields_are_rejected(self):
        windows = f"{PLATFORM} windows"
        device = f"{DEVICE} office-windows"
        cases = {
            "unknown platform": (f"{PLATFORM} other", device),
            "cloud invalid device": (f"{PLATFORM} cloud", f"{DEVICE} Bad Alias"),
            "cloud missing device": (f"{PLATFORM} cloud",),
            "cloud conflicting platform": (f"{PLATFORM} cloud", windows, device),
            "missing platform": (device,),
            "missing device": (windows,),
            "empty platform": (PLATFORM, device),
            "empty device": (windows, DEVICE),
            "repeated platform": (windows, windows, device),
            "conflicting platforms": (windows, f"{PLATFORM} macos", device),
            "repeated device": (windows, device, device),
            "empty platform before value": (PLATFORM, windows, device),
            "empty platform after value": (windows, PLATFORM, device),
            "empty device before value": (windows, DEVICE, device),
            "empty device after value": (windows, device, DEVICE),
        }
        for case, trailers in cases.items():
            with self.subTest(case=case):
                previous = self.git("rev-parse", "HEAD")
                head = self.commit(*trailers)
                result = self.check(previous, head)
                self.assertNotEqual(result.returncode, 0, result.stdout)
                self.assertIn(head[:12], result.stderr)


if __name__ == "__main__":
    unittest.main()
