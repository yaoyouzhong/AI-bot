"""Verify annual complete text survives packaging, with bounded UTF-8 pages."""
import copy
import argparse
import hashlib
import json
from datetime import date, timedelta
from pathlib import Path
from package_daily_art import ROOT, select_guides, text_pages


def run(output=None, guides=None, catalog=None):
    document = json.loads((guides or ROOT / 'docs/art-guides/annual-materials-2026-10-12.zh.json').read_text(encoding='utf-8-sig'))
    selected = document['works']
    if catalog:
        catalogue = json.loads(catalog.read_text(encoding='utf-8-sig'))
        by_id = {row['id']: row for row in selected}
        selected = [by_id[work['id']] for work in catalogue]
        assert len({row['id'] for row in selected}) == len(catalogue), 'Duplicate candidate identity'
    rows = [row for row in selected if row['transcription']['status'] in ('source_verified', 'reference_verified')
            and len(row['transcription'].get('completeReferenceText', row['transcription'].get('text', '')).encode()) >= 8192]
    # Text-transport verification is independent of appreciation-source review.
    for row in rows:
        row['looking'] = ''
    works = [{**row, 'frames': ['fixture.jpg'], 'source': row['sources'][0]['url'], 'license': 'CC0'} for row in rows]
    packaged = select_guides(document, works, '2026.10.12')
    proof = []
    native = []
    for source, row in zip(rows, packaged['works']):
        original = row['transcription']
        full = original.get('completeReferenceText', original['text'])
        assert full == source['transcription'].get('completeReferenceText', source['transcription']['text'])
        sha = hashlib.sha256(full.encode()).hexdigest()
        assert original.get('completeReferenceTextSha256', sha) == sha
        pages = text_pages(full)
        assert ''.join(pages) == full and all(len(page.encode()) <= 4095 for page in pages)
        assert not original.get('completeReferenceFile')
        proof.append({'id': row['id'], 'bytes': len(full.encode()), 'pages': len(pages), 'sha256': sha})
        reader = {key: row.get(key, '') for key in ('workId', 'title', 'author', 'period', 'museum', 'brief', 'overview', 'looking')}
        reader.update(transcription=pages[0], explanation=original['explanation'], transcriptionPages=len(pages), transcriptionSha256=sha)
        native.append({'id': row['id'], 'date': (date(2026, 1, 1) + timedelta(days=selected.index(source))).isoformat(), 'guide': reader, 'fullText': full,
                       'pages': [{'workId': row['workId'], 'page': index, 'pages': len(pages), 'sha256': sha,
                                  'pageSha256': hashlib.sha256(page.encode()).hexdigest(), 'text': page} for index, page in enumerate(pages)]})
    assert {row['id'] for row in proof} == {row['id'] for row in rows}
    if rows:
        bad = copy.deepcopy(packaged)
        bad['works'][0]['transcription']['completeReferenceTextSha256'] = '0' * 64
        try:
            select_guides(bad, works, '2026.10.12')
            raise AssertionError('Changed complete text accepted')
        except ValueError:
            pass
        unreviewed = copy.deepcopy(packaged)
        unreviewed['works'][0]['transcription']['status'] = 'withheld_pending_review'
        assert 'completeReferenceText' not in select_guides(unreviewed, works, '2026.10.12')['works'][0]['transcription']
    hostile = '<>&"\'+`\\\n𠀀文' * 1000
    assert ''.join(text_pages(hostile)) == hostile
    if output:
        output.mkdir(parents=True, exist_ok=False)
        (output / 'native-source-preflight.json').write_text(json.dumps(native, ensure_ascii=False), encoding='utf-8')
        (output / 'verification.json').write_text(json.dumps(proof, indent=2), encoding='utf-8')
    print('GALLERY_LONG_TEXT_PACKAGER_OK ' + json.dumps({'selectedWorks': len(selected), 'longOriginals': proof}))


if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',type=Path,help='Optional source preflight fixture; final acceptance uses the production imported-pack fixture')
    parser.add_argument('--guides', type=Path, help='Actual candidate guides; defaults to the archived annual guide')
    parser.add_argument('--catalog', type=Path, help='Actual candidate catalogue, in gallery order')
    args = parser.parse_args()
    run(args.output, args.guides, args.catalog)
