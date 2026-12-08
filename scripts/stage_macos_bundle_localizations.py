"""Stage only app-owned InfoPlist.strings before the existing signing step."""
import argparse
import hashlib
import json
from pathlib import Path
import plistlib
import shutil

ROOT = Path(__file__).resolve().parents[1]


def stage(app: Path):
    app = app.resolve()
    contents = app / 'Contents'
    info = plistlib.loads((contents / 'Info.plist').read_bytes())
    expected = plistlib.loads((ROOT / 'mac-app/Info.plist').read_bytes())
    if info != expected:
        raise ValueError('App Info.plist differs from the checked source')
    result = {}
    for locale in ('zh-Hans', 'en'):
        source = ROOT / f'mac-app/BundleResources/{locale}.lproj/InfoPlist.strings'
        if source.is_symlink() or not source.is_file():
            raise ValueError('Missing or linked permission-purpose resource')
        destination = contents / f'Resources/{locale}.lproj/InfoPlist.strings'
        if destination.exists() or destination.is_symlink():
            raise ValueError('Use a fresh app resource destination')
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, destination)
        digest = hashlib.sha256(destination.read_bytes()).hexdigest()
        if digest != hashlib.sha256(source.read_bytes()).hexdigest():
            raise ValueError('App permission-purpose staging mismatch')
        result[locale] = digest
    return result


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('app', type=Path)
    args = parser.parse_args()
    print(json.dumps({'result': 'MAC_PERMISSION_PURPOSE_STAGE_OK', 'sha256': stage(args.app), 'signed': False}))
