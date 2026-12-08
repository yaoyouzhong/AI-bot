#!/usr/bin/env python3
"""Exercise the existing Windows pong parser on Linux without a device or WinForms.

Usage: python check-legacy-pong.py /path/to/dotnet /absolute/output/directory
The generated harness extracts the unchanged production methods verbatim.
"""
from pathlib import Path
import os
import subprocess
import sys

root = Path(__file__).resolve().parents[2]
output = Path(sys.argv[2]).resolve()
output.mkdir(parents=True, exist_ok=True)
source = (root / 'windows-app/AIBotBridge/SerialPublisher.cs').read_text()
start = source.index('    internal static bool TryParsePong(')
end = source.index('    private bool WaitForResourceAck', start)
parser = source[start:end]
(output / 'Parser.cs').write_text('using System.Text.Json;\nnamespace AIBotBridge;\ninternal static class LegacyParser {\nconst string Prefix="@AIBOT ";\n' + parser + '\n}')
(output / 'Legacy.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
<ItemGroup><Compile Include="''' + str(root / 'windows-app/AIBotBridge/EspFirmwareVersion.cs') + '''"/><Compile Include="''' + str(root / 'windows-app/AIBotBridge/EspUsbRecovery.cs') + '''"/></ItemGroup></Project>''')
(output / 'Program.cs').write_text('''using System.Text.Json;
namespace AIBotBridge;
internal sealed record FlashUsbDevice(string Identity,string Port);
internal static class Program {
static void Main() {
foreach(var language in new[]{"en","zh-CN","future-language"}) {
var json=JsonSerializer.Serialize(new { version=1,type="pong",device="esp8266",ip="192.168.1.42",device_id="esp8266-aabbccddeeff",firmware="0.5.8",display_language=language,display_language_supported=true });
if(!LegacyParser.TryParsePong("@AIBOT "+json,out var host,out var version,out var id)||host!="192.168.1.42"||version!="0.5.8"||id!="esp8266-aabbccddeeff")throw new Exception("Optional metadata changed identity");
}
if(!LegacyParser.TryParsePong("@AIBOT {\\"version\\":1,\\"type\\":\\"pong\\",\\"device\\":\\"esp8266\\"}",out var oldHost,out _,out var oldId)||oldHost!=null||oldId!=null)throw new Exception("Legacy sender rejected");
foreach(var invalid in new[]{"@AIBOT {\\"version\\":2,\\"type\\":\\"pong\\",\\"device\\":\\"esp8266\\"}","@AIBOT {\\"version\\":1,\\"type\\":\\"pong\\",\\"device\\":\\"other\\"}","@AIBOT {", "not a frame"})if(LegacyParser.TryParsePong(invalid,out _))throw new Exception("Invalid frame accepted");
Console.WriteLine("LEGACY_WINDOWS_PONG_OK production methods: current/unknown language metadata, old envelope, invalid frames; no ports or services");
}
}''')
subprocess.run([sys.argv[1], 'run', '--project', str(output / 'Legacy.csproj'), '-c', 'Release'], check=True, env=os.environ)
