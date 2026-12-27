# Windows, .NET 8 SDK. Registration only. Enable in the Antigravity App's Sidecars panel.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$project=Join-Path $PSScriptRoot '../windows-app/AIBotGeminiSidecar/AIBotGeminiSidecar.csproj'
$dotnet=(Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
$root=Join-Path $HOME '.gemini/config/sidecars/aibot-gemini'
if(!(Test-Path -LiteralPath "$env:LOCALAPPDATA/Programs/antigravity/resources/bin/language_server.exe")){throw 'Install Antigravity App first.'}
$manifest=Join-Path $root 'sidecar.json'
if(Test-Path -LiteralPath $manifest){
    $old=Get-Content -LiteralPath $manifest -Raw -Encoding UTF8|ConvertFrom-Json
    if($old.display_name -ne 'AI-bot · Gemini 会话'){throw 'Sidecar name in use'}
}
$stage=Join-Path ([IO.Path]::GetTempPath()) ('aibot-sidecar-'+[guid]::NewGuid().ToString('N'))
& $dotnet publish $project -c Release -o $stage --no-self-contained -p:UseAppHost=false -p:DebugType=None
if($LASTEXITCODE){throw 'Build failed'}
$dll='AIBotGeminiSidecar.dll'
$dest=Join-Path $root (Get-FileHash -LiteralPath (Join-Path $stage $dll)).Hash.Substring(0,16)
New-Item -ItemType Directory -Path $dest -Force|Out-Null
foreach($item in Get-ChildItem -LiteralPath $stage -File){
    $target=Join-Path $dest $item.Name
    if(!(Test-Path -LiteralPath $target)){Copy-Item -LiteralPath $item.FullName -Destination $target}
    if((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $item.FullName).Hash){throw 'Sidecar verification failed'}
}
$json=[ordered]@{display_name='AI-bot · Gemini 会话';command=$dotnet;args=@((Join-Path $dest $dll));restart_policy='always'}|ConvertTo-Json
$temp="$manifest.$([guid]::NewGuid().ToString('N')).tmp"
[IO.File]::WriteAllText($temp,$json,[Text.UTF8Encoding]::new($false))
if(Test-Path -LiteralPath $manifest){[IO.File]::Replace($temp,$manifest,"$stage/previous.json")}else{[IO.File]::Move($temp,$manifest)}
Write-Output 'AI-bot Gemini sidecar registered. Enable it in Antigravity App if required.'
