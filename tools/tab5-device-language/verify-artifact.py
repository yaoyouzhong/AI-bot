#!/usr/bin/env python3
"""Verify source provenance, unchanged protocol/assets/partitions, and actual OTA budget."""
import argparse,hashlib,json,re,zipfile,zlib,csv
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('source',type=Path);p.add_argument('binary',type=Path);p.add_argument('output',type=Path);p.add_argument('--build-source',type=Path);a=p.parse_args()
repo=Path(__file__).resolve().parents[2];source=a.source.resolve();main=source/'firmware/main'
sha=lambda b:hashlib.sha256(b).hexdigest()
allowed=set(json.loads(Path(__file__).with_name('source-baseline.json').read_text(encoding='utf-8')))|{'firmware/main/tab5_ui_outline.zlib','firmware/main/tab5_pinyin_dict.inc'}
changed=[];unchanged=0
with zipfile.ZipFile(repo/'docs/development/tab5-327-source/AI-bot-tab5-0.2.327-ui-source.zip') as archive:
 for name in archive.namelist():
  if not name.startswith('source/') or name.endswith('/'):continue
  rel=name[len('source/'):];current=(source/rel).read_bytes()
  if archive.read(name)!=current:
   if rel=='firmware/CMakeLists.txt':
    declared=(repo/'versions/TAB5').read_text(encoding='utf-8').strip()
    original=archive.read(name);needle=b'set(PROJECT_VER "0.2.327-ui")'
    if original.count(needle)!=1 or current!=original.replace(needle,f'set(PROJECT_VER "{declared}")'.encode()):raise ValueError('Unexpected project metadata change')
   elif rel not in allowed:raise ValueError('Unexpected source change: '+rel)
   changed.append(rel)
  else:unchanged+=1
inputs={p.relative_to(source).as_posix():sha(p.read_bytes()) for p in sorted(source.rglob('*')) if p.is_file()}
if a.build_source:
 for rel,digest in inputs.items():
  if sha((a.build_source/rel).read_bytes())!=digest:raise ValueError('Build input differs from full source: '+rel)
parts=list(csv.reader(line for line in (source/'firmware/partitions.csv').read_text(encoding='utf-8').splitlines() if not line.startswith('#')))
slots=[int(r[4].strip(),0) for r in parts if r and r[0].strip() in ('ota_0','ota_1')]
if slots!=[0x6e0000,0x6e0000]:raise ValueError('Existing OTA partitions changed')
image=a.binary.read_bytes();free=min(slots)-len(image)
declared=(repo/'versions/TAB5').read_text(encoding='utf-8').strip()
if image[48:80].split(b'\0')[0].decode('ascii')!=declared:raise ValueError('Actual application version differs from versions/TAB5')
if free<65536:raise ValueError('Actual candidate violates 65536-byte OTA reserve')
font=(main/'tab5_ui_outline.zlib').read_bytes();font_raw=zlib.decompress(font)
if sha(font)!='c8a7bd110b22b075944db2767cdff70afc57262d1a76cec4bec6bda3b481193b' or sha(font_raw)!='e8490e7da8dad53702d70b26dd693bd44766648c9c119aad0cad90778008a3a4':raise ValueError('Font bytes changed')
text=(main/'tab5_pinyin_dict.inc').read_text(encoding='utf-8');body=text.split('static const uint8_t pinyin_packed[] = {',1)[1].split('};',1)[0];packed=bytes(map(int,re.findall(r'\d+',body)));raw=zlib.decompress(packed)
if sha(packed)!='5359024284068926474b148410a4202c4a081e2bebf6ef079f9b8b3238264539' or sha(raw)!='f857f7ccdf1aa5da59d69859b37d25bb26b9b1763e46bb7f5f82cf5e2d99d93d':raise ValueError('Pinyin bytes changed')
result={'kind':'TAB5 device language development candidate','capacityDependency':'c5e3d4a62a40f115017427871fedc3f151cee8c4','baselineArchiveSha256':'e4789e239e6a076ce67b21f194f9f9c1dc158d159835851c5d5e4df9e60695b3','applicationBytes':len(image),'applicationSha256':sha(image),'otaSlotBytes':min(slots),'minimumOtaFreeBytes':65536,'otaFreeBytes':free,'aboveMinimumBytes':free-65536,'growthFromCapacityOnlyBytes':len(image)-7114112,'unchangedOriginalFiles':unchanged,'changedOriginalFiles':changed,'sourceFiles':inputs,'sourceInputDigest':sha(json.dumps(inputs,sort_keys=True,separators=(',',':')).encode()),'fontRawBytes':len(font_raw),'fontRawSha256':sha(font_raw),'pinyinRawBytes':len(raw),'pinyinRawSha256':sha(raw),'protocolAndAssetFilesUnchanged':True,'partitionsUnchanged':True,'deviceOperationPerformed':False,'devicePerformanceVerified':False,'signed':False,'released':False}
a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n',encoding='utf-8',newline='\n')
print(json.dumps({k:v for k,v in result.items() if k not in ('sourceFiles','changedOriginalFiles')},indent=2))
