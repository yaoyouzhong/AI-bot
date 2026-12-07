"""Verify the four actual candidate ZIPs without installing a gallery."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile

from art_reading_contract import reading_statistics
from package_daily_art import select_guides


def verify(packs):
    expected = {('painting', 'annual'), ('painting', 'full'),
                ('calligraphy', 'annual'), ('calligraphy', 'full')}
    reports, collections = [], {}
    for path in packs:
        with zipfile.ZipFile(path) as archive:
            names = archive.namelist()
            if len(names) != len(set(names)):
                raise ValueError('Duplicate archive entry: ' + path.name)
            read = lambda name: json.loads(archive.read(name).decode('utf-8-sig'))
            manifest = read('PACK.json')
            key = manifest['category'], manifest.get('collection', 'annual')
            if manifest['schemaVersion'] != 2 or key not in expected or key in collections:
                raise ValueError('Unexpected or repeated candidate collection: ' + str(key))
            files = manifest['files']
            required = {'catalog.json', 'guides.zh.json', 'selection.json', 'provenance.json',
                        'LICENSE', 'THIRD_PARTY_NOTICES.md', 'README.md'}
            if not required <= files.keys():
                raise ValueError('Candidate metadata or notices missing')
            if set(names) != set(files) | {'PACK.json'}:
                raise ValueError('Archive entries differ from manifest: ' + path.name)
            for name, sha in files.items():
                with archive.open(name) as stream:
                    actual = hashlib.file_digest(stream, 'sha256').hexdigest()
                if actual != sha:
                    raise ValueError('Candidate file checksum mismatch: ' + name)
            works, guides = read('catalog.json'), read('guides.zh.json')
            if len(works) != manifest['works'] or not works or any(work['category'] != key[0] for work in works):
                raise ValueError('Candidate work count/category mismatch')
            if len({work['id'] for work in works}) != len(works) or len({work['workId'] for work in works}) != len(works):
                raise ValueError('Duplicate candidate work identity')
            selected = select_guides(guides, works, manifest['version'])
            if len(guides['works']) != len(works):
                raise ValueError('Unexpected candidate guide records')
            ids = {work['id'] for work in works}
            for name in ('selection.json', 'provenance.json'):
                rows = read(name)
                if len(rows) != len(works) or {row['id'] for row in rows} != ids:
                    raise ValueError('Candidate metadata identities differ: ' + name)
            frames = [name for work in works for name in work['frames'] + work['portraitFrames']]
            if (len(frames) != len(set(frames)) or len(frames) != manifest['frames']
                    or set(frames) != {name for name in files if name.endswith('.jpg')}):
                raise ValueError('Candidate frame inventory differs from manifest')
            long_originals = []
            for row in selected['works']:
                original = row['transcription']
                text = original.get('completeReferenceText', original.get('text', ''))
                if original['status'] in ('source_verified', 'reference_verified') and len(text.encode()) >= 8192:
                    long_originals.append({'id': row['id'], 'bytes': len(text.encode()),
                                           'sha256': hashlib.sha256(text.encode()).hexdigest()})
            if key[1] == 'full':
                index = read('annual-index.json')
                if index.get('schema') != 1 or index.get('category') != key[0]:
                    raise ValueError('Candidate annual index schema/category mismatch')
                annual_ids = index['ids']
            else:
                annual_ids = [work['id'] for work in works]
            if len(annual_ids) != len(set(annual_ids)) or not set(annual_ids) <= ids:
                raise ValueError('Candidate annual index mismatch')
            collections[key] = {'annualIds': annual_ids, 'guides': {row['id']: row for row in selected['works']}}
            with path.open('rb') as stream:
                sha = hashlib.file_digest(stream, 'sha256').hexdigest()
            reports.append({'file': path.name, 'sha256': sha, 'bytes': path.stat().st_size,
                            'category': key[0], 'collection': key[1], 'works': len(works), 'frames': len(frames),
                            'filesVerified': len(files), 'readingsByCategory': reading_statistics(selected['works']),
                            'longOriginals': long_originals})
    if collections.keys() != expected:
        raise ValueError('Supply exactly one annual and full pack for both categories')
    for category in ('painting', 'calligraphy'):
        annual, full = collections[category, 'annual'], collections[category, 'full']
        if annual['annualIds'] != full['annualIds']:
            raise ValueError('Full collection annual order differs from curated candidate: ' + category)
        for key, row in annual['guides'].items():
            if row['workId'] != full['guides'][key]['workId'] or row['transcription'] != full['guides'][key]['transcription']:
                raise ValueError('Annual/full reading differs: ' + key)
    return {'status': 'verified', 'actualZipFileHashesVerified': True,
            'nativeWindowsAcceptance': 'pending; run --self-test-gallery-collection-pack on each ZIP', 'packs': reports}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--pack', type=Path, action='append', required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    report = verify(args.pack)
    with args.output.open('x', encoding='utf-8') as stream:
        json.dump(report, stream, ensure_ascii=False, indent=2)
        stream.write('\n')
    print('FOUR_GALLERY_CANDIDATES_OK ' + str(args.output))
