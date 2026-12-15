; Test-only native VCL resource preview. It has no installation action sections.
[Setup]
AppId=AI-bot-resource-preview-{#ProbeId}
AppName=AI-bot
AppVersion=0.0.0
SourceDir={#ProjectRoot}\windows-app\installer
OutputDir={#ProbeOutput}
OutputBaseFilename=installer-resource-preview
DefaultDirName={tmp}\AI-bot-resource-preview-never-install
CreateAppDir=no
Uninstallable=no
CreateUninstallRegKey=no
PrivilegesRequired=lowest
DisableWelcomePage=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableStartupPrompt=yes
WizardStyle=modern
WizardSizePercent=115,100
UsePreviousAppDir=no
UsePreviousLanguage=no
LanguageDetectionMethod=none
ShowLanguageDialog=yes
#include ProjectRoot + "\windows-app\installer\language_selection.iss"

[Code]
var Report: TStringList; OutputDirectory: String; Failed: Boolean;
    OriginalHeight, ExpectedTrim, TaskHeight: Integer;
    OuterRect, ProgressRect: String;
    TrackHandle: THandle;
    InstallationExitCode: Integer;
    InstallationCompleted, RuntimeRestartRequired, UnlockSetupDeferred, UnlockSetupIncomplete: Boolean;
function ProbeDpi(Window: THandle): Cardinal;
  external 'GetDpiForWindow@user32.dll stdcall';
function ProbeWindowRect(Window: THandle; var Bounds: TRect): BOOL;
  external 'GetWindowRect@user32.dll stdcall';
function ScreenRect(Window: THandle): String;
var R: TRect;
begin
  if not ProbeWindowRect(Window, R) then RaiseException('Cannot read screen rectangle');
  Result := IntToStr(R.Left) + ',' + IntToStr(R.Top) + ',' +
    IntToStr(R.Right) + ',' + IntToStr(R.Bottom);
end;
function BitBlt(Destination: THandle; X, Y, Width, Height: Integer; Source: THandle; SourceX, SourceY: Integer; RasterOperation: Cardinal): BOOL;
  external 'BitBlt@gdi32.dll stdcall';
function GetDC(Window: THandle): THandle;
  external 'GetDC@user32.dll stdcall';
function ReleaseDC(Window, DC: THandle): Integer;
  external 'ReleaseDC@user32.dll stdcall';
function SelectObject(DC, ObjectHandle: THandle): THandle;
  external 'SelectObject@gdi32.dll stdcall';
function DrawText(DC: THandle; Text: String; Count: Integer; var Bounds: TRect; Flags: Cardinal): Integer;
  external 'DrawTextW@user32.dll stdcall';

function Escaped(S: String): String;
begin
  StringChangeEx(S, '\', '\\', True); StringChangeEx(S, '"', '\"', True);
  StringChangeEx(S, #13, '\r', True); StringChangeEx(S, #10, '\n', True);
  StringChangeEx(S, #9, '\t', True); Result := S;
end;
procedure RecordValue(Key, Value: String);
begin Report.Add(Key + '=' + Escaped(Value)); end;
procedure Fail(Reason: String);
begin Failed := True; RecordValue('failure.' + IntToStr(Report.Count), Reason); end;
procedure CheckLabel(LabelControl: TNewStaticText; Key: String);
var DC, Previous: THandle; Bounds: TRect; Required: Integer;
begin
  DC := GetDC(LabelControl.Parent.Handle);
  try
    Previous := SelectObject(DC, LabelControl.Font.Handle);
    try
      Bounds.Left := 0; Bounds.Top := 0; Bounds.Right := LabelControl.Width; Bounds.Bottom := 0;
      DrawText(DC, LabelControl.Caption, Length(LabelControl.Caption), Bounds, 1024 + 16 + 2048);
      Required := Bounds.Bottom;
    finally SelectObject(DC, Previous); end;
  finally ReleaseDC(LabelControl.Parent.Handle, DC); end;
  RecordValue('geometry.' + Key, IntToStr(LabelControl.Width) + ',' + IntToStr(LabelControl.Height) + ',' + IntToStr(Required));
  if Required > LabelControl.Height + 2 then Fail('Clipped preview label: ' + Key);
end;
procedure CheckButtons;
var Bitmap: TBitmap; Index: Integer; ButtonControl: TNewButton;
begin
  Bitmap := TBitmap.Create;
  try
    for Index := 0 to 2 do begin
      case Index of
        0: ButtonControl := WizardForm.BackButton;
        1: ButtonControl := WizardForm.NextButton;
        2: ButtonControl := WizardForm.CancelButton;
      end;
      if ButtonControl.Visible and ((ButtonControl.Top < 0) or
          (ButtonControl.Top + ButtonControl.Height > WizardForm.ClientHeight)) then
        Fail('Button outside compact window');
      if ButtonControl.Caption = '*' then Fail('Uninitialized native button');
      Bitmap.Canvas.Font.Assign(ButtonControl.Font);
      if Bitmap.Canvas.TextWidth(ButtonControl.Caption) + 10 > ButtonControl.Width then
        Fail('Clipped preview button: ' + ButtonControl.Caption);
    end;
  finally Bitmap.Free; end;
end;
procedure Capture(Name: String);
var Bitmap: TBitmap; Source: THandle; Bounds: String;
begin
  WizardForm.Show; WizardForm.Repaint; WizardForm.Update;
  RecordValue('geometry.shown.' + Name, IntToStr(WizardForm.ClientHeight));
  Bounds := ScreenRect(WizardForm.Handle);
  RecordValue('outer.' + Name, Bounds);
  if OuterRect = '' then begin
    OuterRect := Bounds;
    RecordValue('geometry.dpi', IntToStr(ProbeDpi(WizardForm.Handle)));
  end;
  if Bounds <> OuterRect then Fail('Outer rectangle changed: ' + Name);
  if not WizardForm.Visible or (ExpectedTrim < ScaleY(32)) or
     (WizardForm.ClientHeight <> OriginalHeight - ExpectedTrim) or
     (WizardForm.PreparingPage.ClientHeight < ScaleY(148) - 1) then
    Fail('Compact height after Show: ' + Name);
  Bitmap := TBitmap.Create;
  try
    Bitmap.Width := WizardForm.ClientWidth; Bitmap.Height := WizardForm.ClientHeight;
    { The isolated CI desktop displays only this action-free preview. Capture
      the actual native client pixels; no reconstructed/composited controls. }
    Source := GetDC(WizardForm.Handle);
    try
      if not BitBlt(Bitmap.Canvas.Handle, 0, 0, Bitmap.Width, Bitmap.Height, Source, 0, 0, $00CC0020) then
        RaiseException('Native client capture failed');
    finally ReleaseDC(WizardForm.Handle, Source); end;
    Bitmap.SaveToFile(OutputDirectory + '\' + ActiveLanguage + '-' + Name + '.bmp');
    CheckButtons;
  finally Bitmap.Free; end;
end;
procedure ShowMessagePage(Name, Title, Subtitle, Body: String);
var Page: TOutputMsgWizardPage;
begin
  Page := CreateOutputMsgPage(wpWelcome, Title, Subtitle, Body);
  WizardForm.OuterNotebook.ActivePage := WizardForm.InnerPage;
  WizardForm.InnerNotebook.ActivePage := Page.Surface;
  WizardForm.MainPanel.Visible := True;
  WizardForm.PageNameLabel.Caption := Title; WizardForm.PageDescriptionLabel.Caption := Subtitle;
  WizardForm.BackButton.Visible := True;WizardForm.NextButton.Visible := True;
  CheckLabel(WizardForm.PageNameLabel, Name + '.title');
  CheckLabel(WizardForm.PageDescriptionLabel, Name + '.subtitle');
  CheckLabel(Page.MsgLabel, Name + '.body');
  Capture(Name);
end;
procedure ShowFinished(Name, Title, Body: String);
begin
  WizardForm.OuterNotebook.ActivePage := WizardForm.FinishedPage;
  WizardForm.MainPanel.Visible := False; WizardForm.BackButton.Visible := False;
  WizardForm.CancelButton.Visible := False;
  WizardForm.NextButton.Caption := SetupMessage(msgButtonFinish);
  WizardForm.YesRadio.Visible := False; WizardForm.NoRadio.Visible := False;
  WizardForm.FinishedLabel.Height := WizardForm.FinishedPage.Height - WizardForm.FinishedLabel.Top - ScaleY(16);
  WizardForm.FinishedHeadingLabel.Caption := Title; WizardForm.FinishedLabel.Caption := Body;
  CheckLabel(WizardForm.FinishedHeadingLabel,Name + '.title');CheckLabel(WizardForm.FinishedLabel,Name + '.body');
  Capture(Name);
  WizardForm.CancelButton.Visible := True;WizardForm.NextButton.Caption := SetupMessage(msgButtonNext);
end;
;@@FRAME@@
function BrandFile: String;
begin
  Result := '{#ProjectRoot}\windows-app\AIBotBridge\Assets\app-icon.ico';
end;
;@@PREPARATION@@
procedure CheckOutcome(Success: Boolean);
var Name, Title, Body: String;
begin
  { Directly exercise the production completion branch with no installation. }
  InstallationCompleted := Success;
  InstallationExitCode := 0;
  Title := SetupMessage(msgFinishedHeadingLabel);
  Body := SetupMessage(msgFinishedLabel);
  WizardForm.FinishedHeadingLabel.Caption := Title;
  WizardForm.FinishedLabel.Caption := Body;
  if Success then Name := 'finished'
  else begin
    Name := 'install-failed';
    InstallationExitCode := 1;
    Title := CustomMessage('InstallFailedTitle');
    Body := CustomMessage('InstallFailedBody');
  end;
  PreviewPageChanged(wpFinished);
  if TaskActive or TaskProgress.Visible or
     (WizardForm.FinishedHeadingLabel.Caption <> Title) or
     (WizardForm.FinishedLabel.Caption <> Body) then Fail('Incorrect outcome: ' + Name);
  WizardForm.NextButton.Visible := True;
  ShowFinished(Name, Title, Body);
end;
procedure CheckTask(const Key: String; Detail: TNewStaticText; Bar: TNewProgressBar);
var Imbalance, BarY: Integer; Bounds: String;
begin
  Bounds := ScreenRect(Bar.Handle);
  RecordValue('track.' + Key, Bounds);
  RecordValue('sample.' + Key, IntToStr(Bar.Position) + '/' + IntToStr(Bar.Max));
  if ProgressRect = '' then begin
    ProgressRect := Bounds;
    TrackHandle := Bar.Handle;
  end;
  if (not Bar.Showing) or (Bounds <> ProgressRect) or (TrackHandle <> Bar.Handle) or
     (Bar.Parent <> WizardForm.InnerPage) or (Bar.Style <> npbstNormal) then
    Fail('Progress track moved or replaced: ' + Key);
  BarY := Bar.Top - WizardForm.InnerNotebook.Top;
  Imbalance := TaskTitle.Top + BarY + Bar.Height - Detail.Parent.ClientHeight;
  if not TaskActive or WizardForm.MainPanel.Visible or WizardForm.Bevel1.Visible or
     WizardForm.WizardSmallBitmapImage.Visible or not Brand.Visible or
     (Brand.Bitmap.Width = 0) or (Brand.Left + Brand.Width > TaskTitle.Left) or
     (Brand.Top + Brand.Height > Detail.Parent.ClientHeight) or
     not TaskTitle.Visible or (TaskTitle.Caption = '') or
     (TaskTitle.Top + TaskTitle.Height > Detail.Top) or
     not Detail.Visible or (Detail.Caption = '') or (Detail.Left <> TaskTitle.Left) or
     (Bar.Left <> WizardForm.InnerNotebook.Left + Detail.Left) or (Bar.Width <> Detail.Width) or
     (Bar.Left + Bar.Width > WizardForm.InnerNotebook.Left + Detail.Parent.ClientWidth) or
     not Bar.Visible or (BarY < Detail.Top + Detail.Height) or
     (BarY + Bar.Height > Detail.Parent.ClientHeight) or
     (Bar.Height <> ScaleY(5)) or (Imbalance < -1) or (Imbalance > 1) or
     (WizardForm.CancelButton.Enabled <> (Key = 'Installing')) or
     not WizardForm.CancelButton.Visible then Fail('Task layout: ' + Key);
  if Detail = PreparationText then begin
    if Bar.Position <> 0 then Fail('Invented preparation progress');
  end else if (Bar.Max <> 1370) or (Bar.Position <> 863) then
    Fail('Measured progress lost: ' + Key);
  CheckLabel(TaskTitle,'title.' + Key);
  CheckLabel(Detail,'detail.' + Key);
end;
{ Virtual time only. Never signal a process in the preview. }
type TBridgeMessageBuffer = Integer;
var ClockMs, ExitMs, PollsWaiting, SignalCount: Integer;
function CurrentBridgeSid: String;
begin Result := 'S-1-preview'; end;
function BridgeTickCount: Int64;
begin Result := ClockMs; end;
function BridgeMutexExists(Name: String): Boolean;
begin Result := (Pos('.Instance.', Name) > 0) and (ClockMs < ExitMs); end;
function OpenExitEvent(Access: Cardinal; Inherit: Boolean; Name: String): THandle;
begin Result := 1; end;
function SignalExitEvent(Handle: THandle): Boolean;
begin SignalCount := SignalCount + 1; Result := True; end;
procedure CloseKernelHandle(Handle: THandle);
begin end;
procedure AdvanceClock(Ms: Integer);
begin ClockMs := ClockMs + Ms; end;
procedure PeekBridgeMessage(var Buffer: TBridgeMessageBuffer; Window: THandle; First, Last, Flags: Cardinal);
begin
  if (ClockMs < 1500) or (PreparationText.Caption <> CustomMessage('WaitingForBridge')) then
    Fail('Unexpected wait caption or timing');
  PollsWaiting := PollsWaiting + 1;
end;
;@@WAIT@@
procedure CheckWait;
var LabelHandle: THandle; Bounds: String;
begin
  LabelHandle := PreparationText.Handle;
  Bounds := ScreenRect(LabelHandle);
  ClockMs := 0; ExitMs := 1499; PollsWaiting := 0; SignalCount := 0;
  if (RequestBridgeShutdown <> 10) or (ClockMs <> 1500) or (PollsWaiting <> 0) or
     (PreparationText.Caption <> CustomMessage('CheckingBridge')) then Fail('Short wait');
  ClockMs := 0; ExitMs := 1699;
  if (RequestBridgeShutdown <> 10) or (ClockMs <> 1700) or (PollsWaiting <> 2) then Fail('Slow exit');
  CheckTask('WaitingForBridge', PreparationText, TaskProgress);
  Capture('prepare-WaitingForBridge');
  if (WizardForm.InnerNotebook.ActivePage <> WizardForm.PreparingPage) or
     (PreparationText.Handle <> LabelHandle) or (ScreenRect(LabelHandle) <> Bounds) then Fail('Wait moved');
  ShowPreparationStatus(CustomMessage('PreparingRecovery'));
  CheckTask('AfterWait', PreparationText, TaskProgress);
  Capture('prepare-AfterWait');
  if (WizardForm.InnerNotebook.ActivePage <> WizardForm.PreparingPage) or
     (PreparationText.Handle <> LabelHandle) or (ScreenRect(LabelHandle) <> Bounds) or
     (PreparationText.Caption <> CustomMessage('PreparingRecovery')) then Fail('Wait handoff moved');
  ShowPreparationStatus(CustomMessage('CheckingBridge'));
  ClockMs := 0; ExitMs := 46000; PollsWaiting := 0;
  if (RequestBridgeShutdown <> 3) or (ClockMs <> 45000) or (PollsWaiting <> 435) or
     (SignalCount <> 3) then Fail('Timeout contract');
end;
procedure PreviewPreparation(Key: String);
begin
  WizardForm.OuterNotebook.ActivePage := WizardForm.InnerPage;
  WizardForm.InnerNotebook.ActivePage := WizardForm.PreparingPage;
  WizardForm.MainPanel.Visible := True;
  WizardForm.BackButton.Visible := False; WizardForm.NextButton.Visible := False;
  WizardForm.CancelButton.Enabled := False;
  WizardForm.PreparingErrorBitmapImage.Visible := False;
  WizardForm.PreparingLabel.Visible := False;
  WizardForm.PreparingYesRadio.Visible := False; WizardForm.PreparingNoRadio.Visible := False;
  WizardForm.PreparingMemo.Visible := False;
  WizardForm.PageNameLabel.Caption := SetupMessage(msgWizardPreparing);
  WizardForm.PageDescriptionLabel.Caption := SetupMessage(msgPreparingDesc);
  ShowPreparationStatus(CustomMessage(Key));
  CheckTask(Key, PreparationText, TaskProgress);
  Capture('prepare-' + Key);
  if Key = 'CheckingBridge' then CheckWait;
  EndPreparation(False);
  if TaskActive or not WizardForm.MainPanel.Visible or not WizardForm.Bevel1.Visible then Fail('Native frame not restored');
  if TaskProgress.Visible or PreparationText.Visible then Fail('Preparation overlay retained');
  WizardForm.CancelButton.Enabled := True; WizardForm.NextButton.Visible := True;
  if Key = 'PreparingRecovery' then begin
    WizardForm.PreparingErrorBitmapImage.Visible := True;
    WizardForm.PreparingLabel.Caption := CustomMessage('DirectoryCheckFailed') + #13#10 + #13#10 + SetupMessage(msgCannotContinue);
    WizardForm.AdjustLabelHeight(WizardForm.PreparingLabel);
    WizardForm.PreparingLabel.Visible := True;
    CheckLabel(WizardForm.PreparingLabel,'prepare.failure');
    if WizardForm.PreparingLabel.Top + WizardForm.PreparingLabel.Height > WizardForm.PreparingPage.ClientHeight then
      Fail('Preparation failure clipped');
    Capture('prepare-failed');
    { Longer than either individual error. Exercise the actual wrapped label. }
    WizardForm.PreparingLabel.Caption := CustomMessage('DesktopHashFailed') + #13#10 +
      CustomMessage('DirectoryCheckFailed') + #13#10 + #13#10 + SetupMessage(msgCannotContinue);
    WizardForm.AdjustLabelHeight(WizardForm.PreparingLabel);
    CheckLabel(WizardForm.PreparingLabel,'prepare.longFailure');
    if WizardForm.PreparingLabel.Top + WizardForm.PreparingLabel.Height > WizardForm.PreparingPage.ClientHeight then
      Fail('Long failure does not fit');
  end;
end;
procedure ShowStatus(Key: String);
begin
  WizardForm.OuterNotebook.ActivePage := WizardForm.InnerPage;
  WizardForm.InnerNotebook.ActivePage := WizardForm.InstallingPage;
  if not TaskActive then WizardForm.MainPanel.Visible := True;
  WizardForm.BackButton.Visible := False;WizardForm.NextButton.Visible := False;
  WizardForm.PageNameLabel.Caption := SetupMessage(msgWizardInstalling);
  WizardForm.PageDescriptionLabel.Caption := SetupMessage(msgInstallingLabel);
  WizardForm.CancelButton.Enabled := Key = 'Installing';
  if Key = 'Installing' then begin
    { Synthetic progress belongs exclusively to this action-free preview. }
    PreviewPageChanged(wpInstalling);
    CurInstallProgressChanged(0, 0);
    CurInstallProgressChanged(0, 1370);
    if TaskProgress.Position <> 0 then Fail('No initial sample');
    CurInstallProgressChanged(411, 1370);
    if TaskProgress.Position <> 411 then Fail('First copy sample lost');
    CurInstallProgressChanged(863, 1370);
    CurInstallProgressChanged(35, 1370);
    CurInstallProgressChanged(1370, 1370);
    if TaskProgress.Position <> 863 then Fail('Regression or premature completion');
    WizardForm.StatusLabel.Caption := SetupMessage(msgStatusExtractFiles);
    WizardForm.FilenameLabel.Caption := 'AI-bot';
  end else begin
    ShowStartStatus(Key);
    CurInstallProgressChanged(1200, 1370);
    if MeasuringCopy then Fail('Still measuring after file transfer');
  end;
  if WizardForm.FilenameLabel.Visible then Fail('Unexpected filename row');
  if WizardForm.ProgressGauge.Visible then Fail('Duplicate gauge');
  CheckTask(Key, WizardForm.StatusLabel, TaskProgress);
  Capture('status-' + Key);
  WizardForm.CancelButton.Enabled := True;
end;
function NextButtonClick(CurPageID: Integer): Boolean;
begin Result := False; end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin Result := 'RESOURCE_PREVIEW_INSTALLATION_FORBIDDEN'; end;
procedure CurStepChanged(CurStep: TSetupStep);
begin if CurStep = ssInstall then Abort; end;
procedure InitializeWizard;
var Lines: TArrayOfString; Index: Integer;
begin
  OutputDirectory := ExpandConstant('{param:OUTPUT|}');
  if OutputDirectory = '' then Abort;
  Report := TStringList.Create;
  try
    try
    RecordValue('language', ActiveLanguage);
    { The Python driver inserts native SetupMessage/CustomMessage table reads here. }
    ;@@DUMP@@
    OriginalHeight := WizardForm.ClientHeight;
    ExpectedTrim := WizardForm.PreparingPage.ClientHeight - ScaleY(148);
    if ExpectedTrim > ScaleY(68) then ExpectedTrim := ScaleY(68);
    RecordValue('geometry.heightBefore', IntToStr(OriginalHeight));
    RecordValue('geometry.expectedTrim', IntToStr(ExpectedTrim));
    CompactFrame;
    WizardForm.WizardSmallBitmapImage.Visible := False;
    RecordValue('geometry.heightAfter', IntToStr(WizardForm.ClientHeight));
    { Same sizing pass that Setup.MainFunc calls after InitializeWizard. }
    WizardForm.FlipSizeAndCenterIfNeeded(False, nil, False);
    TaskHeight := WizardForm.ClientHeight;
    RecordValue('geometry.taskHeight', IntToStr(TaskHeight));
    RecordValue('geometry.clientWidth', IntToStr(WizardForm.ClientWidth));
    RecordValue('geometry.scaleY100', IntToStr(ScaleY(100)));
    { InitializeWizard precedes Run's first-page button assignment. Use the
      same native SetupMessages; never capture design-time '*' captions. }
    WizardForm.BackButton.Caption := SetupMessage(msgButtonBack);
    WizardForm.NextButton.Caption := SetupMessage(msgButtonNext);
    WizardForm.CancelButton.Caption := SetupMessage(msgButtonCancel);
    WizardForm.OuterNotebook.ActivePage := WizardForm.WelcomePage;
    WizardForm.MainPanel.Visible := False;
    WizardForm.BackButton.Visible := False;
    CheckLabel(WizardForm.WelcomeLabel1, 'welcome.title');CheckLabel(WizardForm.WelcomeLabel2, 'welcome.body');
    Capture('welcome');
    ShowMessagePage('dependencies',CustomMessage('DependencyTitle'),CustomMessage('DependencySubtitle'),
      CustomMessage('DesktopMissing') + #13#10#13#10 + CustomMessage('WebViewMissing') + #13#10#13#10 + CustomMessage('DependencyConsent'));
    PreviewPreparation('CheckingDirectory');PreviewPreparation('CheckingRuntimes');
    PreviewPreparation('InstallingDesktop');PreviewPreparation('InstallingWebView');
    PreviewPreparation('CheckingBridge');PreviewPreparation('PreparingRecovery');
    ShowFinished('restart-required',CustomMessage('InstallRestartTitle'),CustomMessage('InstallRestartBody'));
    ShowFinished('unlock-incomplete',CustomMessage('UnlockIncompleteTitle'),CustomMessage('UnlockIncompleteBody'));
    { Exercise the success hand-off without expanding the frame between phases. }
    WizardForm.OuterNotebook.ActivePage := WizardForm.InnerPage;
    WizardForm.InnerNotebook.ActivePage := WizardForm.PreparingPage;
    WizardForm.PreparingLabel.Visible := False;
    WizardForm.PreparingErrorBitmapImage.Visible := False;
    WizardForm.CancelButton.Enabled := False;
    ShowPreparationStatus(CustomMessage('PreparingRecovery'));
    EndPreparation(True);
    if (not TaskActive) or (WizardForm.ClientHeight <> TaskHeight) or
       (not PreparationText.Visible) or (not TaskProgress.Visible) then Fail('Invalid preparation hand-off');
    ShowStatus('Installing');ShowStatus('ConfiguringUnlock');ShowStatus('StartingBridge');
    ShowStatus('RegisteringBridge');ShowStatus('FinishingSetup');
    CheckOutcome(True);
    { Separate failed completion path. Never use a success title after rollback. }
    ShowStatus('RestoringSetup');
    if TaskTitle.Caption <> CustomMessage('StageRestore') then Fail('Missing rollback title');
    CheckOutcome(False);
    ShowMessagePage('failure',CustomMessage('DownloadTitle'),CustomMessage('DownloadSubtitle'),CustomMessage('DesktopHashFailed') + #13#10#13#10 + CustomMessage('DirectoryCheckFailed'));
    ShowMessagePage('uninstall-resources',SetupMessage(msgUninstallAppTitle),SetupMessage(msgConfirmTitle),
      FmtMessage(SetupMessage(msgConfirmUninstall),['AI-bot']) + #13#10#13#10 + SetupMessage(msgUninstallStatusLabel) + #13#10#13#10 + FmtMessage(SetupMessage(msgUninstalledAll),['AI-bot']));
    except Fail(GetExceptionMessage); end;
    if Failed then RecordValue('result','INSTALLER_LANGUAGE_PREVIEW_FAILED')
    else RecordValue('result','INSTALLER_LANGUAGE_PREVIEW_OK');
    SetArrayLength(Lines, Report.Count);
    for Index := 0 to Report.Count - 1 do Lines[Index] := Report[Index];
    SaveStringsToUTF8File(OutputDirectory + '\' + ActiveLanguage + '-compiled-resources.txt', Lines, False);
  finally Report.Free; end;
  { Ends in InitializeWizard, before any installation preparation or execution. }
  Abort;
end;
