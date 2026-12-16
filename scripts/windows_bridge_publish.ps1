function Assert-OrdinaryTrayPayload([string]$Directory) {
    $marker = Join-Path $Directory 'ordinary-tray.required'
    if (!(Test-Path -LiteralPath $marker -PathType Leaf) -or
        [IO.File]::ReadAllText($marker).Trim() -ne '1') {
        throw "Missing or invalid ordinary-tray.required in $Directory. Refusing to package an incompatible Windows bridge."
    }
}

function Publish-WindowsBridge([string]$SourceRoot, [string]$Stage) {
    # Match the released ordinary-user logon task and reviewed prompt policy.
    # Scope the release flags to dotnet, independent of the caller's shell.
    $previous = $env:DefineConstants
    try {
        $env:DefineConstants = 'AIBOT_USER_TRAY_TRIAL;AIBOT_REVIEWED_PROMPT_TRIAL'
        dotnet publish (Join-Path $SourceRoot 'windows-app\AIBotBridge\AIBotBridge.csproj') -c Release -r win-x64 --self-contained false --disable-build-servers -o $Stage
        if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    } finally {
        $env:DefineConstants = $previous
    }
    Assert-OrdinaryTrayPayload $Stage
}
