#!/usr/bin/env python3
"""Run exact production R2/R3 playback functions against differential host mocks.

CI uses the checked-in 327 archive: its full voice_remote.c, agenda header,
and three PCM assets are byte-identical to verified published 328/R2 inputs.
The candidate run can instead use the two actual generated source inventories.
"""
import argparse, hashlib, importlib.util, json, pathlib, subprocess, tempfile, zipfile
HERE=pathlib.Path(__file__).resolve().parent
ROOT=HERE.parents[2]
PREFIX='source/firmware/main/'
H=lambda b:hashlib.sha256(b).hexdigest()
def load_module(name,path):
    spec=importlib.util.spec_from_file_location(name,path)
    mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod);return mod
prep=load_module('prep',HERE/'prepare-notice-experiment.py')
codec=load_module('codec',HERE/'notice-delta.py')
def function(source,signature):
    text=source.decode().replace('\r\n','\n')
    if text.count(signature)!=1:raise ValueError('unexpected source function '+signature)
    start=text.index(signature);end=text.index('\n}',start)+2
    return text[start:end]+'\n'
def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--r2',type=pathlib.Path);p.add_argument('--r3',type=pathlib.Path);p.add_argument('--output',type=pathlib.Path)
    a=p.parse_args()
    if bool(a.r2)!=bool(a.r3):raise ValueError('provide both actual source directories, or use checked-in CI inputs')
    if a.r2:
        before=lambda n:(a.r2/PREFIX/n).read_bytes()
        after=lambda n:(a.r3/PREFIX/n).read_bytes()
        identity='actual R2 and R3 production inventories'
    else:
        z=zipfile.ZipFile(ROOT/'docs/development/tab5-327-source/AI-bot-tab5-0.2.327-ui-source.zip')
        before=lambda n:z.read(PREFIX+n)
        identity='checked-in 327 archive byte-identical to R2 audio source and assets'
    raw={name:before('assets/'+name+'.pcm') for name in prep.NAMES}
    original=before('voice_remote.c');agenda=before('agenda_chime.h')
    assert H(agenda)=='fcbaac48a0854a3e5a66093b07bfeb7f4a0e034fb3e4ed47e0c1261cb311f094'
    generated=prep.transform_voice(original,raw)
    delta={k:codec.pack(v) for k,v in raw.items()}
    decoder=(HERE/'notice-delta.h').read_bytes()
    if a.r3:
        assert after('voice_remote.c')==generated and after('notice_delta.h')==decoder and after('agenda_chime.h')==agenda
        for name,value in delta.items():assert after('assets/'+name+'.delta')==value and after('assets/'+name+'.pcm')==raw[name]
    for signature in ['static void run_task(', 'static bool ready_speaker_open(', 'static void ready_chime(']:
        assert function(original,signature)==function(generated,signature)
    def run(directory):
        d=pathlib.Path(directory);d.mkdir(exist_ok=True,parents=True)
        for name,source in [('r2',original),('r3',generated)]:
            reply=function(source,'static void reply_chime(')
            (d/f'reply-{name}.inc').write_text(reply.replace('static void reply_chime(','static void reply_chime_'+name+'(',1))
        (d/'worker.inc').write_text(function(original,'static void run_task('))
        (d/'ready.inc').write_text(function(original,'static bool ready_speaker_open(')+function(original,'static void ready_chime('))
        (d/'agenda_chime.h').write_bytes(agenda);(d/'notice_delta.h').write_bytes(decoder)
        for name in prep.NAMES:
            (d/(name+'.pcm')).write_bytes(raw[name]);(d/(name+'.delta')).write_bytes(delta[name])
        exe=d/'probe'
        subprocess.run(['cc','-std=c11','-O2','-g','-Wall','-Wextra','-Werror','-fsanitize=address,undefined','-fno-pie','-no-pie',
                        '-I',str(d),str(HERE/'notice-playback-probe.c'),'-lm','-o',str(exe)],check=True)
        result=subprocess.check_output([str(exe),*(str(d/(name+'.pcm')) for name in prep.NAMES),*(str(d/(name+'.delta')) for name in prep.NAMES)],text=True)
        assert 'PRODUCTION_NOTICE_PLAYBACK_OK' in result
        record={'sourceIdentity':identity,'originalVoiceSha256':H(original),'candidateVoiceSha256':H(generated),
                'decoderSha256':H(decoder),'assets':{k:{'originalBytes':len(v),'originalSha256':H(v),'deltaBytes':len(delta[k]),'deltaSha256':H(delta[k])} for k,v in raw.items()},
                'workerAndRecordingReadyFunctionsUnchanged':True,'result':result.strip(),'hardwareMeasured':False}
        (d/'RESULT.json').write_text(json.dumps(record,indent=2)+'\n');print(result,end='')
    if a.output:run(a.output.resolve())
    else:
        with tempfile.TemporaryDirectory() as directory:run(directory)
if __name__=='__main__':main()
