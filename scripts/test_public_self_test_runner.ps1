# Real Windows fixture: the same hidden-desktop entry point must fail closed
# on a successful-looking child that fails, hangs, or never reports success.
$ErrorActionPreference='Stop'
$root=Join-Path ([IO.Path]::GetTempPath()) ('aibot-public-runner-test-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
try {
    @'
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>
'@ | Set-Content (Join-Path $root 'RunnerFixture.csproj')
    @'
using System;
using System.Threading;
var mode=Environment.GetEnvironmentVariable("AIBOT_PUBLIC_RUNNER_FIXTURE");
if(mode=="missing") return 0;
Console.WriteLine("PUBLIC_SELF_TEST_OK fixture only");
Console.Out.Flush();
if(mode=="nonzero") return 7;
if(mode=="hang") Thread.Sleep(60000);
return 0;
'@ | Set-Content (Join-Path $root 'Program.cs')
    dotnet build (Join-Path $root 'RunnerFixture.csproj') -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Fixture build failed' }
    $dll=Join-Path $root 'bin\Release\net8.0\RunnerFixture.dll'
    foreach($mode in @('nonzero','hang','missing','ok')) {
        $env:AIBOT_PUBLIC_RUNNER_FIXTURE=$mode
        $seconds=if($mode -eq 'hang'){2}else{20}
        $stdout=Join-Path $root ($mode+'.stdout')
        $stderr=Join-Path $root ($mode+'.stderr')
        $script=Join-Path $PSScriptRoot 'run_public_self_test.ps1'
        $process=Start-Process powershell -ArgumentList @('-NoProfile','-File',('"{0}"' -f $script),'-BridgeDll',('"{0}"' -f $dll),'-TimeoutSeconds',$seconds) -Wait -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        $code=$process.ExitCode
        $output=@(Get-Content -LiteralPath $stdout,$stderr)
        $passed=@($output | Where-Object { "$_" -like 'PUBLIC_SELF_TEST_DESKTOP_OK *' }).Count -eq 1
        if(($mode -eq 'ok' -and ($code -ne 0 -or !$passed)) -or ($mode -ne 'ok' -and ($code -eq 0 -or $passed))) {
            throw "Unexpected isolated runner result: mode=$mode exit=$code output=$output"
        }
        Write-Output "PUBLIC_RUNNER_FIXTURE_OK mode=$mode exit=$code"
    }
} finally {
    Remove-Item Env:AIBOT_PUBLIC_RUNNER_FIXTURE -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $root -Recurse -Force
}
