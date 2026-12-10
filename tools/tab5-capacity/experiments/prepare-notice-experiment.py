#!/usr/bin/env python3
"""Prepare a separate R3 playback prototype; never modify the qualified R2 tree."""
import argparse
import hashlib
import importlib.util
import json
import re
from pathlib import Path

NAMES=('reply_notice','claude_notice','health_notice')
R2_SHA='7bdd846e23fe4ba2adc8c8bb8d2031cc5b3efcb4fea191636bd9e739326c088f'
VOICE_SHA='cd9f08c31d3943f067878b21dd3c7f19e220132dac4c6e56aa828f3e2249c5d8'
PCM_SHA={'reply_notice':'51543d528f906319cca99982197ebb5708a696175a3570498ddd11cfddc0c513','claude_notice':'0b2aa1bc16d5a8c76c3e79b6c3deec80447b6ddcae6d91a4dfca8044297b75d6','health_notice':'7a1baadc9c2ba63787ab39dd81a15a23ef11bb0489d0d8cdbae120ec6ebc3d8b'}

def transform_voice(original,raw):
    if hashlib.sha256(original).hexdigest()!=VOICE_SHA:raise ValueError("unrecognized 328/R2 voice source")
    for name in NAMES:
        if hashlib.sha256(raw[name]).hexdigest()!=PCM_SHA[name]:raise ValueError("unrecognized PCM: "+name)
    voice=original.decode().replace('\r\n','\n')
    voice=voice.replace('#include "voice_remote.h"','#include "voice_remote.h"\n#include "notice_delta.h"')
    for name in ('reply_notice','claude_notice','health_notice'):
        voice=voice.replace('_binary_'+name+'_pcm_','_binary_'+name+'_delta_')
    start=voice.index('    size_t notice_size=health?');end=voice.index('    // Two silent blocks',start)
    sizes={name:len(raw[name])//2 for name in NAMES}
    voice=voice[:start]+f'''    const uint8_t *notice_end=health?health_notice_end:claude?claude_notice_end:reply_notice_end;
    size_t samples=health?{sizes['health_notice']}u:claude?{sizes['claude_notice']}u:{sizes['reply_notice']}u;
    for(size_t offset=0;(spoken||health)&&result==ESP_CODEC_DEV_OK&&offset<samples;offset+=320) {{
        if(uxQueueMessagesWaiting(voice_jobs)>0||!device_sound_volume())break;
        unsigned count=samples-offset<320?(unsigned)(samples-offset):320;
        if(!notice_decode_block(&notice,notice_end,count,pcm)||(offset+count==samples&&notice!=notice_end)){{result=ESP_FAIL;break;}}
        result=esp_codec_dev_write(notification_speaker,pcm,sizeof(pcm));
    }}
'''+voice[end:]
    return voice.encode()

def main():
    ap=argparse.ArgumentParser(description=__doc__);ap.add_argument('r2',type=Path);ap.add_argument('output',type=Path);a=ap.parse_args()
    if a.output.exists():raise FileExistsError(a.output)
    if hashlib.sha256((a.r2/'FILES.sha256').read_bytes()).hexdigest()!=R2_SHA:raise ValueError('wrong R2 source inventory')
    files={}
    for row in (a.r2/'FILES.sha256').read_text().splitlines():
        digest,name=row.split(None,1);path=Path(name)
        if path.is_absolute() or '..' in path.parts or name in files:raise ValueError('bad source inventory path')
        data=(a.r2/path).read_bytes()
        if hashlib.sha256(data).hexdigest()!=digest:raise ValueError('source hash mismatch: '+name)
        files[name]=data
    main='source/firmware/main/'
    spec=importlib.util.spec_from_file_location('notice_delta',Path(__file__).with_name('notice-delta.py'));m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)
    for name in ('reply_notice','claude_notice','health_notice'):
        raw=files[main+'assets/'+name+'.pcm'];files[main+'assets/'+name+'.delta']=m.pack(raw)
        # Original PCM remains in the source archive for provenance, but is no longer linked.
    files[main+'notice_delta.h']=Path(__file__).with_name('notice-delta.h').read_bytes()
    cmake=files[main+'CMakeLists.txt']
    for name in ('reply_notice','claude_notice','health_notice'):
        before=('assets/'+name+'.pcm').encode();assert cmake.count(before)==1;cmake=cmake.replace(before,('assets/'+name+'.delta').encode())
    files[main+'CMakeLists.txt']=cmake
    files[main+'voice_remote.c']=transform_voice(files[main+'voice_remote.c'],{name:files[main+'assets/'+name+'.pcm'] for name in NAMES})

    # Compensate 16 bytes of target TLS alignment observed for this exact R3
    # prototype. They are unreachable by any frame's offset/size.
    pet=main+'codex_pet_data.inc';text=files[pet].decode();match=re.search(r'(codex_pet_stream\[)(\d+)(\]\s*=\s*\{)(.*?)(\};)',text,re.S);assert match
    replacement=match[1]+str(int(match[2])+16)+match[3]+match[4]+'    '+','.join(['0']*16)+',\n'+match[5]
    files[pet]=(text[:match.start()]+replacement+text[match.end():]).encode()

    rev=main+'build_revision.h';assert files[rev].count(b'AIBOT_INTERNAL_REVISION=R2')==1;files[rev]=files[rev].replace(b'AIBOT_INTERNAL_REVISION=R2',b'AIBOT_INTERNAL_REVISION=R3')
    files['BASELINE-329-R2-SOURCE-MANIFEST.json']=files['SOURCE-MANIFEST.json'];files['SOURCE-MANIFEST.json']=(json.dumps({'kind':'R3 audio prototype, NOT qualified for device use','version':'0.2.329-ui','internalRevision':'R3','devicePerformanceVerified':False,'audioPlaybackVerifiedOnDevice':False,'sourceR2ManifestSha256':hashlib.sha256(files['BASELINE-329-R2-SOURCE-MANIFEST.json']).hexdigest()},indent=2)+'\n').encode()
    files['FILES.sha256']=''.join(hashlib.sha256(data).hexdigest()+'  '+name+'\n' for name,data in sorted(files.items())).encode()
    for name,data in files.items():
        target=a.output/name;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)

if __name__=="__main__":main()
