; Inno Setup script for Silex. Build with scripts\build-installer.ps1.
#define AppName "Silex"
#define AppVersion "1.5.0"
#define AppExe "Silex.exe"

[Setup]
; Same AppId as Notchify (the old name, up to 1.4.2): Silex replaces it as one installed app.
AppId={{6F3C2A8E-5D1B-4C7A-9E2F-0B4D8A1C3E57}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Silex
DefaultDirName={localappdata}\Programs\{#AppName}
; Install into ...\Programs\Silex even when updating an old Notchify install.
UsePreviousAppDir=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Per-user install: no administrator prompt.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts\installer
OutputBaseFilename=Silex-Setup-{#AppVersion}
SetupIconFile=..\src\Silex.App\Assets\silex.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Iniciar o Silex com o Windows"; GroupDescription: "Opções:"
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; GroupDescription: "Opções:"; Flags: unchecked

[InstallDelete]
; Leftovers of the old name (Notchify): program folder and shortcuts.
Type: filesandordirs; Name: "{localappdata}\Programs\Notchify"
Type: files; Name: "{userprograms}\Notchify.lnk"
Type: files; Name: "{userdesktop}\Notchify.lnk"

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Silex"; \
    ValueData: """{app}\{#AppExe}"" --autostart"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "Abrir o Silex agora"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/C taskkill /IM {#AppExe} /F"; Flags: runhidden; RunOnceId: "KillSilex"

[UninstallDelete]
; Settings and notes in %APPDATA%\Silex are kept on purpose (user data).
Type: filesandordirs; Name: "{app}"

[Code]
{ Updating from Notchify: close it and drop its start-with-Windows entry before installing. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{cmd}'), '/C taskkill /IM Notchify.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Notchify');
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Silex');
end;
