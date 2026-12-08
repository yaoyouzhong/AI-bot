#!/usr/bin/env python3
"""Repack two existing TAB5 zlib streams without changing their raw bytes.

Input: verified published 327-R2 full source ZIP. Output: a new full source tree.
No original checkout, delivery firmware, partition or runtime code is overwritten.
Requires zopfli==0.2.3; all inputs and deterministic outputs are hash-checked.
"""
import argparse
import hashlib
import importlib.metadata
import json
from pathlib import Path
import re
import stat
import zipfile
import zlib
import zopfli.zlib

ZIP_SHA='e4789e239e6a076ce67b21f194f9f9c1dc158d159835851c5d5e4df9e60695b3'
FONT_INPUT='e070fedc74a394c51337dbf37be5cce1a861da47ccaf9a201019056ec6da88ea'
FONT_OUTPUT='c8a7bd110b22b075944db2767cdff70afc57262d1a76cec4bec6bda3b481193b'
FONT_RAW='e8490e7da8dad53702d70b26dd693bd44766648c9c119aad0cad90778008a3a4'
DICT_INPUT='6b2544fa47b7b061463f5fb3aa352e10c3f85d23adc747c9e2b9641a13444146'
DICT_OUTPUT='5359024284068926474b148410a4202c4a081e2bebf6ef079f9b8b3238264539'
DICT_RAW='f857f7ccdf1aa5da59d69859b37d25bb26b9b1763e46bb7f5f82cf5e2d99d93d'

def require(value,message):
    if not value:raise ValueError(message)

def sha(data):return hashlib.sha256(data).hexdigest()
def repack(encoded,expected_in,expected_out,expected_raw):
    require(sha(encoded)==expected_in,'Unexpected compressed input')
    raw=zlib.decompress(encoded)
    require(sha(raw)==expected_raw,'Unexpected decompressed input')
    packed=zopfli.zlib.compress(raw,numiterations=15)
    require(zlib.decompress(packed)==raw and sha(packed)==expected_out,'Compressor output did not match')
    return packed,{'inputBytes':len(encoded),'outputBytes':len(packed),'rawBytes':len(raw),'rawSha256':sha(raw),'compressedSha256':sha(packed)}

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source_zip',type=Path)
    parser.add_argument('output',type=Path,help='New directory; existing paths are refused')
    args=parser.parse_args();source=args.source_zip.resolve();output=args.output.resolve()
    require(importlib.metadata.version('zopfli')=='0.2.3','Use the pinned compressor')
    require(not output.exists(),'Refusing to overwrite an existing path')
    require(sha(source.read_bytes())==ZIP_SHA,'Wrong 327-R2 source archive')
    with zipfile.ZipFile(source) as archive:
        for entry in archive.infolist():
            destination=(output/entry.filename).resolve()
            require(destination.is_relative_to(output),'Archive path escaped output')
            require(not stat.S_ISLNK(entry.external_attr>>16),'Archive symlink refused')
        require(archive.testzip() is None,'Archive CRC failed')
        output.mkdir(parents=True);archive.extractall(output)
    main_dir=output/'source/firmware/main'
    font=main_dir/'tab5_ui_outline.zlib'
    encoded,font_info=repack(font.read_bytes(),FONT_INPUT,FONT_OUTPUT,FONT_RAW)
    font.write_bytes(encoded)
    dictionary=main_dir/'tab5_pinyin_dict.inc';text=dictionary.read_text()
    header,body=text.split('static const uint8_t pinyin_packed[] = {',1)
    array=body.split('};',1)[0]
    require(not re.sub(r'[\d,\s]','',array),'Unexpected dictionary array syntax')
    original=bytes(map(int,re.findall(r'\d+',array)))
    encoded,dict_info=repack(original,DICT_INPUT,DICT_OUTPUT,DICT_RAW)
    lines=['    '+','.join(str(n) for n in encoded[i:i+24])+',' for i in range(0,len(encoded),24)]
    dictionary.write_text(header+'static const uint8_t pinyin_packed[] = {\n'+'\n'.join(lines)+'\n};\n')
    manifest={'kind':'TAB5 lossless capacity source experiment','baselineArchiveSha256':ZIP_SHA,'runtimeCodeChanged':False,'partitionsChanged':False,'onlyFirmwareInputChanges':['main/tab5_ui_outline.zlib','main/tab5_pinyin_dict.inc'],'font':font_info,'pinyin':dict_info,'minimumOtaFreeBytes':65536,'hardwareStartupVerified':False,'fullBilingualImplemented':False,'deploymentAuthorized':False}
    baseline=output/'SOURCE-MANIFEST.json'
    if baseline.exists():baseline.rename(output/'BASELINE-SOURCE-MANIFEST.json')
    (output/'SOURCE-MANIFEST.json').write_text(json.dumps(manifest,indent=2)+'\n')
    (output/'CAPACITY-EXPERIMENT.txt').write_text('Capacity source experiment only. The original baseline manifest is retained separately.\nNo runtime code, font/dictionary raw bytes, partition, feature or protocol is changed.\nBuild and check the resulting application against the existing partition and 65536-byte reserve.\nNo device startup, flashing, deployment, signing, merge or release is implied.\n')
    paths=sorted(p for p in output.rglob('*') if p.is_file() and p.name!='FILES.sha256')
    (output/'FILES.sha256').write_text(''.join(sha(p.read_bytes())+'  '+p.relative_to(output).as_posix()+'\n' for p in paths))
    print(json.dumps(manifest,indent=2))

if __name__=='__main__':main()
