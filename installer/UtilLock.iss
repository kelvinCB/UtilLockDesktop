; Instalador de UtilLock (Inno Setup 6+). Lo compila GitHub Actions: ver .github\workflows\instalador.yml
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{B7C4E2A1-6D3F-4B8E-9C21-5A0F7E3D9B14}
AppName=UtilLock
AppVersion={#AppVersion}
AppPublisher=kelvinCB
AppPublisherURL=https://github.com/kelvinCB/UtilLockDesktop
AppSupportURL=https://github.com/kelvinCB/UtilLockDesktop/issues
AppUpdatesURL=https://github.com/kelvinCB/UtilLockDesktop/releases
VersionInfoVersion={#AppVersion}
; Pantalla de términos que hay que aceptar para continuar.
LicenseFile=terminos.txt
MinVersion=10.0
DefaultDirName={localappdata}\Programs\UtilLockDesktop
DisableProgramGroupPage=yes
DisableWelcomePage=no
; La app se instala para el usuario; solo pide administrador al activar el bloqueo.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\src\UtilLockDesktop\Assets\utillock.ico
UninstallDisplayIcon={app}\UtilLockDesktop.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename=UtilLock-Setup-{#AppVersion}

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\UtilLock"; Filename: "{app}\UtilLockDesktop.exe"
Name: "{autodesktop}\UtilLock"; Filename: "{app}\UtilLockDesktop.exe"; Tasks: desktopicon

[Registry]
; El arranque automático lo crea la app al activar; aquí solo se borra al desinstalar.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "UtilLockDesktop"; ValueType: none; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\UtilLockDesktop.exe"; Description: "Abrir UtilLock"; Flags: nowait postinstall skipifsilent

[Code]
procedure StopApp;
var Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM UtilLockDesktop.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopApp;
  Result := '';
end;

function SystemIsBlocked: Boolean;
var Hosts: AnsiString;
begin
  Result := FileExists(ExpandConstant('{commonappdata}\UtilLockDesktop\applied.json'));
  if (not Result) and LoadStringFromFile(ExpandConstant('{sys}\drivers\etc\hosts'), Hosts) then
    Result := Pos('# >>> UtilLockDesktop', String(Hosts)) > 0;
end;

{ Desinstalar nunca deja el equipo con sitios bloqueados: primero se quita el bloqueo. }
function InitializeUninstall: Boolean;
var Code: Integer;
begin
  Result := True;
  StopApp;
  if SystemIsBlocked then
    if (not ShellExec('runas', ExpandConstant('{app}\UtilLockDesktop.exe'), '--remove', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code)) or (Code <> 0) then
    begin
      SuppressibleMsgBox('No se pudo quitar el bloqueo del sistema, así que UtilLock no se ha desinstalado.', mbError, MB_OK, IDOK);
      Result := False;
    end;
end;
