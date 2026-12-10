#!/usr/bin/env python3
"""Share already-identical immutable sprite payloads without changing playback or codecs."""
import argparse
import hashlib
import json
import re
import zipfile
from pathlib import Path

R1_ARCHIVE_SHA = '3d2fbfc1885e488de06e8996dc7932d7dc0ea80ceb393c5079bb9bfe41f4c564'
R1_INVENTORY_SHA = 'd1ab51fe239a8a16ff31b3c2c355a6171131072bb43f06e4fe31ba054d9eb2d9'
MAIN = 'source/firmware/main/'


def sha(data):
    return hashlib.sha256(data).hexdigest()


def repack(text, stem, alignment_padding=0):
    stream_match = re.search(rf'({stem}_stream\[)(\d+)(\]\s*=\s*\{{)(.*?)(\}};)', text, re.S)
    table_match = re.search(rf'({stem}_frames\[\]\s*=\s*\{{)(.*?)(\}};)', text, re.S)
    assert stream_match and table_match
    old = bytes(map(int, re.findall(r'\d+', stream_match[4])))
    assert len(old) == int(stream_match[2])
    rows = [tuple(map(int, re.findall(r'\d+', row))) for row in re.findall(r'\{([^}]+)\}', table_match[2])]
    new = bytearray()
    new_rows, duplicates, originals = [], [], {}
    cursor = 0
    for index, (offset, count, *dims) in enumerate(rows):
        assert offset == cursor and count > 0 and offset + count <= len(old)
        cursor += count
        payload = old[offset:offset + count]
        key = (payload, tuple(dims))
        if key not in originals:
            originals[key] = (index, len(new))
            new.extend(payload)
        else:
            duplicates.append({'frame': index, 'sameAs': originals[key][0], 'bytes': count})
        new_rows.append((originals[key][1], count, *dims))
    assert cursor == len(old)
    for before, after in zip(rows, new_rows):
        assert before[1:] == after[1:]
        assert old[before[0]:before[0]+before[1]] == new[after[0]:after[0]+after[1]]
    saved_payload = len(old) - len(new)
    assert saved_payload == sum(row['bytes'] for row in duplicates)
    # Preserve the prior linker TLS alignment (which FreeRTOS copies to each
    # task stack). No frame references alignment bytes.
    new.extend(bytes(alignment_padding))
    replacement_stream = stream_match[1] + str(len(new)) + stream_match[3] + '\n' + ''.join(
        '    ' + ','.join(map(str, new[i:i+24])) + ',\n' for i in range(0, len(new), 24)) + stream_match[5]
    replacement_table = table_match[1] + '\n' + ''.join('    {' + ','.join(map(str, row)) + '},\n' for row in new_rows) + table_match[3]
    result = text[:table_match.start()] + replacement_table + text[table_match.end():]
    result = result[:stream_match.start()] + replacement_stream + result[stream_match.end():]
    return result, {'frames':len(rows), 'uniqueFrames':len(originals), 'beforeBytes':len(old), 'afterBytes':len(new),
                    'savedPayloadBytes':saved_payload, 'alignmentPaddingBytes':alignment_padding, 'savedBytes':len(old)-len(new), 'duplicates':duplicates, 'allEncodedFrameBytesEqual':True}


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('r1_archive', type=Path)
    ap.add_argument('output', type=Path)
    args = ap.parse_args()
    assert not args.output.exists()
    if args.r1_archive.is_dir():
        # R1 can be regenerated from the official 328 archive independently;
        # ZIP container timestamps do not need to be identical.
        inventory = (args.r1_archive/'FILES.sha256').read_bytes()
        assert sha(inventory)==R1_INVENTORY_SHA
        files = {'FILES.sha256':inventory}
        for row in inventory.decode().splitlines():
            _,name=row.split(None,1)
            assert not Path(name).is_absolute() and '..' not in Path(name).parts
            files[name]=(args.r1_archive/name).read_bytes()
    else:
        assert sha(args.r1_archive.read_bytes()) == R1_ARCHIVE_SHA
        with zipfile.ZipFile(args.r1_archive) as z:
            files = {info.filename:z.read(info) for info in z.infolist() if not info.is_dir()}
    assert sha(files['FILES.sha256'])==R1_INVENTORY_SHA
    for name in files:
        assert not Path(name).is_absolute() and '..' not in Path(name).parts
    for row in files['FILES.sha256'].decode().splitlines():
        digest, name = row.split(None, 1)
        assert sha(files[name]) == digest
    original = files.copy()
    report = {'kind':'TAB5 329-R2 identical frame storage sharing experiment', 'version':'0.2.329-ui',
              'internalRevision':'R2', 'r1ArchiveSha256':R1_ARCHIVE_SHA,'r1SourceCommit':'4d615b765f6b7dbb3d51a67d34b1d29d0b0109d5',
              'minimumOtaFreeBytes':65536,'deviceOperationPerformed':False,'devicePerformanceVerified':False}
    for stem in ('codex_pet','claude_pet'):
        name = MAIN + stem + '_data.inc'
        result, report[stem] = repack(files[name].decode(),stem,88 if stem=='codex_pet' else 0)
        files[name] = result.encode()
    revision = MAIN + 'build_revision.h'
    assert files[revision].count(b'AIBOT_INTERNAL_REVISION=R1') == 1
    files[revision] = files[revision].replace(b'AIBOT_INTERNAL_REVISION=R1',b'AIBOT_INTERNAL_REVISION=R2')
    changed = [n for n in original if n.startswith('source/') and files[n] != original[n]]
    assert set(changed) == {revision,MAIN+'codex_pet_data.inc',MAIN+'claude_pet_data.inc'}
    report['changedSourceFiles'] = changed
    report['runtimeCodeAndConfigUnchanged'] = True
    files['BASELINE-329-R1-SOURCE-MANIFEST.json'] = files['SOURCE-MANIFEST.json']
    files['SOURCE-MANIFEST.json'] = (json.dumps(report,indent=2)+'\n').encode()
    files['CAPACITY-EXPERIMENT.txt'] = b'329-R2 development experiment, not accepted or released. Original 328 publication unchanged.\n'
    files['FRAME-DEDUP.json'] = files['SOURCE-MANIFEST.json']
    files['FILES.sha256'] = ''.join(sha(data)+'  '+name+'\n' for name,data in sorted(files.items()) if name!='FILES.sha256').encode()
    for name,data in files.items():
        target = args.output / name
        target.parent.mkdir(parents=True,exist_ok=True)
        target.write_bytes(data)
    print(json.dumps({k:v if not isinstance(v,dict) else {x:y for x,y in v.items() if x!='duplicates'} for k,v in report.items()},indent=2))

if __name__ == '__main__':
    main()
