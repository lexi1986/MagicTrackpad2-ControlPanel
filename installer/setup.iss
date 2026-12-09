; Installer for the Magic Trackpad 2 driver and control panel.
; Build with build-installer.ps1, which publishes the app, unpacks the driver and passes
; AppVersion, AppDir and DriverDir to the compiler.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef AppDir
  #error AppDir is not defined; run build-installer.ps1
#endif
#ifndef DriverDir
  #error DriverDir is not defined; run build-installer.ps1
#endif

#define AppName "Magic Trackpad 2 Control Panel"
#define AppExe "AmtPtpControlPanel.WinUI3.exe"

[Setup]
AppId={{6F1D6B0A-3C2E-4E8B-9A57-2D8C1F4B7E31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=MagicTrackpad2ForWindows contributors
AppPublisherURL=https://github.com/vitoplantamura/MagicTrackpad2ForWindows
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
LicenseFile=..\LICENSE
SetupIconFile=..\AmtPtpControlPanel.WinUI3\Resources\Trackpad.ico
WizardStyle=modern
; Drawn by make-wizard-image.py.
WizardImageFile=images\wizard-*.bmp
WizardSmallImageFile=images\small-*.bmp
OutputDir=output
OutputBaseFilename=MagicTrackpad2-Setup-{#AppVersion}-x64
Compression=lzma2/ultra64
SolidCompression=yes
; The driver package is AMD64 only, and signed for Windows 11.
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
PrivilegesRequired=admin
CloseApplications=yes
RestartApplications=no
; Autostart is a per-user setting of the app; it goes to the user who runs setup.
UsedUserAreasWarning=no
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}

[Languages]
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
nl.TaskAutostart=Starten met Windows (verborgen in het systeemvak)
en.TaskAutostart=Start with Windows (hidden in the notification area)
nl.InstallingDriver=Driver installeren...
en.InstallingDriver=Installing the driver...
nl.DriverFailed=De driver kon niet worden geïnstalleerd (pnputil-code %1). Het configuratiescherm is wel geïnstalleerd. Zie de log in %2.
en.DriverFailed=The driver could not be installed (pnputil code %1). The control panel was installed. See the log in %2.
nl.RemoveDriver=Ook de Magic Trackpad-driver verwijderen?%n%nKies Nee als je de trackpad zonder dit configuratiescherm wilt blijven gebruiken.
en.RemoveDriver=Also remove the Magic Trackpad driver?%n%nChoose No to keep using the trackpad without this control panel.
nl.Launch=Configuratiescherm openen
en.Launch=Open the control panel

[Tasks]
Name: "autostart"; Description: "{cm:TaskAutostart}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#AppDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#DriverDir}\*"; DestDir: "{app}\driver"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Same value the app writes for "Start with Windows".
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AmtPtpControlPanel"; ValueData: """{app}\{#AppExe}"" --tray"; Tasks: autostart; Check: ShouldWriteAutostart; Flags: uninsdeletevalue

[Run]
; Not after a silent install: that may run as SYSTEM (Intune), and the app belongs in the
; user's session. It starts at the next sign-in instead.
Filename: "{app}\{#AppExe}"; Description: "{cm:Launch}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM {#AppExe} /F"; Flags: runhidden; RunOnceId: "StopApp"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\driver"

[Code]
const
  // pnputil: 0 = done, 3010 = done, restart needed, 259 = nothing to do (already installed).
  ERROR_SUCCESS_REBOOT_REQUIRED = 3010;
  ERROR_NO_MORE_ITEMS = 259;

  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'AmtPtpControlPanel';

var
  DriverNeedsRestart: Boolean;
  WasInstalled: Boolean;

// Checked before anything is written: during the install the key is already there.
function InitializeSetup(): Boolean;
begin
  WasInstalled := RegKeyExists(HKLM64,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F1D6B0A-3C2E-4E8B-9A57-2D8C1F4B7E31}_is1');
  Result := True;
end;

function IsUpgrade(): Boolean;
begin
  Result := WasInstalled;
end;

// Writes the autostart value only where it means something:
// - not as SYSTEM (a silent Intune install): SYSTEM never signs in;
// - on an upgrade only if it is still on: the user may have turned it off in the app,
//   and the remembered task must not turn it back on.
function ShouldWriteAutostart(): Boolean;
var
  User: String;
begin
  User := Uppercase(GetUserNameString());
  if (User = 'SYSTEM') or (Copy(User, Length(User), 1) = '$') then
  begin
    Result := False;
    Exit;
  end;
  if IsUpgrade() then
    Result := RegValueExists(HKCU, RunKey, RunValue)
  else
    Result := True;
end;

procedure StopRunningApp();
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM {#AppExe} /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp();
  Result := '';
end;

procedure InstallDriver();
var
  Code: Integer;
  Log: String;
begin
  Log := ExpandConstant('{app}\driver\pnputil-install.log');
  WizardForm.StatusLabel.Caption := CustomMessage('InstallingDriver');
  Exec(ExpandConstant('{cmd}'),
    '/c ""' + ExpandConstant('{sys}\pnputil.exe') + '" /add-driver "' + ExpandConstant('{app}\driver\AmtPtpDevice.inf') + '" /install > "' + Log + '" 2>&1"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
  if Code = ERROR_SUCCESS_REBOOT_REQUIRED then
    DriverNeedsRestart := True
  else if (Code <> 0) and (Code <> ERROR_NO_MORE_ITEMS) then
    SuppressibleMsgBox(FmtMessage(CustomMessage('DriverFailed'), [IntToStr(Code), Log]), mbError, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    InstallDriver();
end;

function NeedRestart(): Boolean;
begin
  Result := DriverNeedsRestart;
end;

// Finds the published names (oemNN.inf) of AmtPtpDevice.inf in the driver store; there is
// one per installed version. Reads the pnputil output by value, not by label, as the labels
// are translated.
function FindDriverPackages(): TArrayOfString;
var
  Lines: TArrayOfString;
  Tmp, Value, Last: String;
  I, Code, P, N: Integer;
begin
  SetArrayLength(Result, 0);
  Tmp := ExpandConstant('{tmp}\drivers.txt');
  Exec(ExpandConstant('{cmd}'), '/c ""' + ExpandConstant('{sys}\pnputil.exe') + '" /enum-drivers > "' + Tmp + '""',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
  if not LoadStringsFromFile(Tmp, Lines) then
    Exit;
  Last := '';
  N := 0;
  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    P := Pos(':', Lines[I]);
    if P = 0 then
      Continue;
    Value := Lowercase(Trim(Copy(Lines[I], P + 1, Length(Lines[I]))));
    if (Copy(Value, 1, 3) = 'oem') and (Copy(Value, Length(Value) - 3, 4) = '.inf') then
      Last := Value
    else if (Value = 'amtptpdevice.inf') and (Last <> '') then
    begin
      SetArrayLength(Result, N + 1);
      Result[N] := Last;
      N := N + 1;
      Last := '';
    end;
  end;
end;

// "Start with Windows" switched on in the app (not by setup) is not in the uninstall log.
procedure RemoveAutostart();
var
  Value: String;
begin
  if RegQueryStringValue(HKCU, RunKey, RunValue, Value) then
    if Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Value)) > 0 then
      RegDeleteValue(HKCU, RunKey, RunValue);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Packages: TArrayOfString;
  I, Code: Integer;
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  StopRunningApp();
  RemoveAutostart();
  // Silent uninstall keeps the driver (default answer No).
  if SuppressibleMsgBox(CustomMessage('RemoveDriver'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then
    Exit;
  Packages := FindDriverPackages();
  for I := 0 to GetArrayLength(Packages) - 1 do
    Exec(ExpandConstant('{sys}\pnputil.exe'), '/delete-driver ' + Packages[I] + ' /uninstall /force', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;
