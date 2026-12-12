"""Fixture checks for batched release snapshot; no actual build or installation."""
from pathlib import Path
import tempfile,unittest,hashlib
from unittest.mock import patch
import snapshot_release_source as snap

class SnapshotTests(unittest.TestCase):
    def test_inventory_same_exclusions_and_exact_actual_bytes(self):
        raw=b"VERSION\0scripts/a.py\0docs/README.md\0tab5/unused\0docs/art-guides/excluded\0"
        with tempfile.TemporaryDirectory() as temp:
            # Match snapshot() even when Windows uses an 8.3 temp directory.
            root=Path(temp).resolve();repo=root/"repo";repo.mkdir()
            for n in ("VERSION","scripts/a.py","docs/README.md"):
                target=repo/n;target.parent.mkdir(exist_ok=True,parents=True);target.write_bytes(n.encode())
            with patch.object(snap,"git",return_value=raw):
                names=snap.inventory(repo)
            self.assertEqual(set(names),{"VERSION","scripts/a.py","docs/README.md"})
            dest=root/"snapshot"
            values=snap.copy_snapshot(repo,dest,names)
            self.assertEqual(set(values),set(names))
            for n in names:
                self.assertEqual(values[n],hashlib.sha256((repo/n).read_bytes()).hexdigest())
                self.assertEqual((dest/n).read_bytes(),(repo/n).read_bytes())
            self.assertEqual(set((dest/"SOURCE_FILES.sha256").read_text().splitlines()),
                             {f"{values[n]}  {n}" for n in names})
    def test_missing_source_and_case_collision_stop(self):
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp);repo=root/"repo";repo.mkdir()
            with patch.object(snap,"git",return_value=b"Foo\0foo\0"):
                with self.assertRaisesRegex(ValueError,"case-colliding"):snap.inventory(repo)
            with self.assertRaisesRegex(ValueError,"Missing"):snap.copy_snapshot(repo,root/"out",["missing"])
    def test_only_previously_excluded_firmware_zips_are_omitted(self):
        archives = ["docs/development/TAB5-0.2.89-ui-source.zip",
                    "docs/development/tab5-327-source/AI-bot-tab5-0.2.327-ui-source.zip",
                    "docs/development/tab5-318-r4-source/source-overlay.zip"]
        retained = ["VERSION", archives[1] + ".sha256", "docs/development/tab5-327-source/README.md",
                    "docs/development/tab5-329-google-quota/google-quota.patch", "docs/other.zip"]
        def inventory(paths):
            with patch.object(snap, "git", return_value="\0".join(paths).encode()):
                return snap.inventory(Path("."))
        self.assertEqual(inventory(archives + retained), sorted(retained))
        with self.assertRaisesRegex(ValueError, "case-colliding"):
            inventory(archives + [archives[0].upper()] + retained)
        with self.assertRaisesRegex(ValueError, "Empty"):
            inventory(archives)

    def test_dirty_checkout_stops(self):
        with patch.object(snap,"git",side_effect=[b"a"*40+b"\n",b" M file\0"]):
            with self.assertRaisesRegex(ValueError,"clean"):snap.clean_source(Path("."))
if __name__=="__main__":unittest.main()
