"""Presentation completeness and reviewed installer/permission behavior contracts."""
import hashlib
import json
from pathlib import Path
import plistlib
import re
import unittest
from generate_desktop_package_ui import ROOT, outputs


def catalog():
    return json.loads((ROOT / 'resources/desktop-package-ui.json').read_text(encoding='utf-8'))


def sections(text):
    result = {}; current = None
    for line in text.splitlines():
        if re.fullmatch(r'\[[A-Za-z]+\]', line):
            current = line[1:-1]; result[current] = []
        elif current:
            result[current].append(line)
    return {key: '\n'.join(value).strip() for key, value in result.items()}


def original_text(text):
    custom = catalog()['installerCustom']
    # Formatting these two UI-only error messages replaces the former literal
    # prefix/code/suffix concatenation; the exit-code checks remain identical.
    for key in ['DesktopFailure', 'WebViewFailure']:
        before, after = custom[key]['zh-CN'].split('%1')
        original = "'" + before + "' + IntToStr(Code) + '" + after + "'"
        text = text.replace("FmtMessage(CustomMessage('" + key + "'), [IntToStr(Code)])", original)
    def restore(match):
        value = custom[match[1]]['zh-CN']
        return "'" + value.replace("'", "''") + "'"
    return re.sub(r"CustomMessage\('([A-Za-z]+)'\)", restore, text)


def placeholders(value):
    return sorted(re.findall(r'%[1-9n%]|\[(?:name(?:/ver)?|gb|mb)\]', value))


class PackageLanguageTests(unittest.TestCase):
    def test_generated_and_placeholders(self):
        c = catalog()
        for path, expected in outputs().items():
            self.assertEqual(path.read_text(encoding='utf-8'), expected, str(path))
        for group in ['installerOverrides', 'installerCustom', 'macUsageDescriptions']:
            for key, value in c[group].items():
                self.assertEqual(set(value), {'zh-CN', 'en'}, key)
                self.assertTrue(all(value.values()), key)
                self.assertEqual(placeholders(value['zh-CN']), placeholders(value['en']), key)
        baseline = json.loads((ROOT / 'scripts/fixtures/desktop-package-ui-baseline.json').read_text())
        for key, value in c['standardChinese'].items():
            self.assertEqual(placeholders(value), baseline['innoStandardPlaceholders'].get(key, []), key)

    def test_ordinary_tray_preflight(self):
        code = (ROOT / 'windows-app/installer/setup.iss').read_text(encoding='utf-8')
        self.assertIn('QueryElevation(-4, 18, Kind, 4, Returned) and (Returned = 4) and (Kind = 2)', code)
        initialize = code.split('function InitializeSetup: Boolean;', 1)[1].split('#include "bridge_shutdown.iss"', 1)[0]
        self.assertIn('if Result and not OrdinaryTrayAvailable then begin', initialize)
        self.assertIn("Result := False;\n    if not WizardSilent then MsgBox(CustomMessage('OrdinaryTrayUnavailable')", initialize.replace('\r', ''))
        self.assertLess(code.index('not OrdinaryTrayAvailable'), code.index('function PrepareToInstall'))
        self.assertNotIn('RunPayloadTransaction(', initialize)

    def test_installer_behavior_matches_reviewed_baseline(self):
        baseline = json.loads((ROOT / 'scripts/fixtures/desktop-package-ui-baseline.json').read_text(encoding='utf-8'))
        setup = (ROOT / 'windows-app/installer/setup.iss').read_text(encoding='utf-8-sig')
        restored = original_text(setup)
        code = restored.split('[Code]\n', 1)[1]
        self.assertEqual(hashlib.sha256(code.encode()).hexdigest(), baseline['installerCodeSHA256'])
        shutdown = original_text((ROOT / 'windows-app/installer/bridge_shutdown.iss').read_text(encoding='utf-8'))
        self.assertEqual(hashlib.sha256(shutdown.encode()).hexdigest(), baseline['shutdownCodeSHA256'])
        current = sections(restored)
        for key, value in baseline['setupSections'].items():
            actual = current[key]
            if key == 'Setup':
                actual = '\n'.join(line for line in actual.splitlines() if not line.startswith(('LanguageDetectionMethod=', 'ShowLanguageDialog=', 'UsePreviousLanguage=', '#include'))).strip()
            actual = actual.replace('{cm:CreateDesktopIcon}', '创建桌面快捷方式').replace('{cm:LaunchTray}', '启动 AI-bot（在右下角托盘运行）')
            self.assertEqual(actual, value.strip(), key)
        self.assertIn('PrivilegesRequired=admin', setup)
        self.assertIn('LanguageDetectionMethod=none', setup)
        self.assertIn('ShowLanguageDialog=yes', setup)
        self.assertIn('UsePreviousLanguage=yes', setup)
        self.assertNotRegex(setup.split('[Code]', 1)[1], '[\u3400-\u9fff]')
        language_file = (ROOT / 'windows-app/installer/language_selection.iss').read_text()
        self.assertLess(language_file.index('Name: "zhcn"'), language_file.index('Name: "en"'))

    def test_windows_first_install_unlock_outcomes(self):
        setup = (ROOT / 'windows-app/installer/setup.iss').read_text(encoding='utf-8-sig')
        program = (ROOT / 'windows-app/AIBotBridge/Program.cs').read_text()
        child = program.split('"--complete-unlock-setup"', 1)[1].split('return;', 1)[0]
        self.assertIn('Environment.ExitCode=InstallerUnlock.Run();', child)
        self.assertNotIn('MessageBox', child)
        self.assertIn('PreserveUnlockSettings := BridgeStoppedForInstall or BridgeUpdateRequested or ExistingBridgeInstallation;', setup)
        first = setup.split('if PreserveUnlockSettings then', 1)[1].split("Args := '--complete-installer register'", 1)[0]
        self.assertIn('ExecAsOriginalUser', first.split('else begin', 1)[1])
        self.assertNotIn('MsgBox', first)
        self.assertIn('INSTALLER_UNLOCK result=', first)
        self.assertIn('UnlockSetupDeferred := Started and ((Code = 4101) or (Code = 4102));', first)
        self.assertIn('UnlockSetupIncomplete := (not Started) or ((Code <> 0) and not UnlockSetupDeferred);', first)
        self.assertIn('InstallationCompleted and UnlockSetupDeferred', setup)
        self.assertIn("CustomMessage('UnlockDeferredBody')", setup)
        self.assertIn("CustomMessage('UnlockIncompleteBody')", setup)
        completion = setup.split("Args := '--complete-installer register'", 1)[1]
        failed, success = completion.split('InstallationCompleted := True;', 1)
        self.assertIn('if not Started or (Code <> 0) then begin', failed)
        self.assertIn('RollbackPayload;', failed)
        self.assertIn('if UnlockSetupIncomplete then InstallationExitCode := 1 else InstallationExitCode := 0;', success)
        self.assertIn('if (Result = 0) and InstallationCompleted and RuntimeRestartRequired then Result := 3010;', success)

    def test_mac_purposes_only_and_root_resources(self):
        c = catalog(); info = plistlib.loads((ROOT / 'mac-app/Info.plist').read_bytes())
        baseline = json.loads((ROOT / 'scripts/fixtures/desktop-package-ui-baseline.json').read_text())
        self.assertEqual(sorted(c['macUsageDescriptions']), baseline['macUsageDescriptionKeys'])
        non_localized = {key: value for key, value in info.items() if not key.endswith('UsageDescription') and key not in ['CFBundleDevelopmentRegion', 'CFBundleLocalizations']}
        protected = dict(baseline['macInfoNonLocalized'])
        # The existing component-version checks own release version consistency;
        # a future version-only release must not require changing UI text fixtures.
        from check_version import check_retained_mac
        from component_versions import components
        version = (ROOT / 'VERSION').read_text().strip()
        check_retained_mac(ROOT, version, info['CFBundleShortVersionString'])
        retained = components(ROOT)['bridge'].get('retainedMac')
        protected['CFBundleShortVersionString'] = retained['version'] if retained else version
        self.assertEqual(non_localized, protected)
        self.assertEqual(info['CFBundleDevelopmentRegion'], 'zh-Hans')
        self.assertEqual(info['CFBundleLocalizations'], ['zh-Hans', 'en'])
        self.assertEqual({key for key in info if key.endswith('UsageDescription')}, set(c['macUsageDescriptions']))
        for key, value in c['macUsageDescriptions'].items():
            self.assertEqual(info[key], value['zh-CN'])
        build = (ROOT / 'scripts/build_macos_app.sh').read_text()
        self.assertIn('stage_macos_bundle_localizations.py', build)
        self.assertLess(build.index('stage_macos_bundle_localizations.py'), build.index('codesign --force'))
        original_build = '\n'.join(line for line in build.splitlines() if 'stage_macos_bundle_localizations.py' not in line and not line.startswith('# System permission purposes belong')) + '\n'
        self.assertEqual(hashlib.sha256(original_build.encode()).hexdigest(), baseline['macBuildScriptSHA256'])


if __name__ == '__main__':
    unittest.main()
