#!/usr/bin/env python3
"""Validate R2 source scope, image capacity, and SRAM/RTC/TLS/stack budgets."""
import argparse
import hashlib
import importlib.util
import json
import re
from pathlib import Path

p=argparse.ArgumentParser(description=__doc__)
p.add_argument('r1',type=Path);p.add_argument('r2',type=Path);p.add_argument('output',type=Path);p.add_argument('--toolchain-prefix',required=True)
a=p.parse_args();base=a.r1.resolve();new=a.r2.resolve()
spec=importlib.util.spec_from_file_location('verify',Path(__file__).with_name('verify-builds.py'));m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)
report=json.loads((new/'FRAME-DEDUP.json').read_text());changes=[]
for row in (base/'FILES.sha256').read_text().splitlines():
    digest,name=row.split(None,1)
    if not name.startswith('source/'):continue
    assert m.sha(base/name)==digest,name
    if (base/name).read_bytes()!=(new/name).read_bytes():changes.append(name)
assert sorted(changes)==sorted(report['changedSourceFiles'])
for row in (new/'FILES.sha256').read_text().splitlines():
    digest,name=row.split(None,1);assert m.sha(new/name)==digest,name
b,c=[x/'source/firmware/build-linux' for x in (base,new)]
assert (b/'partition_table/partition-table.bin').read_bytes()==(c/'partition_table/partition-table.bin').read_bytes()
assert (b/'config/sdkconfig.h').read_bytes()==(c/'config/sdkconfig.h').read_bytes()
sb,sc=[m.sections(a.toolchain_prefix,x/'aibot_tab5.elf') for x in (b,c)]
for name,v in sb.items():
    if name in ('.flash.text','.flash.appdesc') or 0x30000000<=v['address']<0x40000000 or 0x4ff00000<=v['address']<0x50200000:
        assert sc[name]==v,(name,v,sc[name])
# TLS alignment fill is copied to task stacks even with zero TLS variables.
assert sb['.flash.tdata']['bytes']==sc['.flash.tdata']['bytes']==24
# Verify the map lists only alignment fill (no real TLS variables).
for layout in (b,c):
    text=(layout/'aibot_tab5.map').read_text();part=text.split('\n.flash.tdata ',1)[1].split('\n.flash.rodata_noload',1)[0]
    assert re.search(r'\*fill\*\s+0x[0-9a-f]+\s+0x18\s*\n',part)
    assert re.search(r'\.flash.tbss\s+0x[0-9a-f]+\s+0x0',part)
stack=[]
for entry in b.rglob('*.su'):
    partner=c/entry.relative_to(b)
    normalize=lambda f:re.sub(r'^.*?/([^/:]+:\d+:\d+:)',r'\1',f.read_text(),flags=re.M)
    assert normalize(entry)==normalize(partner),str(entry)
    stack.append(str(entry.relative_to(b)))
assert stack
sizes=[(d/'aibot_tab5.bin').stat().st_size for d in (b,c)]
assert sizes[0]==7019664 and sizes[1]<sizes[0]
assert 7208960-sizes[1]>=65536
assert b'AIBOT_INTERNAL_REVISION=R2\x00' in (c/'aibot_tab5.bin').read_bytes()
result={'r1Bytes':sizes[0],'r2Bytes':sizes[1],'published328Bytes':7143376,'additionalSavedBytes':sizes[0]-sizes[1],
        'totalSavedBytes':7143376-sizes[1],'otaFreeBytes':7208960-sizes[1],'growthBudgetAfterReserveBytes':7208960-sizes[1]-65536,
        'additionalOneMiBRemainingBytes':1048576-(sizes[0]-sizes[1]),'sourceChanges':changes,'tlsPaddingBytes':24,
        'targetStackUsageFilesEqual':stack,'partitionAndSdkconfigEqual':True,'sections':{'r1':sb,'r2':sc},
        'artifacts':{n:{f:m.sha(d/f) for f in ['aibot_tab5.bin','aibot_tab5.elf','aibot_tab5.map']} for n,d in [('r1',b),('r2',c)]}}
a.output.write_text(json.dumps(result,indent=2)+'\n');print(json.dumps({k:v for k,v in result.items() if k!='sections'},indent=2))
