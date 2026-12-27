; Xuthenticator installer script for Inno Setup 6.7+
; Build with build\build-release.ps1 or:
;   ISCC.exe /DAppVersion=1.4.0 /DSourceDir=<publish dir> /DOutputDir=<output dir> installer\Xuthenticator.iss

#ifndef AppVersion
  #define AppVersion "1.4.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

#define AppName "Xuthenticator"
#define AppPublisher "Xuthenticator"
#define AppURL "https://github.com/MRXXXGMRYT/Xuthenticator"
#define AppExeName "Xuthenticator.exe"
#define AppMutexName "Xuthenticator.SingleInstance"

[Setup]
; Unique application id. Do not change between versions: it ties upgrades and uninstall info together.
AppId={{8B5D16FD-AF07-4927-8521-7AA2C8703DAD}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
VersionInfoCopyright=Copyright (C) 2026 Xuthenticator contributors

; Per-user install, no administrator rights needed.
DefaultDirName={localappdata}\Programs\Xuthenticator
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

OutputDir={#OutputDir}
OutputBaseFilename=Xuthenticator-Setup-{#AppVersion}
SetupIconFile=..\src\Xuthenticator.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startup"; Description: "Start Xuthenticator automatically when I sign in to Windows (runs minimized in the system tray)"; GroupDescription: "Startup:"; Flags: unchecked

[Files]
; The publish folder already contains LICENSE and THIRD_PARTY_NOTICES.md next to the app.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; Top-level Start Menu shortcuts in {userprograms} (not inside a {group} folder), so they show up directly
; in the Windows Start Menu app list and search results.
Name: "{userprograms}\Xuthenticator"; Filename: "{app}\{#AppExeName}"; Comment: "Open Xuthenticator"
Name: "{userprograms}\Uninstall Xuthenticator"; Filename: "{uninstallexe}"; Comment: "Remove Xuthenticator from this PC"
Name: "{userdesktop}\Xuthenticator"; Filename: "{app}\{#AppExeName}"; Comment: "Open Xuthenticator"; Tasks: desktopicon

[Registry]
; Optional launch-at-sign-in. Same value name and command line the app's Settings page manages.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Xuthenticator"; ValueData: """{app}\{#AppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(AppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
; In-app updates pass /RELAUNCH=normal or /RELAUNCH=minimized so the app reopens after a silent upgrade.
Filename: "{app}\{#AppExeName}"; Parameters: "--minimized"; Flags: nowait; Check: ShouldRelaunchMinimized
Filename: "{app}\{#AppExeName}"; Flags: nowait; Check: ShouldRelaunchNormal

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

var
  RelaunchMode: String;

function InitializeSetup(): Boolean;
begin
  RelaunchMode := Lowercase(ExpandConstant('{param:RELAUNCH|}'));
  Result := True;
end;

function ShouldRelaunchNormal(): Boolean;
begin
  Result := RelaunchMode = 'normal';
end;

function ShouldRelaunchMinimized(): Boolean;
begin
  Result := RelaunchMode = 'minimized';
end;

{ Asks a running Xuthenticator instance to exit cleanly (right-click tray > Quit is the manual equivalent).
  Returns True when no instance is holding the single-instance mutex any more. }
function StopRunningInstance(): Boolean;
var
  ExePath: String;
  ResultCode: Integer;
  I: Integer;
begin
  Result := True;
  if not CheckForMutexes('{#AppMutexName}') then
    Exit;

  ExePath := ExpandConstant('{app}\{#AppExeName}');
  if FileExists(ExePath) then
    Exec(ExePath, '--quit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

  for I := 1 to 80 do
  begin
    if not CheckForMutexes('{#AppMutexName}') then
      Exit;
    Sleep(100);
  end;

  Result := not CheckForMutexes('{#AppMutexName}');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not StopRunningInstance() then
    Result := 'Xuthenticator is still running. Quit it from the system tray (right-click the shield icon, then choose "Quit Xuthenticator") and run Setup again.';
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  if not StopRunningInstance() then
  begin
    MsgBox('Xuthenticator is still running. Quit it from the system tray (right-click the shield icon, then choose "Quit Xuthenticator") and run the uninstaller again.', mbError, MB_OK);
    Result := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { Remove the startup entry even if it was enabled later from the app's Settings page.
    The encrypted vault in %LOCALAPPDATA%\Xuthenticator is intentionally left untouched. }
  if CurUninstallStep = usUninstall then
    RegDeleteValue(HKCU, RunKey, 'Xuthenticator');
end;
