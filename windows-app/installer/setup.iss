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

#ifndef ChecksDir
  #error Build installer checks before compiling setup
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
WizardSizePercent=115,100
DisableProgramGroupPage=yes
DisableWelcomePage=no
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
Source: "..\AIBotBridge\Assets\app-icon.ico"; DestName: "setup-brand.ico"; Flags: dontcopy
Source: "prepare_machine_directory.ps1"; Flags: dontcopy
Source: "{#ChecksDir}\payload_transaction.ps1"; Flags: dontcopy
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
  RuntimeNoticeSkipped: Boolean;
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

function DependencyStatus(DesktopReady, WebReady: Boolean): String;
begin
  if DesktopReady then Result := CustomMessage('DesktopInstalled')
  else Result := CustomMessage('DesktopMissing');
  if WebReady then Result := Result + #13#10#13#10 + CustomMessage('WebViewInstalled')
  else Result := Result + #13#10#13#10 + CustomMessage('WebViewMissing');
  Result := Result + #13#10#13#10 + CustomMessage('DependencyConsent');
end;

{ Presentation hint only. No security, servicing or configuration decision
  may rely on an uninstall key or on the wizard's runtime snapshot. }
function CanSkipRuntimeNotice(SameDirectory, DesktopReady, WebReady: Boolean): Boolean;
begin
  Result := SameDirectory and DesktopReady and WebReady;
end;

function IsInPlaceOverlay: Boolean;
var Location: String;
begin
  Result := False;
  if not RegQueryStringValue(HKLM64, UninstallKey, 'InstallLocation', Location) then Exit;
  if Location = '' then Exit;
  if CompareText(RemoveBackslashUnlessRoot(Location), ExpandConstant('{commonpf64}\AI-bot')) <> 0 then Exit;
  Result := FileExists(ExpandConstant('{commonpf64}\AI-bot\AIBotBridge.exe'));
end;

function ShouldSkipPage(PageID: Integer): Boolean;
var DesktopReady, WebReady: Boolean;
begin
  Result := False;
  if DependencyPage = nil then Exit;
  if PageID <> DependencyPage.ID then Exit;
  DesktopReady := DesktopInstalled;
  WebReady := WebViewInstalled;
  Result := CanSkipRuntimeNotice(IsInPlaceOverlay, DesktopReady, WebReady);
  RuntimeNoticeSkipped := Result and not WizardSilent;
  if not Result then DependencyPage.MsgLabel.Caption := DependencyStatus(DesktopReady, WebReady);
end;

{ Compact frame shared with the non-installing preview. }
procedure CompactFrame;
var TrimBy: Integer;
begin
  { Resize once before creating the custom pages. Keep native anchors,
    button metrics and enough room for wrapped errors and dependencies. }
  TrimBy := WizardForm.PreparingPage.ClientHeight - ScaleY(148);
  if TrimBy > ScaleY(68) then TrimBy := ScaleY(68);
  if TrimBy <= 0 then Exit;
  { Inno 6.4.3 modern mode locks MinHeight to the original outer height
    before InitializeWizard. Move only that floor, in outer coordinates. }
  WizardForm.Constraints.MinHeight := WizardForm.Height - TrimBy;
  WizardForm.Height := WizardForm.Constraints.MinHeight;
  { The stock welcome body has top/left/right anchors only. Keep its
    text box inside the resized page and let normal width scaling reflow it. }
  WizardForm.WelcomeLabel2.Height := WizardForm.WelcomePage.ClientHeight -
    WizardForm.WelcomeLabel2.Top - ScaleY(4);
end;

procedure InitializeWizard;
begin
  CompactFrame;
  WizardForm.WizardSmallBitmapImage.Visible := False;
  DependencyPage := CreateOutputMsgPage(wpSelectTasks, CustomMessage('DependencyTitle'),
    CustomMessage('DependencySubtitle'), '');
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

function BrandFile: String;
begin
  ExtractTemporaryFile('setup-brand.ico');
  Result := ExpandConstant('{tmp}\setup-brand.ico');
end;

{ Shared by the production wizard and the non-installing native preview. }
var
  PreparationText, TaskTitle: TNewStaticText;
  TaskProgress: TNewProgressBar;
  Brand: TBitmapImage;
  NormalTop, NormalGap: Integer;
  TaskActive, MeasuringCopy: Boolean;

procedure RestoreFrame;
begin
  if not TaskActive then Exit;
  TaskActive := False;
  Brand.Visible := False;
  TaskTitle.Visible := False;
  MeasuringCopy := False;
  TaskProgress.Visible := False;
  WizardForm.InnerNotebook.Top := NormalTop;
  WizardForm.InnerNotebook.Height := WizardForm.InnerPage.ClientHeight - NormalTop - NormalGap;
  WizardForm.MainPanel.Visible := True;
  WizardForm.Bevel1.Visible := True;
end;

procedure TaskFrame;
begin
  if TaskActive then Exit;
  NormalTop := WizardForm.InnerNotebook.Top;
  NormalGap := WizardForm.InnerPage.ClientHeight - NormalTop - WizardForm.InnerNotebook.Height;
  WizardForm.MainPanel.Visible := False;
  WizardForm.Bevel1.Visible := False;
  WizardForm.InnerNotebook.Top := 0;
  WizardForm.InnerNotebook.Height := WizardForm.InnerPage.ClientHeight;
  { A single track outside the changing notebook pages. Do not resize
    the outer frame or replace the native gauge used by Inno internally. }
  if TaskProgress = nil then begin
    TaskProgress := TNewProgressBar.Create(WizardForm);
    TaskProgress.Visible := False;
    TaskProgress.Style := npbstNormal;
    TaskProgress.Parent := WizardForm.InnerPage;
    TaskProgress.Anchors := [akLeft, akTop, akRight];
  end;
  TaskActive := True;
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  if not MeasuringCopy then Exit;
  { Inno's maximum ends the file phase, not the transaction. Keep the
    last measured partial sample while verification and startup run. }
  if (CurProgress <= 0) or (CurProgress >= MaxProgress) then Exit;
  if TaskProgress.Position = 0 then TaskProgress.Max := MaxProgress;
  if (MaxProgress = TaskProgress.Max) and (CurProgress > TaskProgress.Position) then
    TaskProgress.Position := CurProgress;
end;

procedure LayoutTask(Page: TNewNotebookPage; const Title: String; Detail: TNewStaticText);
var Side, X, Y, H, W: Integer;
begin
  if Brand = nil then begin
    Brand := TBitmapImage.Create(WizardForm);
    Brand.Visible := False;
    Brand.Width := 128;
    Brand.Height := 128;
    try
      if not InitializeBitmapImageFromIcon(Brand, BrandFile, Page.Color, [128]) then
        Log('Installer brand icon unavailable');
    except
      Log('Installer brand icon unavailable');
    end;
    Brand.BackColor := Page.Color;
    Brand.Stretch := True;
    TaskTitle := TNewStaticText.Create(WizardForm);
    TaskTitle.AutoSize := False;
    TaskTitle.ShowAccelChar := False;
    TaskTitle.WordWrap := True;
    TaskTitle.Font.Height := -ScaleY(17);
    TaskTitle.Font.Style := [fsBold];
  end;
  TaskFrame;
  Brand.Parent := Page;
  TaskTitle.Parent := Page;
  Side := ScaleY(50);
  X := Side + ScaleX(14);
  W := Page.ClientWidth - X;
  TaskTitle.Width := W;
  TaskTitle.Caption := Title;
  { Reserve two lines for details. Neither wrapping nor a new caption
    moves the icon, title or progress baseline. }
  Detail.AutoSize := False;
  Detail.WordWrap := True;
  H := ScaleY(26) + ScaleY(7) + ScaleY(36) + ScaleY(12) + ScaleY(5);
  Y := (Page.ClientHeight - H) div 2;
  if Y < 0 then Y := 0;
  Brand.SetBounds(0, Y, Side, Side);
  TaskTitle.SetBounds(X, Y, W, ScaleY(26));
  Detail.SetBounds(X, Y + ScaleY(26) + ScaleY(7), W, ScaleY(36));
  if not TaskProgress.Visible then begin
    TaskProgress.SetBounds(WizardForm.InnerNotebook.Left + X,
      WizardForm.InnerNotebook.Top + Y + H - ScaleY(5), W, ScaleY(5));
    TaskProgress.BringToFront;
    TaskProgress.Visible := True;
  end;
  TaskTitle.Anchors := [akLeft, akTop, akRight];
  Detail.Anchors := [akLeft, akTop, akRight];
  Brand.Visible := Brand.Bitmap.Width > 0;
  TaskTitle.Visible := True;
  Detail.Visible := True;
  WizardForm.Repaint;
  WizardForm.Update;
end;

procedure ShowPreparationStatus(const Text: String);
begin
  if WizardSilent then Exit;
  if PreparationText = nil then begin
    PreparationText := TNewStaticText.Create(WizardForm);
    PreparationText.Parent := WizardForm.PreparingPage;
    PreparationText.ShowAccelChar := False;
  end;
  PreparationText.Caption := Text;
  LayoutTask(WizardForm.PreparingPage, CustomMessage('StagePrepare'), PreparationText);
end;

procedure EndPreparation(ContinueInstall: Boolean);
begin
  if ContinueInstall then Exit;
  if PreparationText <> nil then PreparationText.Visible := False;
  RestoreFrame;
end;

procedure ShowCopyStatus;
begin
  if WizardSilent then Exit;
  WizardForm.FilenameLabel.Visible := False;
  if PreparationText <> nil then PreparationText.Visible := False;
  WizardForm.ProgressGauge.Visible := False;
  WizardForm.StatusLabel.Caption := SetupMessage(msgStatusExtractFiles);
  MeasuringCopy := True;
  LayoutTask(WizardForm.InstallingPage, CustomMessage('StageInstall'),
    WizardForm.StatusLabel);
end;

procedure ShowStartStatus(const Key: String);
var Title: String;
begin
  if WizardSilent then Exit;
  Title := CustomMessage('StageFinish');
  if Key = 'StartingBridge' then Title := CustomMessage('StageStart');
  if Key = 'RestoringSetup' then Title := CustomMessage('StageRestore');
  WizardForm.StatusLabel.Caption := CustomMessage(Key);
  MeasuringCopy := False;
  LayoutTask(WizardForm.InstallingPage, Title, WizardForm.StatusLabel);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpInstalling then ShowCopyStatus
  else RestoreFrame;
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

function ReadCounter(var Ticks: Int64): BOOL;
  external 'QueryPerformanceCounter@kernel32.dll stdcall setuponly';
function CheckDriveType(Root: String): Cardinal;
  external 'GetDriveTypeW@kernel32.dll stdcall setuponly';
function VolumeFlags(Root: String; Name, NameSize: Cardinal; var Serial, MaxComponent, Flags: Cardinal;
  FileSystem, Size: Cardinal): BOOL;
  external 'GetVolumeInformationW@kernel32.dll stdcall setuponly';

procedure LogDirectoryTime(const Stage: String);
var Stamp: Int64;
begin
  if ReadCounter(Stamp) then
    Log('INSTALLER_DIRECTORY stage=' + Stage + ' qpc=' + IntToStr(Stamp));
end;

{ Require Inno's elevated protected temp mode on a local ACL volume. Keep
  the checked script pinned against writes and deletion until child exit. }
function PinScript(const Name, Expected: String): TFileStream;
var Path, Root: String; Serial, MaxComponent, Flags: Cardinal; Locked: TFileStream;
begin
  Result := nil;
  if Debugging or not IsAdminInstallMode or not IsAdmin then Exit;
  Path := ExpandConstant('{tmp}\') + Name;
  Root := AddBackslash(ExtractFileDrive(Path));
  if (Length(Root) <> 3) or (CheckDriveType(Root) <> 3) then Exit;
  if not VolumeFlags(Root, 0, 0, Serial, MaxComponent, Flags, 0, 0) then Exit;
  if (Flags and 8) = 0 then Exit; { FILE_PERSISTENT_ACLS }
  Locked := TFileStream.Create(Path, $0020); { fmOpenRead or fmShareDenyWrite }
  try
    if CompareText(GetSHA256OfFile(Path), Expected) = 0 then begin
      Result := Locked;
      Locked := nil;
    end;
  finally
    if Locked <> nil then Locked.Free;
  end;
end;

function RunPayloadTransaction(Mode: String): Boolean;
var Code: Integer; Args: String; Script: TFileStream;
begin
  Args := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\payload_transaction.ps1') + '" -Mode ' + Mode +
    ' -TransactionDirectory "' + TransactionDirectory + '"';
  if (Mode = 'Preflight') or (Mode = 'Begin') then
    Args := Args + ' -NextInventory "' + ExpandConstant('{tmp}\next-files.sha256') +
      '" -LegacyInventory "' + ExpandConstant('{tmp}\legacy-0.6.43.sha256') +
      '" -ProgramsDirectory "' + ExpandConstant('{userprograms}') +
      '" -DesktopDirectory "' + ExpandConstant('{userdesktop}') + '"';
  if (Mode = 'Rollback') and (InstalledUninstaller <> '') then
    Args := Args + ' -InstalledUninstaller "' + InstalledUninstaller + '"';
  Code := 1;
  Result := False;
  Script := PinScript('payload_transaction.ps1', '{#TransactionHash}');
  if Script = nil then begin Log('Installer transaction input rejected'); Exit; end;
  try
    Result := ExecAndLogOutput(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'),
      Args, ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code, nil) and (Code = 0);
  finally
    Script.Free;
  end;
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
      ShowStartStatus('ConfiguringUnlock');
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
    if RuntimeRestartRequired then ShowStartStatus('RegisteringBridge')
    else ShowStartStatus('StartingBridge');
    Log('INSTALLER_TIMING stage=completion_begin');
    Started := ExecAndLogOutput(ExpandConstant('{app}\AIBotBridge.exe'), Args,
      ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code, nil);
    Log('INSTALLER_TIMING stage=completion_end');
    Log('Installer completion started=' + IntToStr(Ord(Started)) + ' exit=' + IntToStr(Code));
    if not Started or (Code <> 0) then begin
      if Started and (Code <> 0) then InstallationExitCode := Code;
      ShowStartStatus('RestoringSetup');
      RollbackPayload;
      { CurStepChanged exceptions do not set Setup's exit code. Keep the
        explicit failure for silent callers and suppress launch/success text. }
      RaiseException(CustomMessage('LoginTaskFailed'));
      Exit;
    end;
    InstallationCompleted := True;
    if UnlockSetupIncomplete then InstallationExitCode := 1 else InstallationExitCode := 0;
    ShowStartStatus('FinishingSetup');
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

#if FileExists(StageDir + "\ordinary-tray.required")
#define OrdinaryTrayRequired
{ Query only the elevation type of Setup itself. Never request the linked token. }
function QueryElevation(Token: Integer; InfoClass: Integer; var Kind: Cardinal;
  Size: Cardinal; var Returned: Cardinal): Boolean;
  external 'GetTokenInformation@advapi32.dll stdcall';

function OrdinaryTrayAvailable: Boolean;
var Kind, Returned: Cardinal;
begin
  Kind := 0; Returned := 0;
  { GetCurrentProcessToken pseudo-handle, TokenElevationType, DWORD. }
  Result := QueryElevation(-4, 18, Kind, 4, Returned) and (Returned = 4) and (Kind = 2);
  Log('INSTALLER_TRAY_PREFLIGHT elevationType=' + IntToStr(Kind) + ' available=' + IntToStr(Ord(Result)));
end;
#endif

function InitializeSetup: Boolean;
var Report: String; Lines: TArrayOfString; DesktopReady, WebReady: Boolean;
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
    DesktopReady := DesktopInstalled;
    WebReady := WebViewInstalled;
    Lines[0] := 'desktopInstalled=' + IntToStr(Ord(DesktopReady));
    Lines[1] := 'webViewInstalled=' + IntToStr(Ord(WebReady));
    Lines[2] := DependencyStatus(DesktopReady, WebReady);
    if not SaveStringsToUTF8File(Report, Lines, False) then
      RaiseException('Cannot write dependency report');
    Result := False; Exit;
  end;
  if ExpandConstant('{param:SELFTEST|}') <> '' then begin
    if not CanSkipRuntimeNotice(True, True, True) or
       CanSkipRuntimeNotice(False, True, True) or CanSkipRuntimeNotice(False, False, False) or
       CanSkipRuntimeNotice(False, True, False) or CanSkipRuntimeNotice(False, False, True) or
       CanSkipRuntimeNotice(True, False, True) or
       CanSkipRuntimeNotice(True, True, False) or CanSkipRuntimeNotice(True, False, False) then
      RaiseException('Runtime notice routing failed');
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
#ifdef OrdinaryTrayRequired
  if Result and not OrdinaryTrayAvailable then begin
    Result := False;
    if not WizardSilent then MsgBox(CustomMessage('OrdinaryTrayUnavailable'), mbError, MB_OK);
  end;
#endif
end;

#include "bridge_shutdown.iss"

function PrepareBridgeUpgrade: String;
var Code: Integer;
begin
  Result := '';
  ShowPreparationStatus(CustomMessage('CheckingBridge'));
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

function RunPreparation(var NeedsRestart: Boolean): String;
var Code, ShowMode: Integer; RuntimeArgs: String; Script: TFileStream; Started: Boolean;
begin
  Result := '';
  Log('INSTALLER_TIMING stage=prepare_begin');
  ShowPreparationStatus(CustomMessage('CheckingDirectory'));
  if CompareText(RemoveBackslashUnlessRoot(ExpandConstant('{app}')), ExpandConstant('{commonpf64}\AI-bot')) <> 0 then begin
    Result := CustomMessage('FixedPathRequired'); Exit;
  end;
  LogDirectoryTime('extract_begin');
  ExtractTemporaryFile('prepare_machine_directory.ps1');
  Script := PinScript('prepare_machine_directory.ps1', '{#DirectoryHash}');
  if Script = nil then begin Result := CustomMessage('DirectoryCheckFailed'); Exit; end;
  try
    Code := 1;
    LogDirectoryTime('launch');
    Started := ExecAndLogOutput(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\prepare_machine_directory.ps1') + '"',
      '', SW_HIDE, ewWaitUntilTerminated, Code, nil);
    LogDirectoryTime('returned');
    Log('INSTALLER_DIRECTORY started=' + IntToStr(Ord(Started)) + ' exit=' + IntToStr(Code));
    if not Started or (Code <> 0) then begin
      Result := CustomMessage('DirectoryCheckFailed'); Exit;
    end;
  finally
    Script.Free;
  end;
  Log('INSTALLER_TIMING stage=directory_prepared');
  ShowPreparationStatus(CustomMessage('CheckingRuntimes'));
  if not DesktopInstalled then begin
    if RuntimeNoticeSkipped then begin Result := CustomMessage('RuntimeChanged'); Exit; end;
    EndPreparation(False);
    Result := DownloadDesktop;
    if Result <> '' then Exit;
    ShowPreparationStatus(CustomMessage('InstallingDesktop'));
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
    if RuntimeNoticeSkipped then begin Result := CustomMessage('RuntimeChanged'); Exit; end;
    ShowPreparationStatus(CustomMessage('InstallingWebView'));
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
  TransactionDirectory := ExpandConstant('{app}\.install-') + Lowercase(GetSHA256OfString(ExpandConstant('{tmp}')));
  { Temp directory is unique to this setup instance; use a bounded safe name. }
  TransactionDirectory := Copy(TransactionDirectory, 1, Length(ExpandConstant('{app}\.install-')) + 32);
  if not RunPayloadTransaction('Preflight') then begin
    { We do not own an interrupted transaction discovered by Preflight. }
    TransactionDirectory := '';
    Result := CustomMessage('DirectoryCheckFailed');
    Exit;
  end;
  Result := PrepareBridgeUpgrade;
  if Result <> '' then Exit;
  Log('INSTALLER_TIMING stage=transaction_begin');
  ShowPreparationStatus(CustomMessage('PreparingRecovery'));
  if not RunPayloadTransaction('Begin') then begin
    Result := CustomMessage('DirectoryCheckFailed');
    RollbackPayload;
  end;
  Log('INSTALLER_TIMING stage=transaction_end');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var ContinueInstall: Boolean;
begin
  ContinueInstall := False;
  try
    Result := RunPreparation(NeedsRestart);
    ContinueInstall := (Result = '') and not NeedsRestart;
  finally
    { Never cover native errors, restart choices, or retry controls. }
    EndPreparation(ContinueInstall);
  end;
end;
