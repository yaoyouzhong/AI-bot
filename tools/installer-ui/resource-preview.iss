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
LicenseFile={#ProjectRoot}\LICENSE
UsePreviousAppDir=no
UsePreviousLanguage=no
LanguageDetectionMethod=none
ShowLanguageDialog=yes
#include "{#ProjectRoot}\windows-app\installer\language_selection.iss"

[Code]
var Report: TStringList; OutputDirectory: String; Failed: Boolean;
function PrintWindow(Window, DC: THandle; Flags: Cardinal): BOOL;
  external 'PrintWindow@user32.dll stdcall';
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
      Bitmap.Canvas.Font.Assign(ButtonControl.Font);
      if Bitmap.Canvas.TextWidth(ButtonControl.Caption) + 10 > ButtonControl.Width then
        Fail('Clipped preview button: ' + ButtonControl.Caption);
    end;
  finally Bitmap.Free; end;
end;
procedure Capture(Name: String);
var Bitmap: TBitmap;
begin
  WizardForm.Show; WizardForm.Repaint; WizardForm.Update;
  Bitmap := TBitmap.Create;
  try
    Bitmap.Width := WizardForm.Width; Bitmap.Height := WizardForm.Height;
    if not PrintWindow(WizardForm.Handle, Bitmap.Canvas.Handle, 2) then RaiseException('Native preview capture failed');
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
  WizardForm.BackButton.Visible := True;
  CheckLabel(WizardForm.PageNameLabel, Name + '.title');
  CheckLabel(WizardForm.PageDescriptionLabel, Name + '.subtitle');
  CheckLabel(Page.MsgLabel, Name + '.body');
  Capture(Name);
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
    WizardForm.SizeAndCenterOnShow := False; WizardForm.Left := -20000; WizardForm.Top := -20000;
    WizardForm.BackButton.Visible := False;
    CheckLabel(WizardForm.WelcomeLabel1, 'welcome.title');CheckLabel(WizardForm.WelcomeLabel2, 'welcome.body');
    Capture('welcome');
    WizardForm.OuterNotebook.ActivePage := WizardForm.InnerPage;
    WizardForm.InnerNotebook.ActivePage := WizardForm.LicensePage;
    WizardForm.MainPanel.Visible := True; WizardForm.BackButton.Visible := True;
    WizardForm.PageNameLabel.Caption := SetupMessage(msgWizardLicense);
    WizardForm.PageDescriptionLabel.Caption := SetupMessage(msgLicenseLabel);
    CheckLabel(WizardForm.LicenseLabel1, 'license.body');Capture('license');
    ShowMessagePage('dependencies',CustomMessage('DependencyTitle'),CustomMessage('DependencySubtitle'),
      CustomMessage('DesktopMissing') + #13#10#13#10 + CustomMessage('WebViewMissing') + #13#10#13#10 + CustomMessage('DependencyConsent'));
    ShowMessagePage('unlock-incomplete',CustomMessage('UnlockIncompleteTitle'),SetupMessage(msgInformationTitle),CustomMessage('UnlockIncompleteBody'));
    ShowMessagePage('failure',CustomMessage('DownloadTitle'),SetupMessage(msgErrorTitle),CustomMessage('DesktopHashFailed') + #13#10#13#10 + CustomMessage('DirectoryCheckFailed'));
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
