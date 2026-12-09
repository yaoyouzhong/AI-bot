#!/usr/bin/env python3
"""Verify a rebuilt R3 candidate against R2 and the frozen original experiment."""
import argparse,hashlib,importlib.util,json,re,subprocess,tempfile
from pathlib import Path
HERE=Path(__file__).resolve().parent
def module(name,path):
    spec=importlib.util.spec_from_file_location(name,path);m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m);return m
v=module('v',HERE.parent/'verify-builds.py')
p=module('prep',HERE/'prepare-notice-experiment.py')
codec=module('codec',HERE/'notice-delta.py')
def inventory(path):
    rows={}
    for row in (path/'FILES.sha256').read_text().splitlines():
        h,n=row.split(None,1);assert n not in rows and not Path(n).is_absolute() and '..' not in Path(n).parts
        assert v.sha(path/n)==h,n;rows[n]=h
    return rows
def stack(path):
    rows=[]
    for row in path.read_text().splitlines():
        # Only line numbers move because the voice function changed length.
        match=re.match(r'^.*?:\d+:\d+:(.*?)\t(\d+)\t(.*)$',row)
        assert match,row;rows.append((match[1],int(match[2]),match[3]))
    return rows
def main():
    ap=argparse.ArgumentParser(description=__doc__);ap.add_argument('r2',type=Path);ap.add_argument('r3',type=Path);ap.add_argument('output',type=Path);ap.add_argument('--frozen-experiment',type=Path,required=True);ap.add_argument('--toolchain-prefix',required=True);a=ap.parse_args()
    b,c=a.r2.resolve(),a.r3.resolve();main='source/firmware/main/'
    expected={main+n for n in ['CMakeLists.txt','voice_remote.c','codex_pet_data.inc','build_revision.h']}
    added={main+'notice_delta.h',*(main+'assets/'+x+'.delta' for x in p.NAMES)}
    bi,ci=inventory(b),inventory(c)
    changes={n for n in bi if n.startswith('source/') and bi[n]!=ci[n]}
    new={n for n in ci if n.startswith('source/') and n not in bi}
    assert changes==expected and new==added,(changes,new)
    assert v.sha(c/'FILES.sha256')==v.sha(a.frozen_experiment/'FILES.sha256')=='53b27955dfe278ca937ea9eb1a993f3b8e9c54e15c1fb5129d79a11adc28f722'
    assert (c/main/'voice_remote.c').read_bytes()==p.transform_voice((b/main/'voice_remote.c').read_bytes(),{n:(b/main/'assets'/f'{n}.pcm').read_bytes() for n in p.NAMES})
    for name in ('partitions.csv','sdkconfig','sdkconfig.defaults','dependencies.lock'):
        assert (b/'source/firmware'/name).read_bytes()==(c/'source/firmware'/name).read_bytes()
    bb,cc=(x/'source/firmware/build-linux' for x in (b,c))
    for name in ('partition_table/partition-table.bin','config/sdkconfig.h'):
        assert (bb/name).read_bytes()==(cc/name).read_bytes(),name
    sizes=[(x/'aibot_tab5.bin').stat().st_size for x in (bb,cc)];assert sizes==[6914832,6794384]
    old=(a.frozen_experiment/'source/firmware/build-linux/aibot_tab5.bin').read_bytes()
    img=(cc/'aibot_tab5.bin').read_bytes();assert len(old)==len(img) and b'AIBOT_INTERNAL_REVISION=R3\0' in img
    assert img[48:80].split(b'\0')[0]==b'0.2.329-ui'
    assert b'TAB5_SHARED_PACK' not in img and b'TAB5-SP-PREPARED' not in img
    diff=[i for i,(x,y) in enumerate(zip(old,img)) if x!=y]
    allowed=[(0x70,0x8c),(0xb0,0xd0),(len(img)-33,len(img))]
    assert all(any(lo<=i<hi for lo,hi in allowed) for i in diff),diff[:100]
    sections=[v.sections(a.toolchain_prefix,x/'aibot_tab5.elf') for x in (bb,cc)]
    sb,sc=sections
    stable=[n for n,u in sb.items() if 0x30000000<=u['address']<0x40000000 or 0x4ff00000<=u['address']<0x50200000]
    for name in stable:assert sb[name]==sc[name],(name,sb[name],sc[name])
    assert sb['.flash.tdata']['bytes']==sc['.flash.tdata']['bytes']==24
    for d in (bb,cc):
        text=(d/'aibot_tab5.map').read_text();part=text.split('\n.flash.tdata ',1)[1].split('\n.flash.rodata_noload',1)[0]
        assert re.search(r'\*fill\*\s+0x[0-9a-f]+\s+0x18\s*\n',part)
        assert re.search(r'\.flash.tbss\s+0x[0-9a-f]+\s+0x0',part)
    stacks={}
    for f in bb.rglob('*.su'):
        rel=f.relative_to(bb);before,after=stack(f),stack(cc/rel)
        assert before==after,(rel,before,after)
        stacks[str(rel)]=after
    assert len(stacks)>=5
    voice=next(v for k,v in stacks.items() if k.endswith('voice_remote.c.su'))
    assert ('reply_chime',1440,'static') in voice and ('run_task',144,'static') in voice
    # Confirm unchanged actual instructions and relocation records in OTA,
    # boot acceptance and user data cache paths, not just source equivalence.
    objects={}
    for name in ('ota_update','main','assets','tab5_ime','tab5_pinyin_data','tab5_vector_font'):
        rel=f'esp-idf/main/CMakeFiles/__idf_main.dir/{name}.c.obj'
        normalized=[]
        for d in (bb,cc):
            text=subprocess.check_output([a.toolchain_prefix+'objdump','-dr',str(d/rel)],text=True)
            normalized.append(re.sub(r' #.*','',text[text.index('Disassembly of section'):]))
        assert normalized[0]==normalized[1],name
        objects[name]=hashlib.sha256(normalized[0].encode()).hexdigest()
    sym={}
    lines=subprocess.check_output([a.toolchain_prefix+'nm','-an',str(cc/'aibot_tab5.elf')],text=True)
    for line in lines.splitlines():
        row=line.split()
        if len(row)==3 and re.fullmatch(r'[0-9a-fA-F]+',row[0]):sym[row[2]]=int(row[0],16)
    with tempfile.TemporaryDirectory() as tmp:
        data=Path(tmp)/'rodata';subprocess.run([a.toolchain_prefix+'objcopy','--dump-section','.flash.rodata='+str(data),str(cc/'aibot_tab5.elf')],check=True)
        rodata=data.read_bytes();address=sc['.flash.rodata']['address'];audio={}
        for name in p.NAMES:
            raw=(b/main/'assets'/f'{name}.pcm').read_bytes();delta=(c/main/'assets'/f'{name}.delta').read_bytes()
            assert codec.pack(raw)==delta and (c/main/'assets'/f'{name}.pcm').read_bytes()==raw
            start=sym[f'_binary_{name}_delta_start'];end=sym[f'_binary_{name}_delta_end']
            assert end-start==len(delta) and rodata[start-address:end-address]==delta
            assert f'_binary_{name}_pcm_start' not in sym and f'_binary_{name}_pcm_end' not in sym
            audio[name]={'originalBytes':len(raw),'originalSha256':hashlib.sha256(raw).hexdigest(),'linkedDeltaBytes':len(delta),'linkedDeltaSha256':hashlib.sha256(delta).hexdigest()}
    result={'applicationBytes':{'r2':sizes[0],'r3':sizes[1]},'savedVsR2Bytes':sizes[0]-sizes[1],
            'savedVsPublished328Bytes':7143376-sizes[1],'otaSlotBytes':7208960,'otaFreeBytes':7208960-sizes[1],'minimumReserveBytes':65536,
            'growthAfterReserveBytes':7208960-sizes[1]-65536,'sourceInventorySha256':v.sha(c/'FILES.sha256'),
            'frozenExperimentImageSha256':hashlib.sha256(old).hexdigest(),'rebuildDifferencesOnlyMetadata':True,'differingImageBytes':len(diff),
            'changedExistingSourceFiles':sorted(changes),'newSourceFiles':sorted(new),'linkedAudioPayloads':audio,
            'partitionAndSdkconfigEqual':True,'stableInternalAndRtcSections':stable,'tlsPaddingBytes':24,'targetStackFramesEqual':stacks,
            'unchangedInstructionsAndRelocations':objects,'sections':{'r2':sb,'r3':sc},'artifacts':{n:v.sha(cc/n) for n in ['aibot_tab5.bin','aibot_tab5.elf','aibot_tab5.map']},
            'deviceOperationPerformed':False,'realTimeAudioVerifiedOnDevice':False}
    a.output.write_text(json.dumps(result,indent=2)+'\n')
    print('R3_TARGET_VERIFIED',sizes[1],result['growthAfterReserveBytes'],'metadata_diff',len(diff),'unchanged_stack_files',len(stacks))
if __name__=='__main__':main()
