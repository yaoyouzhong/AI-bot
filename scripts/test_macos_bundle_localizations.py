"""Verify native Bundle purpose lookup without app startup, signing or permissions."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from stage_macos_bundle_localizations import ROOT, stage


def run(output: Path):
    output.mkdir(parents=True, exist_ok=True)
    c = json.loads((ROOT / 'resources/desktop-package-ui.json').read_text(encoding='utf-8'))
    tables = {locale: {key: values[locale] for key, values in c['macUsageDescriptions'].items()} for locale in ['zh-CN', 'en']}
    with tempfile.TemporaryDirectory(prefix='aibot-purpose-resource-') as temp:
        work = Path(temp);app=work/'ResourceOnly.app';(app/'Contents').mkdir(parents=True)
        shutil.copyfile(ROOT/'mac-app/Info.plist',app/'Contents/Info.plist')
        hashes=stage(app)
        expected=work/'expected.json';expected.write_text(json.dumps(tables,ensure_ascii=False),encoding='utf-8')
        probe=work/'purpose-resource-probe'
        subprocess.run(['swiftc',str(ROOT/'scripts/test_macos_bundle_localizations.swift'),'-o',str(probe)],check=True,timeout=120)
        receipts=[]
        for locale, apple in [('zh-CN','zh-Hans'),('en','en')]:
            for path in (app/'Contents/Resources').glob('*.lproj/InfoPlist.strings'):
                subprocess.run(['plutil','-lint',str(path)],check=True,timeout=15)
            # These are process arguments, never a persistent language preference.
            result=subprocess.run([str(probe),str(app),str(expected),locale,str(output),'-AppleLanguages',f'({apple})'],capture_output=True,text=True,timeout=120)
            if result.returncode:
                raise RuntimeError(result.stdout+'\n'+result.stderr)
            print(result.stdout.strip());receipts.append(json.loads(result.stdout.strip().splitlines()[-1]))
        assert len(list((app/'Contents/Resources').glob('*.lproj/InfoPlist.strings')))==2
        assert not (app/'Contents/MacOS').exists(),'Resource probe must not contain an executable'
        (output/'mac-purpose-receipt.json').write_text(json.dumps({'sourceResourcesSHA256':hashes,'lookups':receipts,'noExecutable':True,'signed':False,'installed':False},ensure_ascii=False,indent=2)+'\n',encoding='utf-8')


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--output',type=Path,required=True)
    run(parser.parse_args().output.resolve())
