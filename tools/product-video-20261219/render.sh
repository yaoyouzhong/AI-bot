#!/bin/bash
set -eu
: "${S:?set S to the disposable TAB5 source root}" "${R:?set R to the AI-bot checkout}"
HERE=$(cd "$(dirname "$0")" && pwd)
export TAB5_VECTOR_FONT_RAW="$PWD/font.raw"
python3 - "$S" "$HERE" <<'PY'
import sys,zlib
from pathlib import Path
root,tools=map(Path,sys.argv[1:])
Path('font.raw').write_bytes(zlib.decompress((root/'firmware/main/tab5_ui_outline.zlib').read_bytes()))
preview=root/'tests/ui-preview'
s=(preview/'preview.c').read_text()
key='if(getenv("TAB5_HOME_QUOTA_CLOCK_PREVIEW"))'
clock='"clock-face-%d",i);capture(name);'
assert s.count(key)==s.count(clock)==1
s=s.replace(key,'if(getenv("FILM"))\n'+(tools/'shots.h').read_text()+key)
s=s.replace(clock,clock+'\n'+(tools/'clock.h').read_text())
(preview/'film.c').write_text(s)
PY
cmake -S "$HERE" -B build -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build build --target ui-preview --parallel 4
mkdir -p shots
cd shots
art="$R/docs/assets/pet/AI-bot-mascot.png"
ffmpeg -v error -y -i "$art" -vf 'scale=336:336:flags=neighbor' -frames:v 1 -pix_fmt rgb565le -f rawvideo cover.rgb
ffmpeg -v error -y -i "$art" -vf 'scale=54:54,pad=96:54:21:0:color=0x273442' -frames:v 1 -pix_fmt rgb565le -f rawvideo photo.rgb
for k in home control agenda chat photo; do
  FILM=$k TAB5_FONT_PAGES_PREVIEW=1 ../build/ui-preview
done
TAB5_SESSION_NOTIFICATIONS_ONLY=1 ../build/ui-preview
TAB5_CLOCK_ONLY=1 ../build/ui-preview
