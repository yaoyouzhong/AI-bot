#!/usr/bin/env python3
"""Add a focused preview entry in a generated host-only translation unit."""
import argparse
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__);p.add_argument('source',type=Path);p.add_argument('cmake_output',type=Path);a=p.parse_args()
repo=Path(__file__).resolve().parents[2];tests=a.source/'tests/ui-preview';target=tests/'capacity_companion_preview.c'
assert not target.exists() and not a.cmake_output.exists()
text=(tests/'preview.c').read_text();code=(Path(__file__).with_name('companion-preview-probe.h')).read_text()
anchor='int main(void) {';assert text.count(anchor)==1;text=text.replace(anchor,code+'\n'+anchor)
anchor='    lv_init(); ui_start();';assert text.count(anchor)==1;text=text.replace(anchor,anchor+'\n    if(getenv("TAB5_CAPACITY_CODEX_ONLY")){capacity_codex_preview();return 0;}')
target.write_text(text)
cmake=(repo/'tools/tab5-device-language/preview/CMakeLists.txt').read_text();cmake=cmake.replace('${TESTS}/preview.c','${TESTS}/capacity_companion_preview.c').replace('get_filename_component(HELPERS "${CMAKE_CURRENT_LIST_DIR}/../../tab5-preview-macos" ABSOLUTE)',f'set(HELPERS "{repo}/tools/tab5-preview-macos")')
a.cmake_output.mkdir(parents=True);(a.cmake_output/'CMakeLists.txt').write_text(cmake)
