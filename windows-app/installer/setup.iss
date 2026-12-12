#ifndef AppVersion
  #error AppVersion is required
#endif
#ifndef StageDir
  #error StageDir is required
#endif
#ifndef DependencyDir
  #error DependencyDir is required
#endif
#ifndef OutputDirPath
  #error OutputDirPath is required
#endif
#ifndef DesktopUrl
  #error DesktopUrl is required
#endif
#ifndef DesktopSha256
  #error DesktopSha256 is required
#endif

[Setup]
AppId={{8B24B155-4218-4B40-AD4A-6185901D351B}
AppName=AI-bot
AppVersion={#AppVersion}
AppPublisher=AI-bot contributors
DefaultDirName={commonpf64}\AI-bot
UsePreviousAppDir=no
DisableDirPage=yes
DefaultGroupName=AI-bot
PrivilegesRequired=admin
; /CURRENTUSER is used only for non-installing compiler diagnostics.
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#OutputDirPath}
OutputBaseFilename=AI-bot-bridge-v{#AppVersion}-windows-x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
DisableWelcomePage=no
LicenseFile={#StageDir}\LICENSE
UninstallDisplayIcon={app}\AIBotBridge.exe
SetupIconFile=..\AIBotBridge\Assets\app-icon.ico
CloseApplications=no
RestartApplications=no
SetupLogging=yes
SetupMutex=Global\AI-bot.MachineInstaller
Uninstallable=yes
LanguageDetectionMethod=none
ShowLanguageDialog=yes
UsePreviousLanguage=yes

#include "language_selection.iss"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: checkedonce

[UninstallRun]
Filename: "{app}\AIBotBridge.exe"; Parameters: "--remove-admin-bridge"; Flags: runhidden; RunOnceId: "Administrator-bridge-removal"
Filename: "{app}\AIBotBridge.exe"; Parameters: "--configure-login-helper uninstall"; Flags: runhidden; RunOnceId: "Login-method-helper-removal"
Filename: "{app}\AIBotBridge.exe"; Parameters: "--tightvnc-uninstall-prompt"; Flags: runhidden; RunOnceId: "TightVNC-component-removal"

[Files]
Source: "prepare_machine_directory.ps1"; Flags: dontcopy
Source: "payload_transaction.ps1"; Flags: dontcopy
Source: "legacy-0.6.43.sha256"; Flags: dontcopy
Source: "{#StageDir}\FILES.sha256"; DestName: "next-files.sha256"; Flags: dontcopy
; A missing WebView2 runtime must be installable before unpacking the bridge.
Source: "{#DependencyDir}\webview2-bootstrapper.exe"; Flags: dontcopy
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: solidbreak ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{code:StartMenuName}"; Filename: "{app}\AIBotBridge.exe"
Name: "{userdesktop}\AI-bot"; Filename: "{app}\AIBotBridge.exe"; Tasks: desktopicon

[InstallDelete]
Type: files; Name: "{userprograms}\AI-bot 小屏刷机.lnk"
Type: files; Name: "{userprograms}\AI-bot.lnk"; Check: KeepPinnedAlias

[Code]
const
  DesktopKey = 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App';
  WebViewKey = 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8B24B155-4218-4B40-AD4A-6185901D351B}_is1';
var
  DependencyPage: TOutputMsgWizardPage;
  BridgeWaitingPage: TOutputMarqueeProgressWizardPage;
  DownloadPage: TDownloadWizardPage;
  RuntimeRestartRequired: Boolean;
  PreserveUnlockSettings: Boolean;
  UnlockSetupIncomplete: Boolean;
  UnlockSetupDeferred: Boolean;
  BridgeStoppedForInstall: Boolean;
  TransactionDirectory: String;
  InstallationCompleted: Boolean;
  InstallationExitCode: Integer;
  InstalledUninstaller: String;

function KeepPinnedAlias: Boolean;
begin
  Result := FileExists(ExpandConstant('{userprograms}\AIBotBridge.lnk'));
end;

function StartMenuName(Param: String): String;
begin
  if KeepPinnedAlias then Result := 'AIBotBridge' else Result := 'AI-bot';
end;

function IsDesktop8Version(Value: String): Boolean;
begin
  { Reject preview/malformed versions and other major runtimes. }
  Result := (Pos('8.0.', Value) = 1) and (Pos('-', Value) = 0);
  if Result then Result := StrToIntDef(Copy(Value, 5, Length(Value)), -1) >= 0;
end;

function ValidWebViewVersion(Value: String): Boolean;
var V: Int64;
begin
  Result := StrToVersion(Value, V) and (V > 0);
end;

function RuntimeSucceeded(Code: Integer; Detected: Boolean; AllowRestart: Boolean): Boolean;
begin
  Result := Detected and ((Code = 0) or
    (AllowRestart and ((Code = 3010) or (Code = 1641))));
end;

function DesktopInstalled: Boolean;
var Names: TArrayOfString; I: Integer;
begin
  Result := False;
  { .NET's x64 host registration lives in the 32-bit registry view. }
  if RegGetValueNames(HKLM32, DesktopKey, Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if IsDesktop8Version(Names[I]) then begin Result := True; Exit; end;
end;

function WebViewInstalled: Boolean;
var Value: String;
begin
  Result := (RegQueryStringValue(HKLM32, WebViewKey, 'pv', Value) and ValidWebViewVersion(Value));
  if not Result then
    Result := (RegQueryStringValue(HKCU32, WebViewKey, 'pv', Value) and ValidWebViewVersion(Value));
end;

function DependencyStatus: String;
begin
  if DesktopInstalled then Result := CustomMessage('DesktopInstalled')
  else Result := CustomMessage('DesktopMissing');
  if WebViewInstalled then Result := Result + #13#10#13#10 + CustomMessage('WebViewInstalled')
  else Result := Result + #13#10#13#10 + CustomMessage('WebViewMissing');
  Result := Result + #13#10#13#10 + CustomMessage('DependencyConsent');
end;

procedure InitializeWizard;
begin
  DependencyPage := CreateOutputMsgPage(wpSelectTasks, CustomMessage('DependencyTitle'),
    CustomMessage('DependencySubtitle'), DependencyStatus);
  DownloadPage := CreateDownloadPage(CustomMessage('DownloadTitle'),
    CustomMessage('DownloadSubtitle'), nil);
  DownloadPage.ShowBaseNameInsteadOfUrl := True;
end;

function VerifiedDesktopFile: Boolean;
var Path: String;
begin
  Path := ExpandConstant('{tmp}\dotnet-desktop.exe');
  Result := False;
  if FileExists(Path) then
    Result := CompareText(GetSHA256OfFile(Path), '{#DesktopSha256}') = 0;
end;

function DownloadDesktop: String;
begin
  Result := '';
  if VerifiedDesktopFile then Exit;
  DownloadPage.Clear;
  DownloadPage.Add('{#DesktopUrl}', 'dotnet-desktop.exe', '{#DesktopSha256}');
  if not WizardSilent then DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      if not VerifiedDesktopFile then
        Result := CustomMessage('DesktopHashFailed');
    except
      if DownloadPage.AbortedByUser then
        Result := CustomMessage('DesktopDownloadCancelled')
      else
        Result := CustomMessage('DesktopDownloadFailed') + #13#10 + GetExceptionMessage;
    end;
  finally
    if not WizardSilent then DownloadPage.Hide;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = DependencyPage.ID then DependencyPage.MsgLabel.Caption := DependencyStatus;
  if CurPageID = wpFinished then
    WizardForm.FinishedLabel.Height := WizardForm.FinishedPage.Height - WizardForm.FinishedLabel.Top - ScaleY(16);
  if (CurPageID = wpFinished) and (InstallationExitCode <> 0) and not InstallationCompleted then begin
    WizardForm.FinishedHeadingLabel.Caption := CustomMessage('InstallFailedTitle');
    WizardForm.FinishedLabel.Caption := CustomMessage('InstallFailedBody');
  end;
  if (CurPageID = wpFinished) and (InstallationExitCode = 0) and RuntimeRestartRequired then begin
    WizardForm.FinishedHeadingLabel.Caption := CustomMessage('InstallRestartTitle');
    WizardForm.FinishedLabel.Caption := CustomMessage('InstallRestartBody');
  end;
  if (CurPageID = wpFinished) and InstallationCompleted and UnlockSetupDeferred then begin
    if RuntimeRestartRequired then
      WizardForm.FinishedLabel.Caption := WizardForm.FinishedLabel.Caption + #13#10 + CustomMessage('UnlockDeferredBody')
    else
      WizardForm.FinishedLabel.Caption := CustomMessage('UnlockDeferredBody');
  end;
  if (CurPageID = wpFinished) and InstallationCompleted and UnlockSetupIncomplete then begin
    WizardForm.FinishedHeadingLabel.Caption := CustomMessage('UnlockIncompleteTitle');
    WizardForm.FinishedLabel.Caption := CustomMessage('UnlockIncompleteBody');
  end;
end;

function BridgeUpdateRequested: Boolean;
begin
  Result := ExpandConstant('{param:AIBOTUPDATE|}') = '1';
end;

function ExistingBridgeInstallation: Boolean;
var InstallDirectory: String;
begin
  Result := False;
  if RegQueryStringValue(HKLM64, UninstallKey, 'InstallLocation', InstallDirectory) or
     RegQueryStringValue(HKCU64, UninstallKey, 'InstallLocation', InstallDirectory) then
    if InstallDirectory <> '' then
      Result := FileExists(AddBackslash(InstallDirectory) + 'AIBotBridge.exe');
end;

function RunPayloadTransaction(Mode: String): Boolean;
var Code: Integer; Args: String;
begin
  Args := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\payload_transaction.ps1') + '" -Mode ' + Mode +
    ' -TransactionDirectory "' + TransactionDirectory + '"';
  if Mode = 'Begin' then
    Args := Args + ' -NextInventory "' + ExpandConstant('{tmp}\next-files.sha256') +
      '" -LegacyInventory "' + ExpandConstant('{tmp}\legacy-0.6.43.sha256') +
      '" -ProgramsDirectory "' + ExpandConstant('{userprograms}') +
      '" -DesktopDirectory "' + ExpandConstant('{userdesktop}') + '"';
  if (Mode = 'Rollback') and (InstalledUninstaller <> '') then
    Args := Args + ' -InstalledUninstaller "' + InstalledUninstaller + '"';
  Code := 1;
  Result := ExecAndLogOutput(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'),
    Args, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code, nil) and (Code = 0);
  Log('Installer transaction stage=' + Mode + ' exit=' + IntToStr(Code));
end;

procedure RollbackPayload;
var Code: Integer;
begin
  if (TransactionDirectory <> '') and FileExists(TransactionDirectory + '\plan.json') then begin
    if not RunPayloadTransaction('Rollback') then begin
      InstallationExitCode := 1;
      Log('INSTALLER_ROLLBACK_INCOMPLETE recovery=' + TransactionDirectory);
    end else if BridgeStoppedForInstall then begin
      Code := 1;
      if not ExecAndLogOutput(ExpandConstant('{app}\AIBotBridge.exe'), '--upgrade-admin-bridge',
          ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code, nil) or (Code <> 0) then
        Log('INSTALLER_ROLLBACK_RESTART_FAILED exit=' + IntToStr(Code))
      else
        Log('Previous bridge restart requested through its original upgrade entry; verify the old tray separately.');
    end;
  end;
end;

{ First-install child protocol. A process launch error is never a child exit. }
function UnlockResult(Started: Boolean; Code: Integer): String;
begin
  Result := 'unexpected_exit';
  if not Started then begin
    Result := 'launch_failed';
    Exit;
  end;
  case Code of
    0: Result := 'ready';
    4101: Result := 'no_console';
    4102: Result := 'other_session';
    4110: Result := 'session_unknown';
    4111: Result := 'session_changed';
    4112: Result := 'locked';
    4113: Result := 'lock_unknown';
    4120: Result := 'login_method_failed';
    4121: Result := 'wifi_failed';
    4122: Result := 'setup_exception';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var Code: Integer; Started: Boolean; Args: String;
begin
  if CurStep = ssInstall then begin
    Log('INSTALLER_TIMING stage=overlay_begin');
    PreserveUnlockSettings := BridgeStoppedForInstall or BridgeUpdateRequested or ExistingBridgeInstallation;
  end;
  if CurStep = ssPostInstall then begin
    Log('INSTALLER_TIMING stage=overlay_end');
    InstalledUninstaller := ExpandConstant('{uninstallexe}');
    if PreserveUnlockSettings then
      Log('Preserving existing computer unlock configuration during bridge upgrade.')
    else begin
      Log('Configuring computer unlock components during first installation.');
      WizardForm.StatusLabel.Caption := CustomMessage('ConfiguringUnlock');
      Code := 1;
      Started := ExecAsOriginalUser(ExpandConstant('{app}\AIBotBridge.exe'),
        '--complete-unlock-setup', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
      Log('INSTALLER_UNLOCK result=' + UnlockResult(Started, Code) + ' exit=' + IntToStr(Code));
      UnlockSetupDeferred := Started and ((Code = 4101) or (Code = 4102));
      UnlockSetupIncomplete := (not Started) or ((Code <> 0) and not UnlockSetupDeferred);
      if UnlockSetupDeferred then
        Log('Optional unlock setup deferred until local console configuration.')
      else if UnlockSetupIncomplete then begin
        Log('Computer unlock setup incomplete; exit=' + IntToStr(Code));
        InstallationExitCode := 1;
      end else Log('Computer unlock setup completed.');
    end;
    InstallationExitCode := 1;
    Args := '--complete-installer register';
    if not RuntimeRestartRequired then
      Args := '--complete-installer start';
    Code := 1;
    Log('INSTALLER_TIMING stage=completion_begin');
    Started := ExecAndLogOutput(ExpandConstant('{app}\AIBotBridge.exe'), Args,
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code, nil);
    Log('INSTALLER_TIMING stage=completion_end');
    Log('Installer completion started=' + IntToStr(Ord(Started)) + ' exit=' + IntToStr(Code));
    if not Started or (Code <> 0) then begin
      if Started and (Code <> 0) then InstallationExitCode := Code;
      RollbackPayload;
      { CurStepChanged exceptions do not set Setup's exit code. Keep the
        explicit failure for silent callers and suppress launch/success text. }
      RaiseException(CustomMessage('LoginTaskFailed'));
      Exit;
    end;
    InstallationCompleted := True;
    if UnlockSetupIncomplete then InstallationExitCode := 1 else InstallationExitCode := 0;
    if not RunPayloadTransaction('Commit') then
      Log('Installation verified; snapshot cleanup retained for inspection: ' + TransactionDirectory);
    Log('INSTALLER_TIMING stage=commit_end');

  end;
end;

procedure DeinitializeSetup;
begin
  if not InstallationCompleted then RollbackPayload;
  Log('INSTALLER_TIMING stage=setup_deinitialize');
end;

function GetCustomSetupExitCode: Integer;
begin
  Result := InstallationExitCode;
  { Inno's /RESTARTEXITCODE would bypass custom failure codes. Report a
    prerequisite restart only after all attempted stages actually succeeded. }
  if (Result = 0) and InstallationCompleted and RuntimeRestartRequired then Result := 3010;
end;

function InitializeSetup: Boolean;
var Report: String; Lines: TArrayOfString;
begin
#ifdef DownloadProbe
  { Compiled only by the isolated HTTP-fixture test, never the shipped setup. }
  Report := ExpandConstant('{param:DOWNLOADPROBE|}');
  if Report <> '' then begin
    SetArrayLength(Lines, 1);
    try
      DownloadTemporaryFile('{#DesktopUrl}', 'dotnet-desktop.exe', '{#DesktopSha256}', nil);
      if not VerifiedDesktopFile then RaiseException('Checksum validation failed');
      Lines[0] := 'DOWNLOAD_OK';
    except
      Lines[0] := 'DOWNLOAD_BLOCKED';
    end;
    if not SaveStringsToUTF8File(Report, Lines, False) then RaiseException('Cannot write probe report');
    Result := False; Exit;
  end;
#endif
  { Read-only diagnostics: no installation, shortcuts or runtime changes. }
  Report := ExpandConstant('{param:CHECKONLY|}');
  if Report <> '' then begin
    SetArrayLength(Lines, 3);
    Lines[0] := 'desktopInstalled=' + IntToStr(Ord(DesktopInstalled));
    Lines[1] := 'webViewInstalled=' + IntToStr(Ord(WebViewInstalled));
    Lines[2] := DependencyStatus;
    if not SaveStringsToUTF8File(Report, Lines, False) then
      RaiseException('Cannot write dependency report');
    Result := False; Exit;
  end;
  if ExpandConstant('{param:SELFTEST|}') <> '' then begin
    if not IsDesktop8Version('8.0.0') or not IsDesktop8Version('8.0.99') or
       IsDesktop8Version('9.0.0') or IsDesktop8Version('8.0.0-preview') or
       IsDesktop8Version('8.0.bad') or ValidWebViewVersion('0.0.0.0') or
       ValidWebViewVersion('bad') or not ValidWebViewVersion('130.0.2849.0') or
       RuntimeSucceeded(1603, True, True) or RuntimeSucceeded(0, False, True) or
       RuntimeSucceeded(1223, False, True) or not RuntimeSucceeded(3010, True, True) or
       RuntimeSucceeded(3010, True, False) or not RuntimeSucceeded(0, True, False) then
      RaiseException('Dependency version checks failed');
    if not SaveStringToFile(ExpandConstant('{param:SELFTEST|}'), 'INSTALLER_SELFTEST_OK', False) then
      RaiseException('Cannot write self-test report');
    Result := False; Exit;
  end;
  Result := IsAdminInstallMode;
end;

#include "bridge_shutdown.iss"

function PrepareBridgeUpgrade: String;
var Code: Integer;
begin
  Result := '';
  WizardForm.StatusLabel.Caption := CustomMessage('CheckingBridge');
  Log('INSTALLER_TIMING stage=shutdown_check_begin');
  Log('Checking for an active bridge or flash operation.');
  Code := RequestBridgeShutdown;
  Log('INSTALLER_TIMING stage=shutdown_check_end');
  Log('Bridge shutdown check returned ' + IntToStr(Code) + '.');
  case Code of
    0: ;
    10: BridgeStoppedForInstall := True;
    2: Result := CustomMessage('FlashingBusy');
    3: Result := CustomMessage('BridgeExitPending');
  else
    Result := CustomMessage('BridgeExitUnknown');
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code, ShowMode: Integer; RuntimeArgs: String;
begin
  Result := '';
  Log('INSTALLER_TIMING stage=prepare_begin');
  if CompareText(RemoveBackslashUnlessRoot(ExpandConstant('{app}')), ExpandConstant('{commonpf64}\AI-bot')) <> 0 then begin
    Result := CustomMessage('FixedPathRequired'); Exit;
  end;
  ExtractTemporaryFile('prepare_machine_directory.ps1');
  if not Exec(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\prepare_machine_directory.ps1') + '"',
      '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then begin
    Result := CustomMessage('DirectoryCheckFailed'); Exit;
  end;
  Log('INSTALLER_TIMING stage=directory_prepared');
  if not DesktopInstalled then begin
    Result := DownloadDesktop;
    if Result <> '' then Exit;
    WizardForm.StatusLabel.Caption := CustomMessage('InstallingDesktop');
    RuntimeArgs := '/install /passive /norestart';
    ShowMode := SW_SHOWNORMAL;
    if WizardSilent and BridgeUpdateRequested then begin
      RuntimeArgs := '/install /quiet /norestart';
      ShowMode := SW_HIDE;
    end;
    if not ShellExec('runas', ExpandConstant('{tmp}\dotnet-desktop.exe'),
      RuntimeArgs, '', ShowMode, ewWaitUntilTerminated, Code) then begin
      Result := CustomMessage('DesktopStartFailed'); Exit;
    end;
    if (Code <> 0) and (Code <> 3010) and (Code <> 1641) then begin
      Result := FmtMessage(CustomMessage('DesktopFailure'), [IntToStr(Code)]); Exit;
    end;
    RuntimeRestartRequired := (Code = 3010) or (Code = 1641);
    if not DesktopInstalled then begin
      NeedsRestart := RuntimeRestartRequired;
      Result := CustomMessage('DesktopNotDetected'); Exit;
    end;
  end;
  if not WebViewInstalled then begin
    WizardForm.StatusLabel.Caption := CustomMessage('InstallingWebView');
    ExtractTemporaryFile('webview2-bootstrapper.exe');
    if not Exec(ExpandConstant('{tmp}\webview2-bootstrapper.exe'), '/silent /install',
      '', SW_HIDE, ewWaitUntilTerminated, Code) then begin
      Result := CustomMessage('WebViewStartFailed'); Exit;
    end;
    if not RuntimeSucceeded(Code, WebViewInstalled, False) then begin
      Result := FmtMessage(CustomMessage('WebViewFailure'), [IntToStr(Code)]); Exit;
    end;
  end;
  Log('INSTALLER_TIMING stage=prerequisites_checked');
  { Extract and prepare the immutable installer inputs before requesting exit.
    Begin still rechecks destination identity, permissions, inventory and locks. }
  ExtractTemporaryFile('payload_transaction.ps1');
  ExtractTemporaryFile('legacy-0.6.43.sha256');
  ExtractTemporaryFile('next-files.sha256');
  Log('INSTALLER_TIMING stage=transaction_inputs_extracted');
  Result := PrepareBridgeUpgrade;
  if Result <> '' then Exit;
  TransactionDirectory := ExpandConstant('{app}\.install-') + Lowercase(GetSHA256OfString(ExpandConstant('{tmp}')));
  { Temp directory is unique to this setup instance; use a bounded safe name. }
  TransactionDirectory := Copy(TransactionDirectory, 1, Length(ExpandConstant('{app}\.install-')) + 32);
  Log('INSTALLER_TIMING stage=transaction_begin');
  if not RunPayloadTransaction('Begin') then begin
    Result := CustomMessage('DirectoryCheckFailed');
    RollbackPayload;
  end;
  Log('INSTALLER_TIMING stage=transaction_end');
end;
