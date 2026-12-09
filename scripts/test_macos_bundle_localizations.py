"""Verify native Bundle purpose lookup without app startup, signing or permissions."""
import argparse
import json
from pathlib import Path
import plistlib
import shutil
import subprocess
import tempfile
import uuid
from stage_macos_bundle_localizations import ROOT, stage


def run(output: Path, diagnose_original_host=False):
    output.mkdir(parents=True, exist_ok=True)
    if any(output.iterdir()):
        raise ValueError('Use a new empty output directory for native lookup evidence')
    c = json.loads((ROOT / 'resources/desktop-package-ui.json').read_text(encoding='utf-8'))
    tables = {locale: {key: values[locale] for key, values in c['macUsageDescriptions'].items()} for locale in ['zh-CN', 'en']}
    with tempfile.TemporaryDirectory(prefix='aibot-purpose-resource-') as temp:
        work = Path(temp);app=work/'ResourceOnly.app';(app/'Contents').mkdir(parents=True)
        shutil.copyfile(ROOT/'mac-app/Info.plist',app/'Contents/Info.plist')
        hashes=stage(app)
        expected=work/'expected.json';expected.write_text(json.dumps(tables,ensure_ascii=False),encoding='utf-8')
        source=ROOT/'scripts/test_macos_bundle_localizations.swift'
        # A bare Foundation executable can constrain a foreign bundle to its
        # main bundle's default language. This metadata belongs to the test
        # host only; the staged product app/resources remain unmodified.
        host_info=work/'probe-host.plist'
        host_info.write_bytes(plistlib.dumps({
            'CFBundleIdentifier':'io.github.yaoyouzhong.aibot.purpose-probe.'+uuid.uuid4().hex,
            'CFBundleDevelopmentRegion':'zh-Hans',
            'CFBundleLocalizations':['zh-Hans','en'],
            'CFBundleAllowMixedLocalizations':True,
        }))
        probe=work/'purpose-resource-probe'
        subprocess.run(['swiftc',str(source),'-Xlinker','-sectcreate','-Xlinker','__TEXT',
                        '-Xlinker','__info_plist','-Xlinker',str(host_info),'-o',str(probe)],check=True,timeout=120)
        baseline=None
        if diagnose_original_host:
            baseline=work/'original-bare-probe'
            subprocess.run(['swiftc',str(source),'-o',str(baseline)],check=True,timeout=120)
        for path in (app/'Contents/Resources').glob('*.lproj/InfoPlist.strings'):
            subprocess.run(['plutil','-lint',str(path)],check=True,timeout=15)
        receipts=[]
        failures=[]
        for locale, apple in [('zh-CN','zh-Hans'),('en','en')]:
            # These are process arguments, never a persistent language preference.
            if baseline:
                result=subprocess.run([str(baseline),str(app),str(expected),locale,str(output),
                                       'original-host','-AppleLanguages',f'({apple})'],capture_output=True,text=True,timeout=120)
                (output/f'{locale}-original-host.log').write_text(result.stdout+'\n'+result.stderr,encoding='utf-8')
                print(f'Original-host diagnostic {locale}: exit {result.returncode}; not acceptance evidence')
                if not (output/f'{locale}-original-host-lookup.json').is_file():
                    failures.append(f'{locale}: original-host actual-value diagnostics missing')
            result=subprocess.run([str(probe),str(app),str(expected),locale,str(output),
                                   'localized-host','-AppleLanguages',f'({apple})'],capture_output=True,text=True,timeout=120)
            (output/f'{locale}-localized-host.log').write_text(result.stdout+'\n'+result.stderr,encoding='utf-8')
            if result.returncode:
                failures.append(f'{locale}: '+result.stdout+'\n'+result.stderr)
                continue
            print(result.stdout.strip());receipts.append(json.loads(result.stdout.strip().splitlines()[-1]))
        assert len(list((app/'Contents/Resources').glob('*.lproj/InfoPlist.strings')))==2
        assert not (app/'Contents/MacOS').exists(),'Resource probe must not contain an executable'
        if failures:
            raise RuntimeError('\n'.join(failures))
        assert len(receipts)==2 and all(item['result']=='MAC_PERMISSION_PURPOSE_LOOKUP_OK' and
            item['keys']==7 and item['matchedBothAPIs']==7 and item['rendered'] for item in receipts)
        assert all((output/f'{locale}-permission-purposes.png').is_file() for locale in tables)
        (output/'mac-purpose-receipt.json').write_text(json.dumps({'sourceResourcesSHA256':hashes,'lookups':receipts,'noExecutable':True,'signed':False,'installed':False},ensure_ascii=False,indent=2)+'\n',encoding='utf-8')


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--diagnose-original-host',action='store_true',help='Also record the original bare CLI host; never counts as acceptance')
    args=parser.parse_args();run(args.output.resolve(),args.diagnose_original_host)
