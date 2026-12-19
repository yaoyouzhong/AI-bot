#!/bin/bash
# Lossless native frames and two timed loops. Write to a separate output directory.
set -eu
mkdir -p screens
capture() {
  ffmpeg -nostdin -v error -y -i "shots/$1.ppm" -frames:v 1 -compression_level 9 "screens/tab5-$2.png"
}
capture film-home-0-0 overview-0333
capture film-nihao keyboard-0333-pinyin
capture film-hel keyboard-0333-english
capture session-codex-mixed dialogue-codex-0333
capture session-claude-muted-unread dialogue-claude-0333
for name in quota gemini control weather market system agenda empty popup; do
  capture "film-$name" "$name-0333"
done
capture film-music-1 music-0333
cp mirror/zh-CN-mirror-antigravity-fresh.png screens/esp-gemini-mac-0652.png
loop() {
  local name="$1" last="$2" list="$1.ffconcat"
  shift 2
  printf 'ffconcat version 1.0\n' > "$list"
  while [ "$#" -gt 0 ]; do
    printf "file 'shots/film-%s.ppm'\noption framerate 100\nduration %s\n" "$1" "$2" >> "$list"
    shift 2
  done
  ffmpeg -v error -nostdin -y -safe 0 -i "$list" -filter_complex \
    'split[a][b];[a]palettegen=reserve_transparent=0[p];[b][p]paletteuse=dither=bayer:bayer_scale=4' \
    -fps_mode passthrough -loop 0 -final_delay "$last" "screens/tab5-$name.gif"
}
loop overview-0333 22 home-0-0 0.12 home-0-1 0.12 home-0-2 0.12 home-0-3 0.12 home-0-4 0.12 home-0-5 0.22
loop keyboard-0333-demo 165 start 0.75 ni 0.75 nihao 1.70 greeting 1.20 switch 0.90 hel 1.70 hello 1.65
