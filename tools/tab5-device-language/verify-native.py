#!/usr/bin/env python3
import argparse,subprocess,shutil
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('source',type=Path);p.add_argument('output',type=Path);p.add_argument('--idf',type=Path,default=Path('/workspace/.aibot-tools/tab5/esp-idf'));a=p.parse_args();source=a.source.resolve();out=a.output.resolve();out.mkdir(parents=True,exist_ok=True);main=source/'firmware/main';tests=source/'tests'
tools=Path(__file__).resolve().parent
idf=a.idf.resolve()
if (main/'ui_locale.c').read_bytes()!=(tools/'ui_locale.c').read_bytes():raise ValueError('Production locale source differs from the tested source')
base=['cc','-std=gnu11','-g','-O1','-fsanitize=address,undefined','-fno-omit-frame-pointer','-fno-pie','-no-pie','-ffunction-sections','-fdata-sections','-I'+str(main)]
commands=[base+['-I'+str(tests/'pinyin/heap-stubs'),'-I'+str(idf/'components/esp_rom/include'),'-I'+str(idf/'components/esp_rom/esp32p4'),str(tools/'catalog_probe.c'),'-lz','-o',str(out/'catalog-probe')],base+['-include',str(tools/'nvs_probe_extra.h'),'-I'+str(tests/'ui-preview/reading-stubs'),str(tools/'prefs_probe.c'),str(main/'ui_prefs.c'),'-Wl,--gc-sections','-o',str(out/'prefs-probe')]]
for command in commands:
 print('COMPILE',Path(command[-1]).name,flush=True);subprocess.run(command,check=True)
for name in ('catalog-probe','prefs-probe'):subprocess.run([str(out/name)],check=True)
