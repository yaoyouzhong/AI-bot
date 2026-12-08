#!/usr/bin/env python3
"""Compare original production pinyin initialization/lookup against repacked data.

Uses the project's existing native zlib shim, not the device ROM implementation.
ASan/UBSan, allocation failure/corruption lifecycle cases and full query bytes.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import zlib

parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('baseline',type=Path,help='Verified baseline source/ directory')
parser.add_argument('optimized',type=Path,help='Reconstructed optimized source/ directory')
parser.add_argument('--idf',type=Path,required=True)
parser.add_argument('--lvgl',type=Path,required=True,help='Existing native LVGL source/header tree')
parser.add_argument('--output',type=Path,required=True)
args=parser.parse_args();base=args.baseline.resolve();opt=args.optimized.resolve();out=args.output.resolve();out.mkdir(parents=True,exist_ok=False)
repo=Path(__file__).resolve().parents[2]
text=(base/'firmware/main/tab5_pinyin_dict.inc').read_text()
packed=bytes(map(int,re.findall(r'\d+',text.split('static const uint8_t pinyin_packed[] = {')[1].split('};')[0])))
raw=zlib.decompress(packed);assert len(raw)==1293559
(out/'raw-dictionary.bin').write_bytes(raw)
original=(base/'tests/pinyin/data-under-test.c').read_text().replace('#include <windows.h>','#include <zlib.h>')
start=original.index('tinfl_status tinfl_decompress(');end=original.index('#define free checked_free',start)
shim=(repo/'tools/tab5-preview-macos/native_pinyin.c').read_text();shim=shim[shim.index('tinfl_status tinfl_decompress('):]
shim=shim.replace('    uLong produced=','    if(corrupt)return TINFL_STATUS_FAILED;\n    uLong produced=')
original=original[:start]+shim+'\n'+original[end:]
compiler=['cc','-std=c11','-O2','-g','-fno-omit-frame-pointer','-fsanitize=address,undefined','-ffunction-sections','-fdata-sections','-DLV_CONF_INCLUDE_SIMPLE','-I'+str(args.lvgl.resolve()),'-I'+str(base/'tests/ui-preview'),'-I'+str(base/'tests/pinyin/heap-stubs'),'-I'+str(args.idf.resolve()/'components/esp_rom/include'),'-I'+str(args.idf.resolve()/'components/esp_rom/esp32p4')]
processes=[]
for name,root in [('baseline',base),('optimized',opt)]:
    source=original.replace('#include "../../firmware/main/tab5_pinyin_data.c"','#include "'+str(root/'firmware/main/tab5_pinyin_data.c')+'"')
    (out/(name+'-data.c')).write_text(source)
    command=compiler+['-I'+str(root/'firmware/main'),str(Path(__file__).with_name('pinyin-probe.c')),str(out/(name+'-data.c')),str(root/'firmware/main/tab5_ime.c'),'-Wl,--gc-sections','-lz','-o',str(out/name)]
    with (out/(name+'-compile.log')).open('w') as log:subprocess.run(command,check=True,stdout=log,stderr=subprocess.STDOUT)
for name in ['baseline','optimized']:
    log=(out/(name+'.log')).open('w');processes.append((name,subprocess.Popen([str(out/name),str(out/'raw-dictionary.bin'),str(out/(name+'-queries.bin'))],stdout=log,stderr=subprocess.STDOUT),log))
for name,process,log in processes:
    result=process.wait();log.close();assert result==0,(name,result)
a=(out/'baseline-queries.bin').read_bytes();b=(out/'optimized-queries.bin').read_bytes();assert a==b
report={'baselineLog':(out/'baseline.log').read_text().strip(),'optimizedLog':(out/'optimized.log').read_text().strip(),'queryResultBytes':len(a),'queryResultsSha256':hashlib.sha256(a).hexdigest(),'allResultsByteEqual':True,'actualRomDecoderExecuted':False,'hostDecoder':'Original project native zlib uncompress2 shim, existing tinfl contract'}
(out/'RESULT.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))
