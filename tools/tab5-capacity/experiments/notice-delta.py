#!/usr/bin/env python3
"""Offline lossless PCM experiment. This does not alter the R2 candidate."""
import argparse
import hashlib
import json
from pathlib import Path
import struct


def pack(raw):
    samples=struct.unpack('<'+'h'*(len(raw)//2),raw)
    out=bytearray()
    for at in range(0,len(samples),32):
        group=samples[at:at+32]
        deltas=[((b-a+32768)%65536)-32768 for a,b in zip(group,group[1:])]
        values=[2*d if d>=0 else -2*d-1 for d in deltas]
        bits=max(values,default=0).bit_length()
        raw_group=bytes([255])+struct.pack('<'+'h'*len(group),*group)
        packed=bytearray([bits])+struct.pack('<h',group[0]);acc=have=0
        for value in values:
            acc|=value<<have;have+=bits
            while have>=8:
                packed.append(acc&255);acc>>=8;have-=8
        if have:packed.append(acc)
        out.extend(packed if len(packed)<len(raw_group) else raw_group)
    return bytes(out)


def main():
    ap=argparse.ArgumentParser(description=__doc__);ap.add_argument('source',type=Path);ap.add_argument('output',type=Path);a=ap.parse_args()
    a.output.mkdir(exist_ok=False,parents=True)
    report={}
    for name in ('reply_notice','claude_notice','health_notice'):
        raw=(a.source/'firmware/main/assets'/(name+'.pcm')).read_bytes();packed=pack(raw)
        (a.output/(name+'.delta')).write_bytes(packed)
        report[name]={'originalBytes':len(raw),'packedBytes':len(packed),'savedBytes':len(raw)-len(packed),
                      'originalSha256':hashlib.sha256(raw).hexdigest(),'packedSha256':hashlib.sha256(packed).hexdigest()}
    (a.output/'RESULT.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))

if __name__=='__main__':main()
