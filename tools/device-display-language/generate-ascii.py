#!/usr/bin/env python3
"""Export pinned firmware ASCII fonts for both native mirrors without rerasterizing."""
from pathlib import Path
import argparse
import json
import subprocess

root=Path(__file__).resolve().parents[2]
parser=argparse.ArgumentParser()
parser.add_argument('--check',action='store_true')
parser.add_argument('--output',type=Path,default=root/'artifacts/device-display-language/ascii-generator')
args=parser.parse_args()
output=args.output.resolve();output.mkdir(parents=True,exist_ok=True)
# The fixture decodes the actual pinned TFT_eSPI glyph data and is also checked
# against every production bridge glyph in the portable validation project.
fixture=(root/'esp8266/test/native_display_language.cpp').read_text()
source=fixture[:fixture.index('int main(')]+'''int main() {
 for(int f:{1,2,4}) for(int c=32;c<127;c++) {
  Frame frame;char value[]={char(c),0};int w=frame.textWidth(value,f),h=f==1?8:f==2?16:26;frame.drawString(value,0,0,f);
  printf("%d %d %d %d ",f,c,w,h);
  for(int i=0;i<(w*h+7)/8;i++) {unsigned bits=0;for(int k=0;k<8;k++){int pixel=i*8+k;if(pixel<w*h && frame.pixels[pixel/w*240+pixel%w])bits|=1<<k;}printf("%02x",bits);}puts("");
 }
}'''
(output/'export.cpp').write_text(source)
subprocess.run(['g++','-std=c++17','-I',str(root/'esp8266/.pio/libdeps/nodemcuv2/TFT_eSPI'),'-I',str(root/'esp8266/test'),str(output/'export.cpp'),'-o',str(output/'export')],check=True)
lines=subprocess.check_output([str(output/'export')],text=True)
(output/'ascii-glyphs.txt').write_text(lines)
fonts={}
for line in lines.splitlines():
 f,c,w,h,bits=line.split();face=fonts.setdefault(f,{'height':int(h),'glyphs':[]});face['glyphs'].append({'w':int(w),'bits':bits})
content=json.dumps({'source':'TFT_eSPI 2.5.43 existing fonts 1,2,4','fonts':fonts},separators=(',',':'))+'\n'
for target in ['resources/device-display-ascii.json','mac-app/Sources/AIBotBridge/Resources/DeviceDisplayAscii.json']:
 path=root/target
 if args.check:assert path.read_text()==content,target
 else:path.write_text(content)
print('DEVICE_ASCII_GENERATION_OK 285 glyphs, identical native mirror packs')
