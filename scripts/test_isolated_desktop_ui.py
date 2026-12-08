"""Native cross-process UI host check; no normal resident services are constructed."""
import argparse
import json
from pathlib import Path
import subprocess
import shutil
import sys
import tempfile
import uuid


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('binary', type=Path)
    args = parser.parse_args()
    binary = args.binary.resolve()
    profile = 'ci-' + uuid.uuid4().hex
    expected = [('en', 'en'), ('read', 'en'), ('zh-CN', 'zh-CN'), ('read', 'zh-CN')]
    flag = '--isolated-desktop-ui-lifecycle-probe' if sys.platform == 'darwin' else '--isolated-desktop-ui-probe'
    try:
        invalid = subprocess.run([str(binary), '--isolated-desktop-ui-probe', '../not-a-profile', 'read'],
                                 text=True, capture_output=True, timeout=45)
        assert invalid.returncode != 0 and 'DESKTOP_UI_ISOLATED_HOST_OK' not in invalid.stdout
        for operation, language in expected:
            run = subprocess.run([str(binary), flag, profile, operation],
                                 text=True, capture_output=True, timeout=45)
            if run.returncode:
                raise RuntimeError(f'Isolated UI probe {operation} failed: {run.stdout}\n{run.stderr}')
            rows = [json.loads(line) for line in run.stdout.splitlines() if line.startswith('{')]
            row = next((r for r in rows if r.get('result') == 'DESKTOP_UI_ISOLATED_HOST_OK'), None)
            assert row and row['language'] == language, (operation, row)
            assert not row['servicesStarted'] and not row['credentialAccess'] and not row['normalResidentAcceptance']
            if sys.platform == 'darwin':
                assert 'DESKTOP_UI_ISOLATED_EXIT_OK appkit_command_q application_will_terminate no_signal' in run.stdout
    finally:
        # Only this invocation's generated profile, after all child processes exit.
        shutil.rmtree(Path(tempfile.gettempdir()) / 'AI-bot-desktop-ui' / profile, ignore_errors=True)
        if sys.platform == 'darwin':
            subprocess.run(['/usr/bin/defaults', 'delete', 'AI-bot-isolated-ui.' + profile],
                           text=True, capture_output=True, timeout=10)
    print('DESKTOP_UI_ISOLATED_RESTART_OK actual_center_selector menu separate_processes en_zh isolated_only not_normal_resident')


if __name__ == '__main__':
    main()
