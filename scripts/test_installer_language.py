"""Compile bilingual setup and native resource previews; never install or uninstall."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import urllib.request
import uuid
import zipfile
from test_desktop_package_ui import ROOT, catalog, placeholders, sections

TOOL_URL='https://api.nuget.org/v3-flatcontainer/tools.innosetup/6.4.3/tools.innosetup.6.4.3.nupkg'
TOOL_SHA='9d67a2b1155ca5bc825475ceb907aa357c5feb42e474cfd5347eddeef5ad92a5'
PAYLOAD=b'AI-bot read-only compiler fixture; NOT AN EXECUTABLE\n'


def verify_shown_frames(output, data, images):
    # Check the actual converted client captures, not just pre-Show controls.
    before = int(data['geometry.heightBefore'])
    trim = int(data['geometry.expectedTrim'])
    task = int(data['geometry.taskHeight'])
    if trim <= 0 or trim >= before or not images or task != before - trim:
        raise AssertionError('Invalid compact target')
    def rect(key):
        x, y, right, bottom = map(int, data[key].split(','))
        if right <= x or bottom <= y:
            raise AssertionError('Invalid rectangle: ' + key)
        return x, y, right, bottom
    outer = rect('outer.welcome')
    track = rect('track.Installing')
    if not (outer[0] <= track[0] < track[2] <= outer[2] and outer[1] <= track[1] < track[3] <= outer[3]):
        raise AssertionError('Track outside installer')
    width = int(data['geometry.clientWidth'])
    for name in images:
        page = name.split('-', 1)[1][:-4]
        shown = int(data['geometry.shown.' + page])
        if rect('outer.' + page) != outer:
            raise AssertionError('Window moved: ' + page)
        if page.startswith(('prepare-', 'status-')) and page != 'prepare-failed':
            key = page.split('-', 1)[1]
            if rect('track.' + key) != track:
                raise AssertionError('Progress track moved: ' + page)
            sample = data['sample.' + key]
            if sample != ('0/100' if page.startswith('prepare-') else '863/1370'):
                raise AssertionError('Unexpected measured progress: ' + page)
        with (output / name).open('rb') as image:
            header = image.read(24)
        if (len(header) != 24 or header[:8] != b'\x89PNG\r\n\x1a\n' or header[12:16] != b'IHDR'
                or int.from_bytes(header[16:20], 'big') != width
                or int.from_bytes(header[20:24], 'big') != shown or shown != before - trim):
            raise AssertionError(f'Unexpected post-Show height for {name}')
    return {'before': before, 'shown': before - trim, 'reduction': trim, 'task': task,
            'outer': outer, 'track': track, 'dpi': int(data['geometry.dpi']),
            'scaleY100': int(data['geometry.scaleY100'])}


def read_isl(path):
    return {name:dict(line.split('=',1) for line in body.splitlines() if '=' in line and not line.startswith(';')) for name,body in sections(path.read_text(encoding='utf-8-sig')).items()}


def compile_script(compiler, command):
    if Path(command[-1]).name == 'setup.iss':
        from build_installer_checks import build
        folder = Path(next(s.split('=',1)[1] for s in command if s.startswith('/DOutputDirPath=')))
        command = build(folder.parent / ('checks-' + uuid.uuid4().hex)) + command
    result=subprocess.run([str(compiler),'/Q']+command,text=True,capture_output=True,timeout=120)
    if result.returncode:raise RuntimeError(result.stdout+'\n'+result.stderr)
    if re.search(r'(?im)^warning:',result.stdout+'\n'+result.stderr):raise RuntimeError('Compiler warning: '+result.stdout+result.stderr)


def run(output: Path, compiler=None):
    output.mkdir(parents=True,exist_ok=True)
    c=catalog()
    with tempfile.TemporaryDirectory(prefix='aibot-installer-ui-') as temp:
        work=Path(temp)
        if compiler is None:
            package=work/'inno.nupkg';package.write_bytes(urllib.request.urlopen(TOOL_URL,timeout=60).read())
            assert hashlib.sha256(package.read_bytes()).hexdigest()==TOOL_SHA
            with zipfile.ZipFile(package) as z:
                assert all(not Path(n).is_absolute() and '..' not in Path(n).parts for n in z.namelist());z.extractall(work/'compiler')
            compiler=next((work/'compiler').rglob('ISCC.exe'))
        defaults=read_isl(compiler.parent/'Default.isl')
        assert set(defaults['Messages'])==set(c['standardChinese'])
        assert set(defaults['CustomMessages'])==set(c['standardCustomChinese'])
        for key,value in defaults['Messages'].items():assert placeholders(value)==placeholders(c['standardChinese'][key]),key
        for key,value in defaults['CustomMessages'].items():assert placeholders(value)==placeholders(c['standardCustomChinese'][key]),key
        stage=work/'stage';deps=work/'deps';stage.mkdir();deps.mkdir()
        (stage/'LICENSE').write_text('Compiler fixture only; never installed.\n')
        (stage/'FILES.sha256').write_text(hashlib.sha256(PAYLOAD).hexdigest()+'  AIBotBridge.exe\n');(stage/'AIBotBridge.exe').write_bytes(PAYLOAD);(deps/'webview2-bootstrapper.exe').write_bytes(PAYLOAD)
        full_out=work/'production-compiled';full_out.mkdir()
        compile_script(compiler,['/DAppVersion=0.0.0',f'/DStageDir={stage}',f'/DDependencyDir={deps}',f'/DOutputDirPath={full_out}',
          '/DDesktopUrl=https://example.invalid/runtime',f'/DDesktopSha256={hashlib.sha256(PAYLOAD).hexdigest()}',str(ROOT/'windows-app/installer/setup.iss')])
        setup=full_out/'AI-bot-bridge-v0.0.0-windows-x64-setup.exe'
        for lang in ['zhcn','en']:
            report=work/f'{lang}-selftest.txt'
            subprocess.run([str(setup),'/CURRENTUSER',f'/LANG={lang}',f'/SELFTEST={report}','/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART'],timeout=30)
            assert report.read_text(encoding='utf-8-sig')=='INSTALLER_SELFTEST_OK'
            report=work/f'{lang}-check.txt'
            subprocess.run([str(setup),'/CURRENTUSER',f'/LANG={lang}',f'/CHECKONLY={report}','/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART'],timeout=30)
            status=report.read_text(encoding='utf-8-sig');assert 'desktopInstalled=' in status
            assert ('.NET 8 Desktop Runtime:' in status) if lang=='en' else ('.NET 8 桌面运行时：' in status)
        template=(ROOT/'tools/installer-ui/resource-preview.iss').read_text(encoding='utf-8')
        production=(ROOT/'windows-app/installer/setup.iss').read_text(encoding='utf-8-sig')
        frame=production[production.index('{ Compact frame shared'):production.index('procedure InitializeWizard;')]
        template=template.replace(';@@FRAME@@',frame)
        start=production.index('{ Shared by the production wizard')
        end=production.index('function BridgeUpdateRequested:',start)
        # Preview drives the real page transition logic explicitly, never as a live event.
        preview=production[start:end].replace('procedure CurPageChanged(', 'procedure PreviewPageChanged(')
        template=template.replace(';@@PREPARATION@@',preview)
        # Only compile the polling loop. Identity, mutex, event and clock are local stand-ins.
        shutdown=(ROOT/'windows-app/installer/bridge_shutdown.iss').read_text(encoding='utf-8')
        loop=shutdown[shutdown.index('function RequestBridgeShutdown:'):]
        assert loop.count('Sleep(100);') == 1 and 'external ' not in loop
        template=template.replace(';@@WAIT@@',loop.replace('Sleep(100);','AdvanceClock(100);'))
        assert not set(sections(template)) & {'Files','Run','UninstallRun','Registry','Icons','InstallDelete'}
        assert 'PrivilegesRequired=lowest' in template and 'Uninstallable=no' in template and 'CreateAppDir=no' in template
        dumps=[f"RecordValue('standard.{key}', SetupMessage(msg{key}));" for key in c['standardChinese']]
        custom_keys=set(c['installerCustom'])|set(defaults['CustomMessages'])
        dumps += [f"RecordValue('custom.{key}', CustomMessage('{key}'));" for key in sorted(custom_keys)]
        probe=work/'resource-preview.iss';probe.write_text(template.replace(';@@DUMP@@','\n'.join(dumps)),encoding='utf-8-sig')
        compile_script(compiler,[f'/DProjectRoot={ROOT}',f'/DProbeOutput={work}',f'/DProbeId={uuid.uuid4()}',str(probe)])
        receipts=[]
        for lang,locale in [('zhcn','zh-CN'),('en','en')]:
            subprocess.run([str(work/'installer-resource-preview.exe'),f'/LANG={lang}',f'/OUTPUT={output}','/NORESTART','/SP-'],timeout=45)
            subprocess.run(['powershell','-NoProfile','-File',str(ROOT/'scripts/convert_native_preview_bitmaps.ps1'),'-Directory',str(output)],check=True,timeout=30)
            data={key:json.loads('"'+value+'"') for key,value in (line.split('=',1) for line in (output/f'{lang}-compiled-resources.txt').read_text(encoding='utf-8-sig').splitlines())}
            assert data['result']=='INSTALLER_LANGUAGE_PREVIEW_OK' and data['language']==lang,{k:v for k,v in data.items() if k.startswith(('failure.','geometry.','result'))}
            expected_standard=dict(c['standardChinese']) if locale=='zh-CN' else dict(defaults['Messages'])
            expected_standard.update({k:v[locale] for k,v in c['installerOverrides'].items()})
            expected_custom=dict(c['standardCustomChinese']) if locale=='zh-CN' else dict(defaults['CustomMessages'])
            expected_custom.update({k:v[locale] for k,v in c['installerCustom'].items()})
            for prefix,values in [('standard',expected_standard),('custom',expected_custom)]:
                for key,value in values.items():
                    actual=data[prefix+'.'+key]
                    # Pinned Setup.MainFunc.SetActiveLanguage removes these
                    # legacy arrow markers from the two navigation messages.
                    if prefix=='standard' and key=='ButtonBack':value=value.replace('< ','')
                    if prefix=='standard' and key=='ButtonNext':value=value.replace(' >','')
                    # The compiler expands message line breaks; macro arguments stay opaque.
                    assert actual==value.replace('%n','\r\n'),(lang,key,actual,value)
            assert data['standard.SelectLanguageLabel'] == ('请选择安装语言' if lang=='zhcn' else defaults['Messages']['SelectLanguageLabel'])
            assert data['standard.SelectLanguageTitle'] == ('选择安装语言 / Setup Language' if lang=='zhcn' else defaults['Messages']['SelectLanguageTitle'])
            assert data['custom.WaitingForBridge'] == ('正在关闭旧版本' if lang=='zhcn' else 'Closing the previous version')
            pages = {'prepare-WaitingForBridge', 'prepare-AfterWait', 'welcome', 'dependencies', 'finished', 'restart-required', 'install-failed',
                     'unlock-incomplete', 'status-ConfiguringUnlock', 'status-Installing',
                     'status-StartingBridge', 'status-RegisteringBridge', 'status-RestoringSetup',
                     'status-FinishingSetup', 'prepare-CheckingDirectory', 'prepare-CheckingRuntimes',
                     'prepare-InstallingDesktop', 'prepare-CheckingBridge', 'prepare-PreparingRecovery',
                     'prepare-InstallingWebView', 'prepare-failed', 'failure', 'uninstall-resources'}
            images = {p.name for p in output.glob(lang+'-*.png') if p.is_file()}
            assert images == {f'{lang}-{page}.png' for page in pages}
            dimensions = verify_shown_frames(output, data, images)
            receipts.append({'language':lang,'clientHeight':dimensions,'standardMessages':len(expected_standard),'customMessages':len(expected_custom),'nativeRenders':len(images),'compiledValuesMatch':True,'productionReadOnlyTests':True})
        report={'result':'INSTALLER_LANGUAGE_NATIVE_OK','languages':receipts,'compiler':'6.4.3','compilerPackageSHA256':TOOL_SHA,'productionSetupCompiled':True,'installed':False,'uninstalled':False,'signed':False,'productionExecutions':'SELFTEST/CHECKONLY only; both return before wizard','preview':'Separate action-free lowest-privilege VCL resource fixture; aborted in InitializeWizard'}
        (output/'installer-language-receipt.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8');print(json.dumps(report))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--output',type=Path,required=True);parser.add_argument('--compiler',type=Path)
    args=parser.parse_args();run(args.output.resolve(),args.compiler.resolve() if args.compiler else None)
