#!/usr/bin/env python3
"""Check source scope, OTA reserve, ELF layout and recorded target stack frames."""
import argparse
import hashlib
import json
import re
import subprocess
from pathlib import Path

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def sections(prefix, elf):
    output = subprocess.check_output([prefix + 'objdump', '-h', str(elf)], text=True)
    return {name: {'bytes': int(size, 16), 'address': int(address, 16)}
            for name, size, address in re.findall(r'^\s*\d+\s+(\S+)\s+([0-9a-f]+)\s+([0-9a-f]+)', output, re.M)}

def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('baseline', type=Path)
    p.add_argument('candidate', type=Path)
    p.add_argument('output', type=Path)
    p.add_argument('--toolchain-prefix', required=True)
    p.add_argument('--published-bin', type=Path, required=True)
    a = p.parse_args()
    base, new = a.baseline.resolve(), a.candidate.resolve()
    manifest = json.loads((new.parent / 'REPACK.json').read_text())
    changed = []
    # Compare the exact public source list, excluding metadata outside source/.
    public = base.parent / 'FILES.sha256'
    for row in public.read_text().splitlines():
        _, name = row.split(None, 1)
        if not name.startswith('source/'):
            continue
        rel = name.removeprefix('source/')
        if (base / rel).read_bytes() != (new / rel).read_bytes():
            changed.append(name)
    assert sorted(changed) == sorted(manifest['changedSourceFiles']), changed
    for file in ['partitions.csv', 'dependencies.lock', 'sdkconfig', 'sdkconfig.defaults']:
        assert (base / 'firmware' / file).read_bytes() == (new / 'firmware' / file).read_bytes(), file
    ba, ca = base / 'firmware/build-linux', new / 'firmware/build-linux'
    sizes = [len((d / 'aibot_tab5.bin').read_bytes()) for d in [ba, ca]]
    assert sizes[0] == 7143376
    assert sha(a.published_bin) == 'b9d581dad83b0313f8074e06bbae97e8890c35a97f1fc342c26c90da72920da1'
    published = a.published_bin.read_bytes()
    rebuilt = (ba / 'aibot_tab5.bin').read_bytes()
    assert len(published) == len(rebuilt)
    differing = [i for i, (x, y) in enumerate(zip(published, rebuilt)) if x != y]
    # ESP image header + first segment header precede esp_app_desc_t.
    # Build time/date, ELF digest, final checksum/padding+SHA are the only
    # environment-dependent fields permitted in the published comparison.
    allowed = [(0x70, 0x8c), (0xb0, 0xd0), (len(rebuilt) - 33, len(rebuilt))]
    assert all(any(lo <= i < hi for lo, hi in allowed) for i in differing), differing[:100]
    published_comparison = {'publishedSha256': sha(a.published_bin), 'differingBytes': len(differing),
                            'allowedFieldRanges': allowed, 'allOtherImageBytesEqual': True}
    slot = 7208960
    assert slot - sizes[1] >= 65536
    assert (ba / 'partition_table/partition-table.bin').read_bytes() == (ca / 'partition_table/partition-table.bin').read_bytes()
    sb, sc = [sections(a.toolchain_prefix, d / 'aibot_tab5.elf') for d in [ba, ca]]
    # All code section sizes/addresses and all SRAM/RTC static layouts must stay.
    stable = [n for n, v in sb.items() if 0x30000000 <= v['address'] < 0x40000000
              or 0x4ff00000 <= v['address'] < 0x50200000]
    stable += ['.flash.text', '.flash.appdesc']
    for name in stable:
        assert sb[name] == sc[name], (name, sb[name], sc[name])
    stack = {}
    for file in ba.rglob('*.su'):
        rel = file.relative_to(ba)
        other = ca / rel
        assert other.is_file(), rel
        def normalized(path):
            return re.sub(r'^.*?/([^/:]+:\d+:\d+:)', r'\1', path.read_text(), flags=re.M)
        assert normalized(file) == normalized(other), str(rel)
        stack[str(rel)] = normalized(file).splitlines()
    assert stack
    decoder_objects = {}
    paths = ['esp-idf/lvgl__lvgl/CMakeFiles/__idf_lvgl__lvgl.dir/src/libs/tiny_ttf/lv_tiny_ttf.c.obj',
             'esp-idf/main/CMakeFiles/__idf_main.dir/tab5_vector_font.c.obj',
             'esp-idf/main/CMakeFiles/__idf_main.dir/tab5_ime.c.obj',
             'esp-idf/main/CMakeFiles/__idf_main.dir/tab5_pinyin_data.c.obj']
    for rel in paths:
        outputs = []
        for directory in [ba, ca]:
            text = subprocess.check_output([a.toolchain_prefix + 'objdump', '-dr', str(directory / rel)], text=True)
            text = text[text.index('Disassembly of section'):]
            # Ignore objdump's symbolic comments guessed from DWARF labels;
            # retain opcode bytes, operands, labels and actual relocation rows.
            text = re.sub(r' #.*', '', text)
            outputs.append(text)
        assert outputs[0] == outputs[1], rel
        decoder_objects[rel] = hashlib.sha256(outputs[0].encode()).hexdigest()
    report = {'baselineVersion': '0.2.328-ui', 'candidateVersion': '0.2.329-ui R1',
              'applicationBytes': {'baseline': sizes[0], 'candidate': sizes[1], 'saved': sizes[0] - sizes[1]},
              'otaSlotBytes': slot, 'minimumOtaFreeBytes': 65536,
              'otaFreeBytes': {'baseline': slot - sizes[0], 'candidate': slot - sizes[1]},
              'growthBudgetAfterReserveBytes': slot - sizes[1] - 65536,
              'sourceChangedFiles': changed, 'publishedBaselineComparison': published_comparison, 'sections': {'baseline': sb, 'candidate': sc},
              'stableCodeAndRamSections': stable, 'targetStackUsageFilesEqual': len(stack),
              'targetStackFrames': stack, 'decoderInstructionsAndRelocationsEqual': decoder_objects,
              'artifacts': {label: {file: sha(d / file) for file in ['aibot_tab5.bin', 'aibot_tab5.elf', 'aibot_tab5.map']}
                            for label, d in [('baseline', ba), ('candidate', ca)]},
              'deviceOperationPerformed': False, 'devicePerformanceVerified': False}
    a.output.write_text(json.dumps(report, indent=2) + '\n')
    print(json.dumps({k: v for k, v in report.items() if k not in ['sections', 'targetStackFrames']}, indent=2))

if __name__ == '__main__':
    main()
