"""Exercise product-release orchestration without GitHub mutations."""
from copy import deepcopy
import json
import subprocess
import sys
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch
import zipfile

from artifact_names import ESP_FLASH_TEMPLATE, names
from prepare_esp8266_flash import prepare as prepare_flash
import product_promotion as promotion
from product_release import plan_identity, render_product
from test_product_release import component
import test_release_pipeline as fixtures


class ProductPromotionTests(unittest.TestCase):
    def setUp(self):
        self.bridge = component('bridge', '0.6.20', 'bridge-v0.6.20', 'b', ['AI-bot-bridge-v0.6.20-macos-arm64.zip'])
        self.tab5 = component('tab5', '0.2.321-ui', 'tab5-v0.2.321-ui', 'a', ['AI-bot-tab5-0.2.321-ui-upgrade.zip'])

    def test_preflight_rejects_missing_acceptance_before_any_mutation(self):
        with patch.object(promotion, 'component_plan', side_effect=ValueError('Pending acceptance')), patch.object(promotion, 'reserve_product') as reserve:
            with self.assertRaisesRegex(ValueError, 'Pending acceptance'):
                promotion.promote_product([{'directory':'fixture'}], 'owner/repo', execute=True, publish=True)
            reserve.assert_not_called()

    def test_legacy_frozen_bridge_candidate_uses_component_tag_without_resealing(self):
        fixture = fixtures.CandidateTests(methodName='runTest'); fixture.setUp(); self.addCleanup(fixture.doCleanups)
        folder, candidate = fixture.candidate()
        legacy = dict(candidate); legacy['tag'] = 'v' + legacy['version']
        legacy['candidateId'] = promotion.pipeline.canonical_id({k:v for k,v in legacy.items() if k != 'candidateId'})
        promotion.pipeline.write(folder / 'CANDIDATE.json', legacy)
        acceptance = fixture.accepted(folder, legacy)
        plan = promotion.component_plan({'directory':folder, 'acceptance':acceptance})
        self.assertEqual(plan['candidate']['tag'], 'bridge-v' + legacy['version'])
        self.assertEqual(plan['candidate']['candidateId'], legacy['candidateId'])
        self.assertEqual(promotion.pipeline.read(folder / 'CANDIDATE.json'), legacy)

    def test_product_assets_reuse_exact_accepted_bytes_and_checksums(self):
        fixture = fixtures.CandidateTests(methodName='runTest'); fixture.setUp(); self.addCleanup(fixture.doCleanups)
        folder, candidate = fixture.candidate()
        acceptance = fixture.accepted(folder, candidate)
        plan = promotion.component_plan({'directory':folder, 'acceptance':acceptance})
        with tempfile.TemporaryDirectory() as temp:
            out = Path(temp) / 'product'
            manifest = promotion.stage_product([plan], out)
            self.assertEqual(set(manifest), {plan['downloads'][0]['name'], 'SHA256SUMS.txt'})
            name = plan['downloads'][0]['name']
            source = plan['sources'][name]
            self.assertEqual(manifest[name], candidate['files'][source])
            self.assertIn(manifest[name]['sha256'] + '  ' + name, (out / 'SHA256SUMS.txt').read_text())
            self.assertEqual(promotion.stage_product([plan], out), manifest)
            (out / name).write_bytes(b'corrupt')
            with self.assertRaisesRegex(ValueError, 'Existing product payload differs'):
                promotion.stage_product([plan], out)

    def test_real_sealed_bridge_and_firmware_candidates_produce_one_scoped_product(self):
        fixture = fixtures.CandidateTests(methodName='runTest'); fixture.setUp(); self.addCleanup(fixture.doCleanups)
        bridge_dir, bridge = fixture.candidate(platform='windows', suffix='bridge')
        tab_dir, tab = fixture.candidate(platform='all', suffix='tab', component='tab5')
        entries = [{'directory':bridge_dir, 'acceptance':fixture.accepted(bridge_dir, bridge, suffix='bridge')},
                   {'directory':tab_dir, 'acceptance':fixture.accepted(tab_dir, tab, suffix='tab')}]
        result = promotion.promote_product(entries, 'owner/repo')
        self.assertFalse(result['execute'])
        self.assertEqual(set(result['components']), {'bridge-v' + bridge['version'], 'tab5-v' + tab['version']})
        plans = [promotion.component_plan(entry) for entry in entries]
        page = render_product('owner/repo', '0.6.21', plans)
        self.assertIn('桌面桥接 ' + bridge['version'], page['body'])
        tab5_display_version = tab['version'].split('.')[-1].removesuffix('-ui')
        self.assertIn(f'## TAB5 固件 {tab5_display_version}\n', page['body'])
        self.assertIn(f'### TAB5 firmware {tab5_display_version}\n', page['body'])
        self.assertNotIn('Mac 应用', page['body'])
        with tempfile.TemporaryDirectory() as temp:
            manifest = promotion.stage_product(plans, Path(temp) / 'product')
            self.assertEqual(len(manifest), 6)  # Windows, first install, TAB5 upgrades, source, checksums.

    def test_esp8266_product_keeps_compact_and_legacy_downloads_from_sealed_candidate(self):
        fixture = fixtures.CandidateTests(methodName='runTest')
        fixture.setUp()
        self.addCleanup(fixture.doCleanups)
        version = fixtures.versions()['esp8266']
        full, legacy = names('esp8266', version)
        flash = ESP_FLASH_TEMPLATE.format(version=version)
        raw = fixture.root / 'raw'
        raw.mkdir()
        with zipfile.ZipFile(raw / full, 'w') as archive:
            archive.writestr('firmware.bin', b'\xe9' + bytes(2047))
            archive.writestr('VERSION', version)
            archive.writestr('COMPONENT.json', '{"component":"esp8266","version":"' + version + '"}')
            archive.writestr('LICENSE', 'Fixture license')
            archive.writestr('THIRD_PARTY_NOTICES.md', 'Fixture notices')
        sha = promotion.pipeline.digest(raw / full)
        (raw / (full + '.sha256')).write_text(f'{sha}  {full}\n', encoding='ascii')
        prepare_flash(raw / full, raw / flash, sha)
        promotion.pipeline.stamp(raw, fixtures.SOURCE, 'esp8266')
        folder, notes = fixture.root / 'sealed', fixture.root / 'esp-notes.md'
        notes.write_text(f'## ESP8266 {version}\n\n- 小屏更新\n\n## English\n\n- Display update\n', encoding='utf-8')
        candidate = promotion.pipeline.assemble(raw, folder, 'esp8266', 'all', fixtures.SOURCE,
                                                require_stamps=True, notes=notes)
        plan = promotion.component_plan({'directory': folder, 'acceptance': fixture.accepted(folder, candidate)})
        output = fixture.root / 'product'
        manifest = promotion.stage_product([plan], output)
        self.assertEqual(set(manifest), {flash, flash + '.sha256', full, legacy, 'SHA256SUMS.txt'})
        self.assertEqual(manifest[flash], candidate['files'][flash])
        self.assertEqual(manifest[flash + '.sha256'], candidate['files'][flash + '.sha256'])
        self.assertEqual(manifest[legacy], candidate['files'][full])
        self.assertIn(f'{sha}  {legacy}', (output / 'SHA256SUMS.txt').read_text(encoding='ascii'))

    def test_canonical_five_offline_and_inventory_guards(self):
        f = fixtures.CandidateTests(methodName='runTest')
        f.setUp()
        self.addCleanup(f.doCleanups)
        entries = []
        for kind in ('bridge', 'tab5'):
            folder, candidate = f.candidate(platform='all', suffix=kind, component=kind)
            entries.append(dict(directory=folder.name, sourceCommit=fixtures.SOURCE,
                                acceptance=f.accepted(folder, candidate, kind).name))
        version = fixtures.versions()['esp8266']
        full, legacy = names('esp8266', version)
        flash = ESP_FLASH_TEMPLATE.format(version=version)
        raw = f.root / 'raw'
        raw.mkdir()
        with zipfile.ZipFile(raw / full, 'w') as archive:
            archive.writestr('firmware.bin', b'\xe9' + bytes(2047))
            archive.writestr('VERSION', version)
            archive.writestr('COMPONENT.json', '{"component":"esp8266","version":"' + version + '"}')
            archive.writestr('LICENSE', 'Fixture license')
            archive.writestr('THIRD_PARTY_NOTICES.md', 'Fixture notices')
        sha = promotion.pipeline.digest(raw / full)
        (raw / (full + '.sha256')).write_text(f'{sha}  {full}\n', encoding='ascii')
        prepare_flash(raw / full, raw / flash, sha)
        promotion.pipeline.stamp(raw, fixtures.SOURCE, 'esp8266')
        folder, notes = f.root / 'sealed', f.root / 'esp-notes.md'
        notes.write_text(f'## ESP8266 {version}\n\n- 小屏更新\n\n## English\n\n- Display update\n', encoding='utf-8')
        candidate = promotion.pipeline.assemble(raw, folder, 'esp8266', 'all', fixtures.SOURCE,
                                                require_stamps=True, notes=notes)

        entries.append(dict(directory=folder.name, sourceCommit=fixtures.SOURCE,
                            acceptance=f.accepted(folder, candidate, 'esp').name))
        path = f.root / 'plan.json'
        plan = dict(schemaVersion=2, repository='owner/repo', publicAssetProfile=promotion.FIVE,
                    candidates=entries)
        promotion.pipeline.write(path, plan)
        cli = Path(promotion.pipeline.__file__)
        report = json.loads(subprocess.check_output(
            [sys.executable, '-B', str(cli), 'promote-set', str(path)], encoding='utf-8'))
        self.assertFalse(report['execute'])
        self.assertEqual(report, promotion.promote_product_set(path))
        _, parsed = promotion.release_entries(path)
        parts = [promotion.component_plan(e) for e in parsed]
        expected = {'SHA256SUMS.txt', flash, flash + '.sha256'}
        for key in ('windows', 'macos', 'tab5-first', 'tab5-upgrade'):
            expected.add(names(key, fixtures.versions()['tab5' if key.startswith('tab5') else 'bridge'])[0])
        self.assertEqual(set(report['assets']), expected)
        self.assertNotEqual(report['identity'], plan_identity([dict(p, profile=None) for p in parts]))
        out = f.root / 'public'
        self.assertEqual(report['assets'], promotion.stage_product(parts, out))
        self.assertEqual(report['assets'], promotion.stage_product(parts, out))
        with patch.object(promotion, 'reserve_product') as reserve:
            with self.assertRaisesRegex(ValueError, 'compatibility'):
                promotion.promote_product_set(path, execute=True)
            promotion.pipeline.write(f.root / 'updater-compatibility.json', {'identity':'old','result':'passed'})
            with self.assertRaisesRegex(ValueError, 'compatibility'):
                promotion.promote_product_set(path, execute=True)
            reserve.assert_not_called()
        for change in ({'schemaVersion':1}, {'publicAssetProfile':'typo'}, {'candidates':entries[:2]}):
            promotion.pipeline.write(path, {**plan, **change})
            with self.assertRaises(ValueError):
                promotion.promote_product_set(path)
        for key in (legacy, full, 'source.zip'):
            bad = deepcopy(parts)
            bad[-1]['sources'][key] = full
            with self.assertRaises(ValueError):
                promotion.stage_product(bad, out)
        bad = deepcopy(parts)
        del bad[-1]['sources'][flash + '.sha256']
        with self.assertRaises(ValueError):
            promotion.stage_product(bad, out)
        remote = [dict(name=k, size=r['bytes'], digest='sha256:' + r['sha256'])
                  for k, r in report['assets'].items()]
        promotion.pipeline.verify_remote({'assets':remote}, report['assets'])
        for bad in (remote[:-1], remote + remote[:1], remote + [dict(name=legacy)],
                    [dict(remote[0], digest='sha256:' + '0'*64)] + remote[1:]):
            with self.assertRaises(ValueError):
                promotion.pipeline.verify_remote({'assets':bad}, report['assets'])
        (out / 'SHA256SUMS.txt').write_text('incorrect')
        with self.assertRaises(ValueError):
            promotion.stage_product(parts, out)
        sc = folder / (flash + '.sha256')
        sc.write_text('0'*64 + '  ' + flash)
        parts[-1]['candidate']['files'][sc.name] = promotion.pipeline.file_record(sc)
        with self.assertRaisesRegex(ValueError, 'ESP checksum'):
            promotion.stage_product(parts, f.root / 'bad-sidecar')

    def test_dry_run_is_offline_and_reports_only_selected_component(self):
        with patch.object(promotion, 'component_plan', return_value=self.tab5), patch.object(promotion.pipeline, 'require_release_scope', return_value={}), patch.object(promotion, 'reserve_product') as reserve:
            result = promotion.promote_product([{'directory':'fixture'}], 'owner/repo', publish=True)
            self.assertFalse(result['execute'])
            self.assertEqual(result['components'], ['tab5-v0.2.321-ui'])
            reserve.assert_not_called()

    def test_single_and_combined_publish_exactly_one_product_page(self):
        esp8266 = component('esp8266', '0.5.8', 'esp8266-v0.5.8', 'e', ['AI-bot-esp8266-0.5.8-flash.zip'])
        for components in ([self.tab5], [self.bridge], [esp8266], [self.bridge, self.tab5, esp8266]):
            with self.subTest(components=len(components)):
                product = render_product('owner/repo', '0.6.21', components)
                release = {'tag_name':product['tag'], 'name':product['title'], 'body':product['body'],
                           'draft':True, 'prerelease':False, 'assets':[], 'html_url':'https://example.com/release'}
                def run_cli(args, **kwargs):
                    self.assertEqual(args[-1], '--latest=true')
                    release['draft'] = False
                    return SimpleNamespace(returncode=0, stdout=b'')
                manifest = {'fixture.zip': {'bytes': 10, 'sha256': 'a' * 64}}
                def upload(*args, **kwargs):
                    release['assets'] = [{'name':'fixture.zip', 'size':10, 'digest':'sha256:' + 'a' * 64}]
                entries = [{'directory':str(i), 'acceptance':'fixture'} for i in range(len(components))]
                with patch.object(promotion, 'component_plan', side_effect=components), patch.object(promotion.pipeline, 'require_release_scope', return_value={}), patch.object(promotion, 'stage_product', return_value=manifest), patch.object(promotion, 'reserve_product', return_value=(product, release)) as reserve, patch.object(promotion.pipeline, 'ensure_tag') as ensure_tag, patch.object(promotion.pipeline, 'upload', side_effect=upload), patch.object(promotion.pipeline, 'closeout', return_value={}), patch.object(promotion.pipeline, 'write'), patch.object(promotion.pipeline, 'remote_identity', side_effect=lambda *_: deepcopy(release)), patch.object(promotion.pipeline, 'run_cli', side_effect=run_cli) as cli:
                    result = promotion.promote_product(entries, 'owner/repo', execute=True, publish=True)
                    self.assertTrue(result['published'])
                    self.assertEqual(result['productTag'], 'v0.6.21')
                    self.assertEqual([call.args[1] for call in ensure_tag.call_args_list],
                                     [item['candidate'] for item in components])
                    reserve.assert_called_once(); cli.assert_called_once()

    def test_existing_matching_draft_is_reused(self):
        product = render_product('owner/repo', '0.6.21', [self.tab5])
        draft = {'tag_name':product['tag'], 'name':product['title'], 'body':product['body'],
                 'draft':True, 'prerelease':False, 'assets':[]}
        with patch.object(promotion, 'public_releases', return_value=[draft]), patch.object(promotion, 'orphan_matches', return_value=True), patch.object(promotion, 'ensure_product_tag') as ensure:
            actual, record = promotion.reserve_product('owner/repo', [self.tab5], {})
            self.assertEqual(actual, product); self.assertEqual(record, draft); ensure.assert_not_called()

    def test_failed_component_never_publishes_product_page(self):
        product = render_product('owner/repo', '0.6.21', [self.tab5])
        draft = {'tag_name':product['tag'], 'name':product['title'], 'body':product['body'],
                 'draft':True, 'prerelease':False, 'assets':[], 'html_url':'https://example.com'}
        with patch.object(promotion, 'component_plan', return_value=self.tab5), patch.object(promotion.pipeline, 'require_release_scope', return_value={}), patch.object(promotion, 'stage_product', return_value={}), patch.object(promotion, 'reserve_product', return_value=(product, draft)), patch.object(promotion.pipeline, 'ensure_tag', side_effect=ValueError('component failed')), patch.object(promotion.pipeline, 'upload') as upload, patch.object(promotion.pipeline, 'run_cli') as cli:
            with self.assertRaisesRegex(ValueError, 'component failed'):
                promotion.promote_product([{'directory':'fixture', 'acceptance':'fixture'}], 'owner/repo', execute=True, publish=True)
            self.assertTrue(draft['draft']); upload.assert_not_called(); cli.assert_not_called()

    def test_unknown_orphan_tag_blocks_instead_of_skipping_version(self):
        with patch.object(promotion, 'public_releases', return_value=[{'tag_name':'v0.6.20', 'body':''}]), patch.object(promotion, 'product_tags', return_value=['v0.6.20','v0.6.21']), patch.object(promotion, 'orphan_matches', return_value=False), patch.object(promotion, 'ensure_product_tag') as ensure:
            with self.assertRaisesRegex(ValueError, 'no release'):
                promotion.reserve_product('owner/repo', [self.tab5], {})
            ensure.assert_not_called()

    def test_unrelated_draft_cannot_claim_next_product_tag(self):
        releases = [{'tag_name':'v0.6.20', 'body':''},
                    {'tag_name':'v1.0.44', 'body':'unrelated draft', 'draft':True}]
        with patch.object(promotion, 'public_releases', return_value=releases), patch.object(promotion, 'product_tags', return_value=['v0.6.20']), patch.object(promotion, 'ensure_product_tag') as ensure:
            with self.assertRaisesRegex(ValueError, 'unrelated release'):
                promotion.reserve_product('owner/repo', [self.tab5], {})
            ensure.assert_not_called()

    def test_outstanding_product_draft_prevents_out_of_order_release(self):
        other = {'tag_name':'v0.6.21', 'body':'<!-- aibot-product-release:' + 'f'*64 + ' -->', 'draft':True}
        with patch.object(promotion, 'public_releases', return_value=[other]), patch.object(promotion, 'product_tags', return_value=['v0.6.20','v0.6.21']), patch.object(promotion, 'ensure_product_tag') as ensure:
            with self.assertRaisesRegex(ValueError, 'draft is already reserved'):
                promotion.reserve_product('owner/repo', [self.tab5], {})
            ensure.assert_not_called()

    def test_older_reserved_product_cannot_supersede_newer_public_release(self):
        product = render_product('owner/repo', '0.6.21', [self.tab5])
        draft = {'tag_name':product['tag'], 'name':product['title'], 'body':product['body'], 'draft':True, 'prerelease':False, 'assets':[]}
        newer = {'tag_name':'v0.6.22', 'body':'', 'draft':False, 'prerelease':False}
        with patch.object(promotion, 'public_releases', return_value=[draft, newer]):
            with self.assertRaisesRegex(ValueError, 'newer product release'):
                promotion.reserve_product('owner/repo', [self.tab5], {})

    def test_orphan_from_same_candidate_reuses_reserved_number(self):
        product = render_product('owner/repo', '0.6.21', [self.tab5])
        draft = {'tag_name':product['tag'], 'name':product['title'], 'body':product['body'],
                 'draft':True, 'prerelease':False, 'assets':[]}
        with patch.object(promotion, 'public_releases', return_value=[{'tag_name':'v0.6.20', 'body':''}]), patch.object(promotion, 'product_tags', return_value=['v0.6.20','v0.6.21']), patch.object(promotion, 'orphan_matches', return_value=True), patch.object(promotion, 'ensure_product_tag') as ensure, patch.object(promotion.pipeline, 'run_cli') as cli, patch.object(promotion.pipeline, 'remote_identity', return_value=draft):
            actual, _ = promotion.reserve_product('owner/repo', [self.tab5], {})
            self.assertEqual(actual['tag'], 'v0.6.21')
            ensure.assert_not_called(); cli.assert_called_once()

    def test_renamed_historical_page_keeps_exact_tag_and_identity(self):
        product = render_product('owner/repo', '0.6.35', [self.tab5])
        release = {'tag_name': product['tag'], 'name': 'AI-bot v1.0.43',
                   'body': product['body'], 'draft': False, 'prerelease': False}
        promotion.verify_product_release(release, product)
        promotion.verify_product_release(dict(release, name=product['title']), product)
        for changes in ({'tag_name': 'v1.0.43'}, {'name': 'AI-bot v1.0.42'},
                        {'body': 'Unrelated release'}, {'draft': True}):
            with self.subTest(changes=changes):
                with self.assertRaisesRegex(ValueError, 'accepted component scope'):
                    promotion.verify_product_release(dict(release, **changes), product)

    def test_only_public_mapped_display_versions_accept_descriptive_titles(self):
        for patch in range(21, 36):
            with self.subTest(patch=patch):
                product = render_product('owner/repo', f'0.6.{patch}', [self.tab5])
                mapped = patch + 8
                release = {'tag_name': product['tag'], 'name': f'v1.0.{mapped} 实际更新',
                           'body': product['body'], 'draft': False, 'prerelease': False}
                promotion.verify_product_release(release, product)
                for changes in ({'name': f'v1.0.{mapped}0 错误'}, {'name': f'v1.0.{mapped-1} 更新'},
                                {'tag_name': f'v1.0.{mapped}'}, {'draft': True}, {'prerelease': True},
                                {'body': 'missing identity'}):
                    with self.assertRaises(ValueError):
                        promotion.verify_product_release(dict(release, **changes), product)
        old = render_product('owner/repo', '0.6.20', [self.tab5])
        with self.assertRaises(ValueError):
            promotion.verify_product_release({'tag_name': old['tag'], 'name':'v1.0.28 旧版本',
                'body':old['body'], 'draft':False, 'prerelease':False}, old)

    def test_short_summary_title_preserves_all_other_scope_checks(self):
        product = render_product('owner/repo', '1.0.53', [self.tab5])
        release = {'tag_name': product['tag'], 'name': 'v1.0.53 双语·Mac内存修复',
                   'body': product['body'], 'draft': False, 'prerelease': False}
        promotion.verify_product_release(release, product)
        promotion.verify_product_release(dict(release, draft=True), product)
        for changes in ({'tag_name': 'v1.0.54'}, {'name': 'v1.0.530 双语'},
                        {'body': 'Unrelated release'}, {'prerelease': True},
                        {'draft': True, 'body': product['body'] + 'changed draft'}):
            with self.subTest(changes=changes):
                with self.assertRaisesRegex(ValueError, 'accepted component scope'):
                    promotion.verify_product_release(dict(release, **changes), product)

    def test_interrupted_or_retried_promotion_reuses_one_product_release(self):
        product = render_product('owner/repo', '1.0.44', [self.tab5])
        manifest = {'fixture.zip': {'bytes': 10, 'sha256': 'a' * 64}}
        state = {'release': None, 'created': 0, 'uploaded': 0, 'published': 0, 'tags': ['v0.6.20']}
        def releases(_):
            return [{'tag_name':'v0.6.20', 'body':''}] + ([deepcopy(state['release'])] if state['release'] else [])
        def ensure(_, tag, identity): state['tags'].append(tag)
        def run_cli(args, **_):
            if args[:2] == ['release', 'create']:
                state['created'] += 1
                self.assertEqual(Path(args[args.index('--notes-file') + 1]).read_text(encoding='utf-8'), product['body'])
                state['release'] = {'tag_name':product['tag'], 'name':product['title'], 'body':product['body'], 'draft':True, 'prerelease':False, 'assets':[], 'html_url':'https://example.com/release'}
            elif args[:2] == ['release', 'edit']:
                state['published'] += 1; state['release']['draft'] = False
            else: self.fail('Unexpected GitHub mutation')
            return SimpleNamespace(returncode=0, stdout=b'')
        def upload(*args, **_):
            state['uploaded'] += 1
            state['release']['assets'] = [{'name':'fixture.zip', 'size':10, 'digest':'sha256:' + 'a' * 64}]
        entry = {'directory':'fixture', 'acceptance':'fixture'}
        with patch.object(promotion, 'component_plan', return_value=self.tab5), patch.object(promotion.pipeline, 'require_release_scope', return_value={}), patch.object(promotion, 'stage_product', return_value=manifest), patch.object(promotion, 'public_releases', side_effect=releases), patch.object(promotion, 'product_tags', side_effect=lambda: state['tags']), patch.object(promotion, 'ensure_product_tag', side_effect=ensure), patch.object(promotion, 'orphan_matches', return_value=True), patch.object(promotion.pipeline, 'run_cli', side_effect=run_cli), patch.object(promotion.pipeline, 'remote_identity', side_effect=lambda *_: deepcopy(state['release'])), patch.object(promotion.pipeline, 'ensure_tag') as ensure_component, patch.object(promotion.pipeline, 'upload', side_effect=upload), patch.object(promotion.pipeline, 'closeout', return_value={}), patch.object(promotion.pipeline, 'write'):
            first = promotion.promote_product([entry], 'owner/repo', execute=True, publish=True)
            second = promotion.promote_product([entry], 'owner/repo', execute=True, publish=True)
            self.assertEqual(first['productTag'], 'v1.0.44')
            self.assertEqual(second['productTag'], first['productTag'])
            self.assertEqual((state['created'], state['uploaded'], state['published']), (1, 1, 1))
            ensure_component.assert_called_once()


if __name__ == '__main__': unittest.main()
