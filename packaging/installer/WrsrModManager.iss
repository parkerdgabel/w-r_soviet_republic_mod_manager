; Per-user installer for WRSR Mod Manager (Inno Setup 6.3 or newer).
;
; Built by eng/package.ps1, which passes the values below on the command line:
;   iscc /DAppVersion=0.1.0 /DNumericVersion=0.1.0 /DArch=x64 /DSourceDir=<app folder> /DOutputDir=<folder> /DOutputName=<file name> WrsrModManager.iss
;
; It installs for the current user only and never asks for administrator rights. Uninstalling
; removes the program; the mods, profiles and settings in the data folder are left alone.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef NumericVersion
  #define NumericVersion "0.0.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#ifndef SourceDir
  #error SourceDir is required: the folder that holds the published app.
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif
#ifndef OutputName
  #define OutputName "WrsrModManager-setup"
#endif

#define AppName "WRSR Mod Manager"
#define AppExe "WrsrModManager.exe"
#define AppUrl "https://github.com/parkerdgabel/w-r_soviet_republic_mod_manager"

[Setup]
; Identifies the product for upgrades and uninstalling. Never change it.
AppId={{6F0D6C0E-3B1D-4F5E-9A6C-7C2B6D0B8E41}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=WRSR Mod Manager contributors
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#NumericVersion}
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
MinVersion=10.0.19041
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
OutputDir={#OutputDir}
OutputBaseFilename={#OutputName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ChangesEnvironment=yes
CloseApplications=yes
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "addtopath"; Description: "Add the wrmm command-line tool to my PATH"; GroupDescription: "Command line:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  EnvironmentKey = 'Environment';

{ The user's own PATH (HKCU), with the install folder added or removed. The machine PATH is
  never touched. }

function PathHas(Paths, Dir: string): Boolean;
begin
  Result := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Paths) + ';') > 0;
end;

procedure AddToUserPath(Dir: string);
var
  Paths: string;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, EnvironmentKey, 'Path', Paths) then
    Paths := '';
  if PathHas(Paths, Dir) then
    exit;
  { Keep the value's own style, so that removing the entry later gives back exactly what was there. }
  if Paths = '' then
    Paths := Dir
  else if Paths[Length(Paths)] = ';' then
    Paths := Paths + Dir + ';'
  else
    Paths := Paths + ';' + Dir;
  RegWriteExpandStringValue(HKEY_CURRENT_USER, EnvironmentKey, 'Path', Paths);
end;

procedure RemoveFromUserPath(Dir: string);
var
  Paths, Upper, Entry: string;
  Position: Integer;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, EnvironmentKey, 'Path', Paths) then
    exit;
  Upper := Uppercase(Paths);
  Entry := Uppercase(Dir);
  Position := Pos(';' + Entry + ';', Upper);
  if Upper = Entry then
    Paths := ''
  else if Pos(Entry + ';', Upper) = 1 then
    Delete(Paths, 1, Length(Entry) + 1)
  else if Position > 0 then
    Delete(Paths, Position, Length(Entry) + 1)
  else if (Length(Upper) > Length(Entry)) and (Copy(Upper, Length(Upper) - Length(Entry), Length(Entry) + 1) = ';' + Entry) then
    Delete(Paths, Length(Paths) - Length(Entry), Length(Entry) + 1)
  else
    exit;
  RegWriteExpandStringValue(HKEY_CURRENT_USER, EnvironmentKey, 'Path', Paths);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if WizardIsTaskSelected('addtopath') then
      AddToUserPath(ExpandConstant('{app}'))
    else
      RemoveFromUserPath(ExpandConstant('{app}'));
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataFolder: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RemoveFromUserPath(ExpandConstant('{app}'));
    DataFolder := ExpandConstant('{localappdata}\WrsrModManager');
    if DirExists(DataFolder) and not UninstallSilent then
      MsgBox('Your mods, profiles and settings were kept in:' + #13#10#13#10 + DataFolder + #13#10#13#10 +
        'Mods that are still enabled in the game link into that folder. Delete it only if you no longer want them.',
        mbInformation, MB_OK);
  end;
end;
