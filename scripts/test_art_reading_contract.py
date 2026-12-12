"""Exercise sourced painting levels, legacy calligraphy and candidate-driven readers."""
import contextlib
import copy
import hashlib
import io
import json
import tempfile
import unittest
import zipfile
from pathlib import Path

from apply_full_art_editorial import apply_readings, verify_reading_evidence
from art_reading_contract import (MUSEUM_PAINTING_INSCRIPTION, PAINTING_LEVELS,
                                  reading_statistics)
from package_daily_art import ROOT, select_guides
from test_gallery_long_readers import run as verify_long_readers
from verify_gallery_candidates import verify as verify_candidates


def fixture(level='poem_or_colophon'):
    scope, marker = PAINTING_LEVELS[level]
    text = '山深春色滿。水遠暮雲低。'
    source = {'id': 'museum', 'url': 'https://www.metmuseum.org/art/collection/search/1',
              'locator': 'Inscriptions, original Chinese script', 'evidenceSha256': hashlib.sha256(text.encode()).hexdigest(),
              'snapshot': 'museum.txt', 'scope': MUSEUM_PAINTING_INSCRIPTION}
    return {'id': 'painting-test', 'workId': 'museum:1', 'category': 'painting', 'title': '山水图',
            'author': '画家', 'period': '', 'museum': '藏馆', 'brief': '山水。', 'overview': '山水。\n\n年代：明代',
            'looking': '', 'sources': [source],
            'transcription': {'status': 'source_verified' if level != 'uncertain' else 'withheld_pending_review',
                              'sourceId': 'museum', 'scope': scope, 'readingLevel': level, 'text': text,
                              'explanation': marker + '仅发布馆方已核对的文字。', 'imageEvidence': []}}


def pack(row):
    work = {**row, 'source': row['sources'][0]['url'], 'license': 'CC0', 'frames': ['fixture.jpg']}
    return select_guides({'schemaVersion': 1, 'language': 'zh-CN', 'works': [row]}, [work], '2026.12.07')['works'][0]


class ReadingContractTests(unittest.TestCase):
    def test_painting_levels_survive_pack_round_trip(self):
        for level in PAINTING_LEVELS:
            with self.subTest(level=level):
                row = fixture(level)
                result = pack(row)
                self.assertEqual(result['transcription']['readingLevel'], level)
                if level == 'uncertain':
                    self.assertEqual(result['transcription']['text'], '')
                    self.assertEqual(result['transcription']['explanation'], '')
                else:
                    self.assertEqual(result['transcription'], row['transcription'])
                    self.assertEqual(pack(result), result)
                self.assertNotIn('snapshot', result['sources'][0])

    def test_false_originals_and_missing_provenance_are_rejected(self):
        mutations = [
            lambda r: r['transcription'].update(text='Shan shen chun se man'),
            lambda r: r['transcription'].update(isRomanized=True),
            lambda r: r['transcription'].update(script='romanized'),
            lambda r: r['transcription'].update(readingLevel='complete'),
            lambda r: r['transcription'].pop('readingLevel'),
            lambda r: r['transcription'].update(explanation='未经标记的题名'),
            lambda r: r['transcription'].update(scope=PAINTING_LEVELS['title'][0]),
            lambda r: r['transcription'].update(sourceId='other'),
            lambda r: r['sources'][0].pop('evidenceSha256'),
            lambda r: r['sources'][0].update(evidenceSha256='bad'),
            lambda r: r['sources'][0].update(url='file:///source'),
            lambda r: r['sources'][0].pop('locator'),
            lambda r: r['transcription'].update(completeReferenceText='另补整首诗'),
            lambda r: r['transcription'].update(status='reference_verified'),
        ]
        for mutate in mutations:
            with self.subTest(mutation=mutate):
                row = fixture()
                mutate(row)
                with self.assertRaises(ValueError):
                    pack(row)
        row = fixture('uncertain')
        row['transcription']['status'] = 'source_verified'
        with self.assertRaises(ValueError):
            pack(row)

    def test_apply_preserves_calligraphy_and_checks_exact_museum_evidence(self):
        row = fixture('partial')
        review = {**row['transcription'], 'sources': row['sources']}
        before = copy.deepcopy(row)
        before['transcription'] = {'status': 'withheld_pending_review'}
        calligraphy = copy.deepcopy(fixture())
        calligraphy.update(id='legacy-calligraphy', category='calligraphy')
        untouched = copy.deepcopy(calligraphy)
        apply_readings([before, calligraphy], {row['id']: review})
        self.assertEqual(before, row)
        self.assertEqual(calligraphy, untouched)
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory).resolve()
            path = root / 'museum.txt'
            path.write_text(review['text'], encoding='utf-8')
            self.assertEqual(verify_reading_evidence({row['id']: review}, root, []), 0)
            path.write_text('被改写的馆方文字', encoding='utf-8')
            # Evidence verification is a fresh operation, not a cache reuse.
            from apply_full_art_editorial import file_digest
            file_digest.cache_clear()
            with self.assertRaises(ValueError):
                verify_reading_evidence({row['id']: review}, root, [])

    def test_reviewed_painting_cannot_be_silently_replaced(self):
        row = fixture()
        review = copy.deepcopy({**row['transcription'], 'sources': row['sources']})
        review['text'] += '春風。'
        with self.assertRaises(ValueError):
            apply_readings([copy.deepcopy(row)], {row['id']: review})
        review['correctsReadingSha256'] = hashlib.sha256(row['transcription']['text'].encode()).hexdigest()
        apply_readings([row], {row['id']: review})
        self.assertEqual(row['transcription']['text'], review['text'])

    def test_statistics_do_not_count_titles_or_signatures_as_complete_poems(self):
        works = [fixture(level) for level in PAINTING_LEVELS]
        stats = reading_statistics(works)['painting']
        self.assertEqual(stats['readable'], 4)
        self.assertEqual(stats['readingLevels'], dict.fromkeys(PAINTING_LEVELS, 1))

    def test_existing_calligraphy_and_annual_data_remain_packable(self):
        for name in ('catalog.zh.json', 'annual-materials-2026-10-12.zh.json'):
            document = json.loads((ROOT / 'docs/art-guides' / name).read_text(encoding='utf-8-sig'))
            rows = [copy.deepcopy(row) for row in document['works'] if row['category'] == 'calligraphy']
            # Appreciation validation is independent of the reading migration.
            for row in rows:
                row['looking'] = ''
            works = [{**row, 'frames': ['fixture.jpg'], 'source': row['sources'][0]['url'], 'license': 'CC0'} for row in rows]
            result = select_guides({**document, 'works': rows}, works, '2026.12.07')
            self.assertEqual(len(result['works']), len(rows))
            for before, after in zip(rows, result['works']):
                original = before['transcription']
                if original['status'] in ('source_verified', 'reference_verified'):
                    self.assertEqual(after['transcription'].get('completeReferenceText', after['transcription']['text']),
                                     original.get('completeReferenceText', original['text']))

    def test_long_reader_count_follows_selected_catalogue_including_zero(self):
        row = fixture()
        row['category'] = 'calligraphy'
        row['transcription'].update(text='文' * 3000, completeReferenceText='文' * 3000,
                                    completeReferenceTextSha256=hashlib.sha256(('文' * 3000).encode()).hexdigest())
        short = fixture()
        short.update(id='short', workId='museum:short')
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            guides = root / 'guides.json'
            guides.write_text(json.dumps({'schemaVersion': 1, 'language': 'zh-CN', 'works': [row, short]}), encoding='utf-8')
            catalogue = root / 'catalog.json'
            for ids, expected in (([row], 1), ([short], 0)):
                catalogue.write_text(json.dumps(ids), encoding='utf-8')
                output = io.StringIO()
                with contextlib.redirect_stdout(output):
                    verify_long_readers(guides=guides, catalog=catalogue)
                report = json.loads(output.getvalue().split(' ', 1)[1])
                self.assertEqual(len(report['longOriginals']), expected)

    def test_four_actual_zip_inventories_and_annual_full_identity(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            paths = []
            for category in ('painting', 'calligraphy'):
                for collection in ('annual', 'full'):
                    row = fixture()
                    row['category'] = category
                    row['id'] = category
                    work = {**row, 'source': row['sources'][0]['url'], 'license': 'CC0',
                            'frames': ['landscape.jpg'], 'portraitFrames': ['portrait.jpg']}
                    encode = lambda value: json.dumps(value, ensure_ascii=False).encode()
                    files = {'catalog.json': encode([work]), 'guides.zh.json': encode({'schemaVersion': 1, 'language': 'zh-CN', 'works': [row]}),
                             'selection.json': encode([{'id': category}]), 'provenance.json': encode([{'id': category}]),
                             'LICENSE': b'license', 'THIRD_PARTY_NOTICES.md': b'notice', 'README.md': b'readme',
                             'landscape.jpg': b'landscape fixture', 'portrait.jpg': b'portrait fixture'}
                    if collection == 'full':
                        files['annual-index.json'] = encode({'schema': 1, 'category': category, 'ids': [category]})
                    manifest = {'schemaVersion': 2, 'version': '2026.12.07', 'category': category, 'collection': collection,
                                'works': 1, 'frames': 2, 'files': {name: hashlib.sha256(data).hexdigest() for name, data in files.items()}}
                    path = root / f'{category}-{collection}.zip'
                    with zipfile.ZipFile(path, 'x') as archive:
                        archive.writestr('PACK.json', encode(manifest))
                        for name, data in files.items():
                            archive.writestr(name, data)
                    paths.append(path)
            report = verify_candidates(paths)
            self.assertEqual(len(report['packs']), 4)
            self.assertTrue(report['actualZipFileHashesVerified'])
            with self.assertRaises(ValueError):
                verify_candidates(paths[:3])
            with self.assertRaises(ValueError):
                verify_candidates(paths + paths[:1])
            path = paths[0]
            with zipfile.ZipFile(path) as archive:
                changed = {name: archive.read(name) for name in archive.namelist()}
            changed['landscape.jpg'] += b'changed'
            with zipfile.ZipFile(path, 'w') as archive:
                for name, data in changed.items():
                    archive.writestr(name, data)
            with self.assertRaises(ValueError):
                verify_candidates(paths)


if __name__ == '__main__':
    unittest.main()
