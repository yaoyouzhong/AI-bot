#!/usr/bin/env python3
"""Exercise the actual Windows BIN loader/encoder and P4 OTA stream source on Linux.
The host substitutes zlib for the ROM decompressor and no flash/serial I/O occurs.
"""
import argparse,hashlib,json,os,pathlib,subprocess
from xml.sax.saxutils import escape
HERE=pathlib.Path(__file__).resolve().parent
ROOT=HERE.parents[2]
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('image',type=pathlib.Path);p.add_argument('source',type=pathlib.Path);p.add_argument('output',type=pathlib.Path);p.add_argument('--dotnet',required=True);p.add_argument('--idf',type=pathlib.Path,required=True);a=p.parse_args()
    d=a.output.resolve();d.mkdir(exist_ok=False,parents=True);fw=a.source.resolve()/'firmware/main';source=a.source.resolve();image=a.image.resolve()
    win=ROOT/'windows-app/AIBotBridge'
    refs=['Tab5OtaPackage.cs','Tab5InstallPackage.cs','Tab5OtaCompression.cs','Tab5RpcBinary.cs','Tab5TransportBenchmark.cs']
    (d/'Probe.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup>'+
       ''.join(f'<Compile Include="{escape(str(win/n))}" Link="{n}"/>' for n in refs)+'</ItemGroup></Project>\n')
    (d/'Program.cs').write_text('''
using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using AIBotBridge;
var p=Tab5OtaPackage.Load(args[0]);
if(p.Version!="0.2.329-ui"||p.Image.Length!=6794384||!Encoding.ASCII.GetString(p.Image).Contains("AIBOT_INTERNAL_REVISION=R3\\0")||
   !p.Notes.Contains("## ")||!p.Notes.Contains("- ")||7208960-p.Image.Length<65536)
    throw new Exception("wrong R3 OTA identity");
var stream=Tab5OtaCompression.Stream(p.Image);File.WriteAllBytes(args[1],stream);
Console.WriteLine(JsonSerializer.Serialize(new{version=p.Version,bytes=p.Image.Length,sha256=p.Sha256,elfSha256=p.ElfSha256,wireBytes=stream.Length}));
namespace AIBotBridge {
    // Only unused helper definitions needed for compiling the exact source;
    // the actual package parser and compression implementation are not mocked.
    internal static class FirmwareFlasher {internal static bool MatchesHash(string path,string sha)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()==sha;}
    internal static class JsonDefaults {internal static readonly JsonSerializerOptions Options=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase,PropertyNameCaseInsensitive=true,WriteIndented=false};}
}
''')
    wire=d/'candidate.wire'
    result=subprocess.check_output([a.dotnet,'run','--project',str(d/'Probe.csproj'),'-c','Release','-p:NuGetAudit=false','--',str(image),str(wire)],text=True)
    parsed=json.loads(result.strip().splitlines()[-1]);assert parsed['sha256']==hashlib.sha256(image.read_bytes()).hexdigest()
    # The repository's existing production stream test uses a Windows zlib
    # loader. Only the native platform adapter/relative include changes here.
    t=(source/'tests/ui-preview/ota_stream_test.c').read_text().replace('#include "../../firmware/main/ota_stream.h"','#include "ota_stream.h"')
    (d/'ota_stream_test.c').write_text(t)
    (d/'ota_zlib_host.h').write_text('''
#pragma once
#include "miniz.h"
#include <zlib.h>
#define MALLOC_CAP_SPIRAM 1
#define MALLOC_CAP_8BIT 2
static bool fail_workspace;
static void *workspace;
static void *heap_caps_malloc(size_t n,unsigned caps) {
    assert(caps==3);
    if(n!=sizeof(tinfl_decompressor))return malloc(n);
    assert(!workspace);if(fail_workspace)return NULL;
    workspace=malloc(n);return workspace;
}
static void release(void *p){assert(p==workspace);workspace=NULL;free(p);}
tinfl_status tinfl_decompress(tinfl_decompressor *state,const mz_uint8 *input,size_t *length,mz_uint8 *start,mz_uint8 *out,size_t *capacity,const mz_uint32 flags) {
    assert(state&&state==workspace&&start==out&&flags==(TINFL_FLAG_PARSE_ZLIB_HEADER|TINFL_FLAG_USING_NON_WRAPPING_OUTPUT_BUF));
    unsigned long produced=(unsigned long)*capacity,consumed=(unsigned long)*length;
    int result=uncompress2(out,&produced,input,&consumed);*length=consumed;*capacity=produced;
    return result==0?TINFL_STATUS_DONE:TINFL_STATUS_FAILED;
}
#define free release
#include "ota_zlib.h"
#undef free
''')
    idf=a.idf.resolve();cjson=idf/'components/json/cJSON';rom=idf/'components/esp_rom/include'
    exe=d/'ota-stream-test'
    subprocess.run(['cc','-std=c11','-O2','-g','-fsanitize=address,undefined','-fno-pie','-no-pie','-I',str(d),'-I',str(fw),'-I',str(cjson),'-I',str(rom),'-I',str(idf/'components/esp_rom/esp32p4'),str(d/'ota_stream_test.c'),str(cjson/'cJSON.c'),'-lz','-lm','-o',str(exe)],check=True)
    log=subprocess.check_output([str(exe),str(wire),str(image)],text=True);assert 'OTA_STREAM_OK' in log
    record={'windowsProductionLoaderAndEncoder':parsed,'productionStreamHostTest':log.strip(),'romZlibShimOnly':True,'deviceWrites':False}
    (d/'RESULT.json').write_text(json.dumps(record,indent=2)+'\n');print(json.dumps(record,indent=2))
if __name__=='__main__':main()
