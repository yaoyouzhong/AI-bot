#!/usr/bin/env python3
"""Rebuild a 329-R1 capacity experiment from the verified public 328 archive."""
import argparse
import hashlib
import io
import json
import re
import zipfile
from pathlib import Path
from importlib.metadata import version

import cffsubr
import zopfli.zlib
import zlib
from fontTools.ttLib import TTFont

ARCHIVE_SHA = '7cf1a2db18b5974d4dbc7e8026b4c5c3365a78f421c402e7adb7c82ead2acdc2'
PRIMARY_BYTES = 2358560
PACK_BYTES = 2401188
PACK_SHA = 'e8490e7da8dad53702d70b26dd693bd44766648c9c119aad0cad90778008a3a4'

def sha(data):
    return hashlib.sha256(data).hexdigest()

def optimize(raw):
    original = TTFont(io.BytesIO(raw), recalcTimestamp=False)
    font = TTFont(io.BytesIO(raw), recalcTimestamp=False)
    cffsubr.subroutinize(font)
    output = io.BytesIO()
    font.save(output)
    result = output.getvalue()
    checked = TTFont(io.BytesIO(result), recalcTimestamp=False)
    assert set(original.reader.keys()) == set(checked.reader.keys())
    assert original.getGlyphOrder() == checked.getGlyphOrder()
    assert original.getBestCmap() == checked.getBestCmap()
    # Only Type 2 instruction organization and the SFNT checksum can change.
    for tag in original.reader.keys():
        if tag == 'CFF ':
            continue
        before, after = original.reader[tag], checked.reader[tag]
        if tag == 'head':
            before, after = before[:8] + bytes(4) + before[12:], after[:8] + bytes(4) + after[12:]
        assert before == after, tag
    assert len(result) < len(raw)
    return result

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    for package, pinned in [('fonttools', '4.61.1'), ('cffsubr', '0.3.0'), ('zopfli', '0.2.3')]:
        assert version(package) == pinned, (package, version(package))
    assert sha(args.archive.read_bytes()) == ARCHIVE_SHA, 'Unexpected release archive'
    assert not args.output.exists(), 'Output must be new'
    with zipfile.ZipFile(args.archive) as archive:
        files = {info.filename: archive.read(info) for info in archive.infolist() if not info.is_dir()}
    for name in files:
        assert not Path(name).is_absolute() and '..' not in Path(name).parts
    for row in files['FILES.sha256'].decode().splitlines():
        digest, name = row.split(None, 1)
        assert sha(files[name.lstrip('*')]) == digest, name
    old_files = files.copy()
    main = 'source/firmware/main/'
    raw = zlib.decompress(files[main + 'tab5_ui_outline.zlib'])
    assert len(raw) == PACK_BYTES and sha(raw) == PACK_SHA
    primary = optimize(raw[:PRIMARY_BYTES])
    # Preserve the original output allocation, face offsets, sizes and coverage
    # tables. The SFNT parser ignores this zero-filled trailing face padding.
    new_raw = primary + bytes(PRIMARY_BYTES - len(primary)) + raw[PRIMARY_BYTES:]
    assert len(new_raw) == len(raw) and new_raw[PRIMARY_BYTES:] == raw[PRIMARY_BYTES:]
    packed = zopfli.zlib.compress(new_raw, numiterations=15)
    assert zlib.decompress(packed) == new_raw
    files[main + 'tab5_ui_outline.zlib'] = packed
    files['BASELINE-328-FONT-INPUTS.json'] = files['FONT-INPUTS.json']
    font_inputs = json.loads(files['FONT-INPUTS.json'])
    font_inputs.update({'compressed': len(packed), 'uncompressed': len(new_raw),
                        'rawSha256': sha(new_raw), 'compressedSha256': sha(packed),
                        'processing': 'CFF subroutines repacked; original face sizes and coverage retained'})
    font_inputs['components'][0].update({'sfntBytesBeforePadding': len(primary),
                                         'trailingPaddingBytes': PRIMARY_BYTES - len(primary)})
    files['FONT-INPUTS.json'] = (json.dumps(font_inputs, indent=2) + '\n').encode()
    date_source = files[main + 'tab5_date_serif_data.c'].decode()
    date_raw = bytes(int(h, 16) for h in re.findall(r'0x([0-9a-fA-F]+)', date_source))
    date = optimize(date_raw)
    date_lines = ['/* CFF subroutines repacked by tools/tab5-capacity/repack.py; SIL OFL 1.1. */',
                  '#include <stddef.h>', '#include <stdint.h>', 'const uint8_t tab5_date_serif_data[] = {']
    date_lines.extend('    ' + ','.join(f'0x{v:02x}' for v in date[i:i + 20]) + ',' for i in range(0, len(date), 20))
    date_lines.extend(['};', f'const size_t tab5_date_serif_size = {len(date)};'])
    files[main + 'tab5_date_serif_data.c'] = ('\n'.join(date_lines) + '\n').encode()
    for name, before, after in [('source/firmware/CMakeLists.txt', b'0.2.328-ui', b'0.2.329-ui'),
                                (main + 'build_revision.h', b'AIBOT_INTERNAL_REVISION=R4', b'AIBOT_INTERNAL_REVISION=R1')]:
        assert files[name].count(before) == 1
        files[name] = files[name].replace(before, after)
    changes = [name for name in old_files if name.startswith('source/') and files[name] != old_files[name]]
    assert sorted(changes) == sorted([main + 'tab5_ui_outline.zlib', main + 'tab5_date_serif_data.c',
                                     main + 'build_revision.h', 'source/firmware/CMakeLists.txt'])
    report = {'kind': 'TAB5 329-R1 CFF capacity experiment; not device accepted or released',
              'baselineArchiveSha256': ARCHIVE_SHA, 'baselineVersion': '0.2.328-ui',
              'version': '0.2.329-ui', 'internalRevision': 'R1', 'changedSourceFiles': changes,
              'primary': {'beforeBytes': PRIMARY_BYTES, 'afterBytes': len(primary)},
              'date': {'beforeBytes': len(date_raw), 'afterBytes': len(date)},
              'packRawBytes': PACK_BYTES, 'packRawBeforeSha256': sha(raw), 'packRawAfterSha256': sha(new_raw),
              'faceOffsetsSizesAndCoverageUnchanged': True,
              'outlinePackedBeforeBytes': len(old_files[main + 'tab5_ui_outline.zlib']),
              'outlinePackedAfterBytes': len(packed),
              'runtimeCodeAndConfigUnchanged': True, 'minimumOtaFreeBytes': 65536,
              'deviceOperationPerformed': False, 'devicePerformanceVerified': False,
              'dependencies': {p: version(p) for p in ['fonttools', 'cffsubr', 'zopfli']}}
    files['BASELINE-328-SOURCE-MANIFEST.json'] = files['SOURCE-MANIFEST.json']
    files['SOURCE-MANIFEST.json'] = (json.dumps(report, indent=2) + '\n').encode()
    files['CAPACITY-EXPERIMENT.txt'] = b'Development experiment only. Original 328 publication is unchanged. See SOURCE-MANIFEST.json.\n'
    files['FILES.sha256'] = ''.join(sha(data) + '  ' + name + '\n' for name, data in sorted(files.items()) if name != 'FILES.sha256').encode()
    for name, data in files.items():
        target = args.output / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
    tests = args.output / 'equivalence-inputs'
    tests.mkdir()
    for name, data in [('primary-before.otf', raw[:PRIMARY_BYTES]), ('primary-after.otf', primary),
                       ('date-before.otf', date_raw), ('date-after.otf', date),
                       ('outline-before.raw', raw), ('outline-after.raw', new_raw)]:
        (tests / name).write_bytes(data)
    (args.output / 'REPACK.json').write_text(json.dumps(report, indent=2) + '\n')
    print(json.dumps(report, indent=2))

if __name__ == '__main__':
    main()
