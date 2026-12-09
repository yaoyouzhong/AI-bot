#!/usr/bin/env python3
"""Probe the actual release executable in a standard relocated app. Never sign/install."""
import argparse
import json
import plistlib
import shutil
import subprocess
from pathlib import Path

p = argparse.ArgumentParser()
p.add_argument('bin', type=Path)
p.add_argument('output', type=Path)
a = p.parse_args()
repo = Path(__file__).resolve().parents[2]
out = a.output.resolve()
out.mkdir(parents=True, exist_ok=False)
app = out / 'Relocated.app'
contents = app / 'Contents'
(contents / 'MacOS').mkdir(parents=True)
resources = contents / 'Resources'
resources.mkdir()
shutil.copy2(a.bin / 'AIBotBridge', contents / 'MacOS/AIBotBridge')
shutil.copy2(repo / 'mac-app/Info.plist', contents / 'Info.plist')
assert plistlib.loads((contents / 'Info.plist').read_bytes())['CFBundleExecutable'] == 'AIBotBridge'
module = resources / 'AIBotBridge_AIBotBridge.bundle'
shutil.copytree(a.bin / module.name, module)
assert not any(x.is_symlink() for x in app.rglob('*'))
command = [str(contents / 'MacOS/AIBotBridge'), '--self-test-ui-resources', '--require-app-bundle']
results = []
def probe(label, expected):
    result = subprocess.run(command, capture_output=True, text=True, timeout=45)
    results.append(dict(case=label, exitCode=result.returncode, stdout=result.stdout, stderr=result.stderr))
    assert result.returncode == expected, results[-1]
    if expected == 0:
        data = json.loads(result.stdout)
        assert data['result'] == 'DESKTOP_UI_APP_RESOURCES_OK' and data['packagedApp']
    else:
        assert 'Missing or linked app resources' in result.stderr

probe('standard-app', 0)
saved = out / 'outside.bundle'
module.rename(saved)
try:
    probe('missing-does-not-use-build-fallback', 1)
    module.symlink_to(saved, target_is_directory=True)
    try:
        probe('external-alias-rejected', 1)
    finally:
        module.unlink()
finally:
    saved.rename(module)
probe('restored-standard-app', 0)
(out / 'RESOURCE-PROBE.json').write_text(json.dumps(results, indent=2) + '\n')
print('STANDARD_MAC_APP_RESOURCE_PROBE_OK', len(results))
