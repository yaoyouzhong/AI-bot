#!/usr/bin/env python3
"""Freeze the exact tested R3 application and source. No latest/device/release changes."""
import argparse,hashlib,json,re,subprocess,zipfile
from pathlib import Path
H=lambda x:hashlib.sha256(x).hexdigest()
def checked_zip(path,files):
    with zipfile.ZipFile(path,'x',zipfile.ZIP_DEFLATED) as z:
        for name,data in sorted(files.items()):z.writestr(name,data)
    with zipfile.ZipFile(path) as z:
        assert z.testzip() is None and sorted(z.namelist())==sorted(files)
        assert all(z.read(n)==v for n,v in files.items())
    path.with_suffix(path.suffix+'.sha256').write_text(H(path.read_bytes())+'  '+path.name+'\n')
def main():
    p=argparse.ArgumentParser(description=__doc__)
    for n in ('source-tree','build-report','playback-report','ota-report','published-upgrade','output'):p.add_argument('--'+n,type=Path,required=True)
    a=p.parse_args()
    source=a.source_tree.resolve();out=a.output.resolve();build=source/'source/firmware/build-linux'
    assert not subprocess.check_output(['git','status','--porcelain'],text=True).strip(),'commit reviewed generator first'
    commit=subprocess.check_output(['git','rev-parse','HEAD'],text=True).strip()
    base=subprocess.check_output(['git','rev-parse','origin/main'],text=True).strip()
    assert base=='d99fa2a55d8de32e76267b4b87dc5dbfdd2443f0'
    subprocess.run(['git','merge-base','--is-ancestor',base,commit],check=True)
    image=(out/'aibot_tab5.bin').read_bytes();notes_bytes=(out/'aibot_tab5.bin.notes.json').read_bytes()
    sha=H(image);notes=json.loads(notes_bytes);test=json.loads(a.build_report.read_text());play=json.loads(a.playback_report.read_text());ota=json.loads(a.ota_report.read_text())
    assert notes['version']=='0.2.329-ui' and notes['sha256']==sha and re.search(r'^## ',notes['notes'],re.M) and re.search(r'^- ',notes['notes'],re.M)
    assert test['artifacts']['aibot_tab5.bin']==sha==ota['windowsProductionLoaderAndEncoder']['sha256']
    assert test['growthAfterReserveBytes']==349040 and test['rebuildDifferencesOnlyMetadata'] and test['partitionAndSdkconfigEqual']
    assert 'PRODUCTION_NOTICE_PLAYBACK_OK' in play['result'] and 'OTA_STREAM_OK' in ota['productionStreamHostTest']
    assert (build/'aibot_tab5.bin').read_bytes()==image
    files={};inv=(source/'FILES.sha256').read_bytes();assert H(inv)==test['sourceInventorySha256']
    for row in inv.decode().splitlines():
        h,n=row.split(None,1);assert not Path(n).is_absolute() and '..' not in Path(n).parts and n not in files
        v=(source/n).read_bytes();assert H(v)==h,n;files[n]=v
    files['R3-EXPERIMENT-SOURCE-MANIFEST.json']=files['SOURCE-MANIFEST.json']
    manifest={'kind':'local R3 acceptance candidate; NOT device qualified or published','version':'0.2.329-ui','internalRevision':'R3',
              'sourceCommit':commit,'integrationBase':base,'applicationSha256':sha,'applicationElfSha256':H((build/'aibot_tab5.elf').read_bytes()),
              'applicationBytes':len(image),'generationInventorySha256':H(inv),'sdkCommit':'f5c3654a1c2d2a01f7f67def7a0dc48e691f63c0',
              'nimbleCommit':'0225775e49669cd4f070400908f73718bddce83b','rebuildMatchesExperimentExceptImageMetadata':True,'devicePerformanceVerified':False}
    files['SOURCE-MANIFEST.json']=(json.dumps(manifest,indent=2)+'\n').encode()
    files['FILES.sha256']=''.join(H(data)+'  '+name+'\n' for name,data in sorted(files.items())).encode()
    src=out/'AI-bot-tab5-0.2.329-ui-R3-acceptance-source.zip'
    checked_zip(src,files)
    with zipfile.ZipFile(a.published_upgrade) as z:
        published=z.read('aibot_tab5.bin')
        assert H(published)=='b9d581dad83b0313f8074e06bbae97e8890c35a97f1fc342c26c90da72920da1'
        materials={n:z.read(n) for n in z.namelist() if n in ('LICENSE','THIRD_PARTY_NOTICES.md','EDITION.json') or n.startswith('licenses/')}
    materials.update({'aibot_tab5.bin':image,'aibot_tab5.bin.notes.json':notes_bytes,
                      'README.txt':b'LOCAL R3 ACCEPTANCE CANDIDATE ONLY. App-only OTA, not a factory image. Device approval and acceptance required. Not a release.\n'})
    upgrade=out/'AI-bot-tab5-0.2.329-ui-R3-acceptance-upgrade.zip'
    checked_zip(upgrade,materials)
    for n in ['aibot_tab5.elf','aibot_tab5.map']:
        data=(build/n).read_bytes();assert H(data)==test['artifacts'][n];(out/n).write_bytes(data)
    meta={'status':'FROZEN_AWAITING_HARDWARE_ACCEPTANCE','sourceCommit':commit,'integrationBase':base,
          'version':'0.2.329-ui','revision':'R3','appSha256':sha,'elfSha256':ota['windowsProductionLoaderAndEncoder']['elfSha256'],
          'notesSha256':H(notes['notes'].encode()),'sourceInventorySha256':H(inv),'appBytes':len(image),'otaSlotBytes':7208960,
          'otaFreeBytes':414576,'reserveBytes':65536,'growthAfterReserveBytes':349040,'deviceOperationPerformed':False,'deploymentAllowed':False,
          'fallbackR2Sha256':'edb7a34fc6d7a02118c12f17369adbdf36f248212fc518dd0e20728af8365d09',
          'acceptanceRequired':['physical audio real-time/recording-priority/stack','cold start/functional','USB, Wi-Fi and fault OTA/rollback'],
          'artifacts':{n.name:{'bytes':n.stat().st_size,'sha256':H(n.read_bytes())} for n in out.iterdir() if n.is_file()}}
    (out/'CANDIDATE.json').write_text(json.dumps(meta,indent=2)+'\n')
    (out/'SHA256SUMS.txt').write_text(''.join(H(n.read_bytes())+'  '+n.name+'\n' for n in sorted(out.iterdir()) if n.is_file() and n.name!='SHA256SUMS.txt'))
    print('R3_FROZEN',sha,'growth',meta['growthAfterReserveBytes'],'sourceCommit',commit)
if __name__=='__main__':main()
