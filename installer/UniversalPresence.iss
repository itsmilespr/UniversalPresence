#define MyAppName "Universal Presence"
#define MyAppVersion "1.13.0"
#define MyAppPublisher "itsmilespr"
#define MyAppURL "https://github.com/itsmilespr/UniversalPresence"
#define MyAppExeName "UniversalPresence.exe"

; Carpeta del .exe publicado. En CI se pasa con /DBuildDir=..\dist.
#ifndef BuildDir
  #define BuildDir "..\publish"
#endif

[Setup]
AppId={{8F2A9C1D-4B6E-4F2A-9C1D-4B6E4F2A9C1D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
; Sin administrador: el README promete que la app no lo necesita y el instalador
; tampoco debe pedirlo para escribir en Program Files.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\publish-installer
OutputBaseFilename=UniversalPresence-Setup
Compression=lzma
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; La app vive en la bandeja y no tiene ventana principal, así que Restart Manager no
; puede cerrarla: el cierre se hace con taskkill antes de copiar (ver [Code]).
CloseApplications=no
RestartApplications=no
SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "{cm:AutoStartProgram,{#MyAppName}}"; GroupDescription: "{cm:AutoStartProgramGroupDescription}"; Flags: unchecked

[Files]
Source: "{#BuildDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "UniversalPresence"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  // Sin ventana principal, WM_CLOSE no llega: se termina el proceso para poder
  // reemplazar el .exe. Si no está en marcha, taskkill devuelve error y se ignora.
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM UniversalPresence.exe', '',
    SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := '';
end;
