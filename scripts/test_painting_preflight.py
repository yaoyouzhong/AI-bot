import hashlib
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest
from unittest.mock import patch
import zipfile

import painting_preflight as p
import release_sync_audit as audit
import upload_release_resumable as u


class Preflight(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = self.root = Path(tmp.name)
        self.version = '2026.12.23.16'
        self.standard = root / f'AI-bot-gallery-painting-standard-{self.version}.zip'
        self.pack('annual')
        hd = root / f'AI-bot-gallery-painting-hd-{self.version}.zip'
        hd.write_bytes(b'123456789')
        self.data = u.split([hd], root/'parts', 5)
        self.index = root/'parts'/'HD-Gallery-parts.json'
        self.index.write_text(json.dumps(self.data))
        self.sha = u.digest(hd)

    def pack(self, category):
        with zipfile.ZipFile(self.standard,'w') as z:
            z.writestr('PACK.json',json.dumps(dict(works=366,collection=category,version=self.version)))
            z.writestr('catalog.json',json.dumps([dict(id=i) for i in range(366)]))

    def prepare(self):
        return p.prepare(self.root,self.version,u.digest(self.standard),self.sha,u.digest(self.index),self.root/'out')

    def test_all_four_sums_and_no_full_archive(self):
        files, manifest = self.prepare()
        self.assertEqual(len(files),5)
        side = self.standard.name+'.sha256'
        self.assertEqual(set(files[side].read_text().splitlines()),
                         {u.digest(v)+'  '+k for k,v in files.items() if k!=side})
        self.assertEqual(self.prepare()[1],manifest)
        files[side].write_text('incomplete')
        with self.assertRaisesRegex(ValueError,'checksums'): self.prepare()

    def test_private_rejected(self):
        self.pack('full')
        with self.assertRaisesRegex(ValueError,'annual'): self.prepare()

    def test_corrupt_part(self):
        next((self.root/'parts').glob('*.part001')).write_bytes(b'00000')
        with self.assertRaisesRegex(ValueError,'digest'): self.prepare()

    def test_wrong_full_hash(self):
        self.sha='0'*64
        self.data['archives'][0]['sha256']=self.sha
        self.index.write_text(json.dumps(self.data))
        with self.assertRaisesRegex(ValueError,'Reassembled'): self.prepare()

    def test_extra_metadata(self):
        self.data['private']='x'
        self.index.write_text(json.dumps(self.data))
        with self.assertRaisesRegex(ValueError,'metadata'): self.prepare()

    def test_draft_resume_exact_id(self):
        paths, manifest=self.prepare()
        remote=dict(id=7,target_commitish='abc',tag_name='v1.0.64',draft=True,prerelease=False,assets=[])
        calls=[]
        def cli(args,**kw):
            if '--input' in args:
                self.assertNotIn('--clobber',args)
                self.assertIn('/releases/7/assets?',args[3])
                path=Path(args[-1])
                calls.append(path.name)
                remote['assets'].append(dict(name=path.name,id=len(calls),size=path.stat().st_size,
                                             state='uploaded',digest='sha256:'+u.digest(path)))
                if len(calls)==1: raise ConnectionError()
            return SimpleNamespace(stdout=json.dumps(remote))
        def send():
            u.upload('owner/repo','v1.0.64',self.root,manifest,self.root/'state.json',
                     require_draft=True,pinned=(7,'abc'),paths=paths)
        with patch.object(u,'run_cli',side_effect=cli),patch.object(u.time,'sleep'):
            for field,bad in [('id',8),('draft',False),('target_commitish','xyz'),('prerelease',True)]:
                with patch.dict(remote,{field:bad}),self.assertRaises(ValueError):send()
            self.assertFalse(calls)
            send()
            send()
            remote['assets'][0]['digest']='sha256:bad'
            with self.assertRaisesRegex(ValueError,'Conflicting'):send()
            self.assertCountEqual(calls,manifest)

    def test_ignore_drafts_and_paginate(self):
        draft=dict(draft=True,prerelease=False)
        with patch.object(audit,'cli_metadata',side_effect=[[draft]*100,[dict(draft=False,prerelease=True),dict(draft=False,prerelease=False)]]):
            self.assertEqual(len(audit.stable_index()),1)

    def test_latest_redirect_is_independent(self):
        from unittest.mock import MagicMock
        reply=MagicMock()
        reply.__enter__.return_value.status=200
        reply.__enter__.return_value.geturl.return_value='https://github.com/owner/repo/releases/tag/v1.0.63'
        with patch.object(audit.dc,'request',return_value=reply),self.assertRaisesRegex(ValueError,'redirect'):
            audit.fast.verify_public('owner/repo','v1.0.64',{},cli_latest={})

    def test_split_readiness(self):
        import split_release_ready as ready
        target='a'*40
        body='## 下载\n\n## 桌面桥接 0.6.55\n\n**优化**\n\n- 改进\n\n## English\n\n### Desktop bridge 0.6.55\n\n**Improvements**\n\n- Improved'
        checks={'SHA256SUMS.txt':dict(bytes=1,sha256='c'*64)}
        release=dict(id=7,draft=True,prerelease=False,target_commitish=target,tag_name='v1.0.64',
                     name='v1.0.64 优化',body=body,assets=[dict(name='SHA256SUMS.txt',state='uploaded',size=1,digest='sha256:'+'c'*64)])
        run=dict(event='pull_request',path='.github/workflows/ci.yml',status='completed',head_sha='b'*40,conclusion='success')
        job=dict(name='alignment-check',head_sha='b'*40,conclusion='success')
        db={'/releases/7':release,'/commits/main':dict(sha=target),'/commits/v1.0.64':dict(sha=target),
            '/pulls/1':dict(merged=True,merge_commit_sha=target,base=dict(ref='main'),head=dict(sha='b'*40,repo=dict(full_name=ready.REPO))),
            '/actions/runs/2':run,'/actions/runs/2/jobs?per_page=100':dict(total_count=1,jobs=[job])}
        def check(): ready.verify('v1.0.64',target,7,1,2,checks,'v1.0.64 优化',body)
        with patch.object(ready,'cli_metadata',side_effect=db.__getitem__):
            check()
            for row,change in [(job,dict(conclusion='skipped')),(run,dict(status='queued')),
                               (release,dict(assets=[])),(release,dict(body='changed')),
                               (release['assets'][0],dict(size=2)),(db['/commits/main'],dict(sha='d'*40))]:
                with patch.dict(row,change),self.assertRaises(ValueError):check()

    def test_only_timeout_retries(self):
        with patch.object(audit.mirror,'verify_attachment',side_effect=[TimeoutError(),None]) as get:
            audit.verify_download('v1.0.64',dict(name='one'),{})
            self.assertEqual(get.call_count,2)
        for err in [TimeoutError, ValueError, PermissionError]:
            with patch.object(audit.mirror,'verify_attachment',side_effect=err) as get,self.assertRaises(err):
                audit.verify_download('v1.0.64',dict(name='one'),{})
            self.assertEqual(get.call_count,2 if err is TimeoutError else 1)

    def test_incomplete_gallery_sidecar_not_ready(self):
        import split_release_ready as ready
        _, assets = self.prepare()
        ready.check_gallery(assets)
        assets[self.standard.name+'.sha256']['bytes']=117
        with self.assertRaisesRegex(ValueError,'Gallery checksums'):
            ready.check_gallery(assets)

    def test_short_transfer_distinguished_from_bad_hash(self):
        import io
        g=audit.mirror
        url=g.PUBLIC+'/releases/download/v1.0.64/one'
        asset=dict(name='one',size=3,browser_download_url=url)
        expected=dict(bytes=3,sha256=hashlib.sha256(b'123').hexdigest())
        with self.assertRaises(g.ShortDownload):
            g.verify_attachment('v1.0.64',asset,expected,request=lambda url:io.BytesIO(b'12'))
        with self.assertRaisesRegex(ValueError,'digest mismatch'):
            g.verify_attachment('v1.0.64',asset,expected,request=lambda url:io.BytesIO(b'023'))
        with patch.object(g,'verify_attachment',side_effect=[g.ShortDownload(),None]) as get:
            audit.verify_download('v1.0.64',asset,expected)
            self.assertEqual(get.call_count,2)
