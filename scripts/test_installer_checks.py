"""Offline checks for the exact embedded transaction and its source bindings."""
import base64
import unittest

from build_installer_checks import SRC, digest, embed


class InstallerChecks(unittest.TestCase):
    def test_compilation_replaces_only_interop(self):
        source = (SRC / 'payload_transaction.ps1').read_text(encoding='utf-8-sig')
        blob = b'synthetic binary'
        result = embed(source, blob)
        boundary = 'function Initialize-PayloadLockInspection {'
        self.assertEqual(source.split(boundary)[0], result.split(boundary)[0])
        boundary = 'function Wait-PayloadRelease'
        self.assertEqual(source.split(boundary)[1], result.split(boundary)[1])
        self.assertNotIn('Add-Type', result)
        self.assertIn(base64.b64encode(blob).decode(), result)
        self.assertIn(digest(blob), result)
        self.assertLess(result.index('ComputeHash($bytes)'), result.index('::Load($bytes)'))
        self.assertNotIn('LoadFrom(', result)

    def test_overlay_skips_only_the_information_page(self):
        setup = (SRC / 'setup.iss').read_text(encoding='utf-8-sig')
        route = setup.split('function CanSkipRuntimeNotice', 1)[1].split('{ Compact frame shared', 1)[0]
        self.assertIn('Result := SameDirectory and DesktopReady and WebReady;', route)
        self.assertIn("RegQueryStringValue(HKLM64, UninstallKey, 'InstallLocation'", route)
        self.assertIn("CompareText(RemoveBackslashUnlessRoot(Location)", route)
        self.assertIn("FileExists(ExpandConstant('{commonpf64}\\AI-bot\\AIBotBridge.exe'))", route)
        self.assertIn('if PageID <> DependencyPage.ID then Exit;', route)
        self.assertIn('RuntimeNoticeSkipped := Result and not WizardSilent;', route)
        self.assertEqual(setup.count('function ShouldSkipPage('), 1)
        for line in ('DesktopReady := DesktopInstalled;', 'WebReady := WebViewInstalled;'):
            self.assertEqual(route.count(line), 1)
        run = setup.split('function RunPreparation(', 1)[1].split('function PrepareToInstall', 1)[0]
        for name, action in [('DesktopInstalled', 'Result := DownloadDesktop;'),
                             ('WebViewInstalled', "ExtractTemporaryFile('webview2-bootstrapper.exe')")]:
            before = run.split('if not ' + name + ' then begin', 1)[1].split(action, 1)[0]
            self.assertIn("if RuntimeNoticeSkipped then begin Result := CustomMessage('RuntimeChanged'); Exit; end;", before)
            self.assertIn(name, run.split(action, 1)[1])
        self.assertLess(run.index('Result := PrepareBridgeUpgrade;'), run.index("RunPayloadTransaction('Begin')"))
        self.assertIn('if not Started or (Code <> 0)', run)

    def test_setup_waits_for_verified_inputs(self):
        setup = (SRC / 'setup.iss').read_text(encoding='utf-8-sig')
        self.assertIn('not IsAdminInstallMode', setup)
        self.assertIn('GetSHA256OfFile(Path), Expected', setup)
        for filename, key in [('payload_transaction', 'TransactionHash'), ('prepare_machine_directory', 'DirectoryHash')]:
            body = setup.split("Script := PinScript('" + filename + ".ps1', '{#" + key + "}');")[1].split('Script.Free;')[0]
            self.assertLess(body.index('if Script = nil'), body.index('ExecAndLogOutput'))
            self.assertIn('ewWaitUntilTerminated', body)
            self.assertIn('Code', body)
        self.assertIn("if not Started or (Code <> 0) then begin", body)
        self.assertIn("LogDirectoryTime('returned')", body)


if __name__ == '__main__':
    unittest.main()
