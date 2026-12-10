"""Product release identity, independent numbering, and scoped notes."""
import unittest

from product_release import historical_product_title, next_product_version, plan_identity, render_product, valid_product_title


def component(kind, version, tag, candidate_id, names):
    title = {'bridge': '桌面桥接', 'tab5': 'TAB5', 'esp8266': 'ESP8266'}[kind]
    return {'candidate': {'component': kind, 'version': version, 'tag': tag, 'candidateId': candidate_id * 64},
            'downloads': [{'name': name, 'label': name} for name in names],
            'notes': f'## 下载\n\n旧入口\n\n## {title} {version}\n\n- 中文更新\n\n## English\n\n- English update\n'}


class ProductReleaseTests(unittest.TestCase):
    def test_descriptive_titles_keep_the_exact_product_version(self):
        for title in ('AI-bot v1.0.53', 'v1.0.53', 'v1.0.53 双语·Mac内存修复',
                      'AI-bot v1.0.53｜中英文界面支持与 Mac 内存泄漏修复'):
            with self.subTest(title=title):
                self.assertTrue(valid_product_title(title, 'v1.0.53'))
        for title in ('v1.0.530 双语', 'v1.0.52 双语', 'AI-bot v1.0.53x',
                      'v1.0.53｜', 'v1.0.53 ', ' v1.0.53 双语',
                      'v1.0.53 双语\nother', 'v1.0.53 双语\u2028other', None):
            with self.subTest(title=title):
                self.assertFalse(valid_product_title(title, 'v1.0.53'))

    def test_product_sequence_ignores_independent_component_tags(self):
        self.assertEqual(next_product_version(['v0.6.35', 'bridge-v0.6.35', 'tab5-v0.2.324-ui']), '1.0.44')
        self.assertEqual(next_product_version(['v0.6.35', 'v1.0.44', 'esp8266-v0.9.0']), '1.0.45')
        with self.assertRaises(ValueError): next_product_version(['tab5-v0.2.320-ui'])

    def test_historical_titles_use_publication_order(self):
        self.assertEqual(historical_product_title('v0.1.1'), 'AI-bot v1.0.0')
        self.assertEqual(historical_product_title('v0.6.5'), 'AI-bot v1.0.13')
        self.assertEqual(historical_product_title('v0.6.35'), 'AI-bot v1.0.43')
        self.assertIsNone(historical_product_title('v0.6.4'))
        self.assertIsNone(historical_product_title('bridge-v0.6.35'))

    def test_single_firmware_product_does_not_invent_bridge(self):
        tab = component('tab5', '0.2.321-ui', 'tab5-v0.2.321-ui', 'a', ['AI-bot-tab5-0.2.321-ui-upgrade.zip'])
        product = render_product('owner/repo', '0.6.21', [tab])
        self.assertEqual(product['title'], 'AI-bot v0.6.21')
        self.assertEqual(product['tag'], 'v0.6.21')
        self.assertIn('- TAB5 固件 321：', product['body'])
        self.assertIn('## TAB5 固件 321\n', product['body'])
        self.assertIn('### TAB5 firmware 321\n', product['body'])
        self.assertIn('/download/v0.6.21/AI-bot-tab5-0.2.321-ui-upgrade.zip', product['body'])
        self.assertNotIn('/tag/tab5-v0.2.321-ui', product['body'])
        self.assertNotIn('桌面桥接', product['body'])
        self.assertIn('English update', product['body'])

    def test_explicit_populated_category_and_platform_notes_keep_markers(self):
        bridge = component('bridge', '0.6.46', 'bridge-v0.6.46', 'b',
                           ['AI-bot-bridge-v0.6.46-windows-x64-setup.exe'])
        bridge['notes'] = ('## 桌面桥接 0.6.46\n\n### Windows\n\n**修复**\n- 刷新状态\n'
                           '\n## English\n\n### Windows\n\n**Fixes**\n- Status refresh\n')
        page = render_product('owner/repo', '1.0.56', [bridge])
        self.assertIn('### Windows\n\n**修复**', page['body'])
        self.assertIn('#### Windows\n\n**Fixes**', page['body'])
        self.assertNotIn('**新增**', page['body'])
        self.assertNotIn('**Other**', page['body'])
        self.assertNotIn('Mac 应用', page['body'])
        self.assertIn('<!-- aibot-product-only -->', page['body'])
        self.assertIn('<!-- aibot-product-release:' + page['identity'] + ' -->', page['body'])

        # User-impacting limitations remain welcome. Internal acceptance logs,
        # simulated DPI boundaries and test coverage belong in separate evidence.
        permitted = dict(bridge, notes=bridge['notes'].replace('- Status refresh',
            '- Status refresh\n\nKnown limitation: Narrow windows may require scrolling.'))
        self.assertIn('Known limitation', render_product('owner/repo', '1.0.56', [permitted])['body'])
        for notes in (bridge['notes'] + '\nValidation boundary: simulated scale\n',
                      bridge['notes'].replace('**Fixes**', '**Other**'),
                      bridge['notes'].replace('- Status refresh', ''),
                      bridge['notes'].replace('**修复**', '**修复**\n\n**优化**')):
            with self.assertRaises(ValueError):
                render_product('owner/repo', '1.0.56', [dict(bridge, notes=notes)])


    def test_bridge_and_combined_product_follow_actual_scope(self):
        bridge = component('bridge', '0.6.20', 'bridge-v0.6.20', 'b', ['AI-bot-bridge-v0.6.20-macos-arm64.zip'])
        tab = component('tab5', '0.2.321-ui', 'tab5-v0.2.321-ui', 'a', ['AI-bot-tab5-0.2.321-ui-upgrade.zip'])
        single = render_product('owner/repo', '0.6.21', [bridge])
        self.assertNotIn('TAB5', single['body'])
        self.assertNotIn('windows-x64', single['body'])
        combined = render_product('owner/repo', '0.6.22', [bridge, tab])
        self.assertIn('桌面桥接 0.6.20', combined['body'])
        self.assertIn('## TAB5 固件 321\n', combined['body'])
        self.assertEqual(plan_identity([bridge, tab]), plan_identity([tab, bridge]))
        with self.assertRaises(ValueError): render_product('owner/repo', '0.6.22', [bridge, bridge])
        contaminated = dict(bridge)
        contaminated['notes'] = bridge['notes'].replace('## English', '## TAB5 0.2.321-ui\n\n- 未选组件\n\n## English')
        with self.assertRaisesRegex(ValueError, 'standard release template'):
            render_product('owner/repo', '0.6.21', [contaminated])


if __name__ == '__main__': unittest.main()
