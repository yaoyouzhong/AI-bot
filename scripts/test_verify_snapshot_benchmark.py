import hashlib,tempfile,unittest
from pathlib import Path
import verify_snapshot_benchmark as v
class TestBenchmark(unittest.TestCase):
    def test_same_manifest_and_bytes_not_marker_only(self):
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp)
            for mode in ("legacy","batched"):
                directory=root/mode/"src";directory.mkdir(parents=True)
                data=b"source fixture";(directory/"VERSION").write_bytes(data)
                (directory/"SOURCE_FILES.sha256").write_text(hashlib.sha256(data).hexdigest()+"  VERSION\n",encoding="utf-8-sig")
            (root/"benchmark.json").write_text('{"source":"fixture"}')
            self.assertTrue(v.compare(root)["exactManifestAndActualBytesMatch"])
            (root/"batched/src/VERSION").write_bytes(b"changed")
            with self.assertRaisesRegex(ValueError,"bytes differ"):v.compare(root)
if __name__=="__main__":unittest.main()
