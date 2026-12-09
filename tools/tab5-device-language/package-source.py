#!/usr/bin/env python3
"""Package an applied, fresh full source tree, without tools/build caches or Git state."""
import argparse,json,hashlib,zipfile,shutil
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('package',type=Path);p.add_argument('verification',type=Path);p.add_argument('output',type=Path);a=p.parse_args();root=a.package.resolve()
if a.output.exists():raise ValueError('Output exists')
info=json.loads(a.verification.read_text(encoding='utf-8'));sha=lambda b:hashlib.sha256(b).hexdigest()
for rel,digest in info['sourceFiles'].items():
 if sha((root/'source'/rel).read_bytes())!=digest:raise ValueError('Source changed since verification: '+rel)
for name in ('SOURCE-MANIFEST.json','README.md','CAPACITY-EXPERIMENT.txt'):
 path=root/name
 if path.exists():path.rename(root/('DEPENDENCY-'+name))
(root/'SOURCE-MANIFEST.json').write_text(json.dumps({k:v for k,v in info.items() if k!='sourceFiles'},ensure_ascii=False,indent=2)+'\n',encoding='utf-8',newline='\n')
(root/'README.md').write_text('# TAB5 device language development source\n\nIndependent device UI language (Chinese default / English), with the separately reviewable lossless capacity dependency. Full firmware, assets, fonts, pinyin, licenses and native test source are included.\n\nThis is an unsigned, unflashed development candidate, not an accepted release. Existing partition and protocol remain unchanged. See SOURCE-MANIFEST.json for the actual image size, hashes and scope; DEPENDENCY-* retains the original capacity experiment metadata. Reproduction instructions and the locale overlay live on codex/tab5-device-language in the authorized AI-bot repository. No hardware performance or OTA acceptance is claimed.\n',encoding='utf-8',newline='\n')
paths=sorted(p for p in root.rglob('*') if p.is_file() and p.name!='FILES.sha256')
if any(p.is_symlink() or '.git' in p.parts or 'build-linux' in p.parts or 'managed_components' in p.parts for p in paths):raise ValueError('Unexpected build/state files')
(root/'FILES.sha256').write_text(''.join(sha(p.read_bytes())+'  '+p.relative_to(root).as_posix()+'\n' for p in paths),encoding='utf-8',newline='\n')
with zipfile.ZipFile(a.output,'w',zipfile.ZIP_DEFLATED,compresslevel=9) as archive:
 for path in sorted(p for p in root.rglob('*') if p.is_file()):archive.write(path,path.relative_to(root))
with zipfile.ZipFile(a.output) as archive:
 if archive.testzip():raise ValueError('ZIP CRC failure')
print(json.dumps({'file':a.output.name,'bytes':a.output.stat().st_size,'sha256':sha(a.output.read_bytes())}))
