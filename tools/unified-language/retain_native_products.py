#!/usr/bin/env python3
"""Retain unsigned build outputs from a disposable native CI runner, never install."""
import argparse,hashlib,json,os,shutil,subprocess
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('platform',choices=['windows','macos']);p.add_argument('output',type=Path);a=p.parse_args()
repo=Path(__file__).resolve().parents[2];out=a.output.resolve()
if out.exists():raise ValueError('Use a new output path')
out.mkdir(parents=True)
head=subprocess.check_output(['git','rev-parse','HEAD'],cwd=repo,text=True).strip()
if a.platform=='windows':
 source=repo/'artifacts/unified-native/windows-publish'
 if not (source/'AIBotBridge.exe').is_file():raise ValueError('Missing actual Windows publish')
 shutil.copytree(source,out/'products')
else:
 source=Path(subprocess.check_output(['swift','build','--package-path',str(repo/'mac-app'),'-c','release','--show-bin-path'],text=True).strip())
 product=out/'products';product.mkdir()
 for name in ['AIBotBridge','AIBotKeychainHelper']:
  path=source/name
  if path.is_file():shutil.copy2(path,product/name)
 bundles=list(source.glob('*.bundle'))
 if not (product/'AIBotBridge').is_file() or not bundles:raise ValueError('Missing actual SwiftPM bridge/resources')
 for path in bundles:shutil.copytree(path,product/path.name)
 for path in source.glob('*.dylib'):shutil.copy2(path,product/path.name)
for name in ['LICENSE','THIRD_PARTY_NOTICES.md']:shutil.copyfile(repo/name,out/name)
files={p.relative_to(out).as_posix():{'bytes':p.stat().st_size,'sha256':hashlib.sha256(p.read_bytes()).hexdigest()} for p in sorted(out.rglob('*')) if p.is_file()}
(out/'BUILD-IDENTITY.json').write_text(json.dumps({'platform':a.platform,'sourceCommit':head,'runnerOS':os.environ.get('RUNNER_OS'),'kind':'unsigned development build products, not an installed or signed app','installed':False,'signingStepRun':False,'deviceOperationRun':False,'files':files},indent=2)+'\n',encoding='utf-8')
print('UNIFIED_NATIVE_PRODUCTS_RETAINED',a.platform,head,len(files))
