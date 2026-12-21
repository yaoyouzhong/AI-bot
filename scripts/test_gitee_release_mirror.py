"""Gitee adapter fixtures: no actual network, credentials, tags or releases."""
from copy import deepcopy
from pathlib import Path
import io
import hashlib
import tempfile
import threading
import unittest

import download_catalog as dc
import gitee_release_mirror as g

TAG="v1.0.57"
TARGET="a"*40
class Fake:
    def __init__(self):
        self.release=None;self.files={};self.created=0;self.promoted=0;self.uploaded=[];self.fail=None
        self.lock=threading.RLock();self.exists=True
    def get_release(self,tag):return deepcopy(self.release)
    def latest(self):return deepcopy(self.release) if self.release and not self.release["prerelease"] else None
    def commit(self,ref):
        if ref==TARGET:return {"sha":TARGET} if self.exists else None
        if ref==TAG:return {"sha":TARGET} if self.release else None
        raise AssertionError(ref)
    def create(self,tag,target,title,body):
        self.created+=1;self.release={"id":1,"tag_name":tag,"target_commitish":target,"name":title,"body":body,"prerelease":True}
        if self.fail=="create-lost":self.fail=None;raise g.APIError("create",None)
    def attachments(self,id):
        with self.lock:
            return [{"id":i+1,"name":n,"size":len(data),"browser_download_url":g.PUBLIC+"/releases/download/"+TAG+"/"+n}
                    for i,(n,data) in enumerate(self.files.items())]
    def upload(self,id,file):
        with self.lock:
            if self.fail=="denied":raise g.APIError("upload",403)
            assert file.name not in self.files
            self.files[file.name]=file.read_bytes();self.uploaded.append(file.name)
            if self.fail=="upload-lost":self.fail=None;raise g.APIError("upload",None)
    def promote(self,id,tag,target,title,body):
        self.promoted+=1;self.release["prerelease"]=False
        if self.fail=="promote-lost":self.fail=None;raise g.APIError("promote",None)
    def request(self,url):
        prefix=g.PUBLIC+"/releases/download/"+TAG+"/"
        if not url.startswith(prefix):raise AssertionError("Unexpected remote download: "+url)
        return io.BytesIO(self.files[url.removeprefix(prefix)])

class MirrorTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name);self.catalog=deepcopy(dc.load())
        self.local={}
        for slot in dc.INSTALL_DOWNLOADS:
            item=self.catalog["downloads"][slot]
            item["tag"]=TAG
            path=self.root/item["file"];data=("fixture:"+slot).encode()
            path.write_bytes(data);item.update(size=len(data),sha256=hashlib.sha256(data).hexdigest())
            self.local[path.name]=path
        self.client=Fake()
    def sync(self,execute=True,**kw):
        return g.sync(self.catalog,TAG,TARGET,"Fixture","Synthetic fixture only",self.root/"cache",
                      execute=execute,local_files=self.local,client=self.client,request=self.client.request,**kw)
    def test_slow_readback_fails_before_promotion(self):
        from unittest.mock import patch
        with patch.object(g.time,"monotonic",side_effect=(i*121 for i in range(100))):
            with self.assertRaisesRegex(TimeoutError,"readback"):
                self.sync()
        self.assertFalse(self.client.promoted)
        self.assertTrue(self.client.release["prerelease"])
        self.assertTrue(self.sync()["verifiedBytes"])
        self.assertEqual(len(set(self.client.uploaded)),len(self.client.uploaded))

    def test_dry_run_no_writes_or_downloads(self):
        r=self.sync(False)
        self.assertFalse(r["execute"]);self.assertFalse(r["verifiedBytes"])
        self.assertFalse((self.root/"cache").exists())
        self.assertEqual(self.client.created,0)
    def test_full_and_idempotent_public_retry(self):
        r=self.sync()
        self.assertTrue(r["verifiedBytes"])
        self.assertEqual(self.client.created,1);self.assertEqual(self.client.promoted,1)
        self.assertEqual(len(self.client.uploaded),6);self.assertEqual(self.client.uploaded[-1],"SHA256SUMS.txt")
        # Retry must not restage or upload a single byte to Gitee.
        for path in self.local.values():path.unlink()
        self.assertTrue(self.sync()["reused"]);self.assertEqual(len(self.client.uploaded),6)
    def test_upload_permission_stops_and_same_prerelease_resumes(self):
        self.client.fail="denied"
        with self.assertRaisesRegex(g.APIError,"HTTP 403"):self.sync()
        self.assertTrue(self.client.release["prerelease"]);self.assertEqual(self.client.promoted,0)
        self.client.fail=None;self.assertTrue(self.sync()["public"])
        self.assertEqual(self.client.created,1);self.assertEqual(len(self.client.uploaded),6)
    def test_interrupted_response_is_checked_not_duplicate_upload(self):
        for fail in ("create-lost","upload-lost","promote-lost"):
            with self.subTest(fail=fail):
                self.client=Fake();self.client.fail=fail
                self.assertTrue(self.sync()["public"])
                self.assertEqual(self.client.created,1);self.assertEqual(len(self.client.uploaded),6);self.assertEqual(self.client.promoted,1)
    def test_source_missing_or_existing_wrong_attachment_stop(self):
        self.client.exists=False
        with self.assertRaisesRegex(ValueError,"source not mirrored"):self.sync()
        self.assertEqual(self.client.created,0)
        self.client.exists=True;self.sync()
        name=next(iter(self.local));self.client.files[name]=b"x"*len(self.client.files[name])
        with self.assertRaisesRegex(ValueError,"digest mismatch"):self.sync()
        self.assertEqual(len(self.client.uploaded),6)
    def test_current_public_guard_prevents_mutation(self):
        def stale():raise ValueError("Github Latest changed")
        with self.assertRaisesRegex(ValueError,"Latest changed"):self.sync(latest_guard=stale)
        self.assertEqual(self.client.created,0)
if __name__=="__main__":unittest.main()
