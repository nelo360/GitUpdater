; Instalador de GitUpdater (Inno Setup 6). Lo genera publicar.ps1, que pasa la versión y la carpeta de salida:
;   ISCC.exe /DVersion=0.1.14 /DDist=C:\ruta\dist instalador\GitUpdater.iss
; Instala solo para el usuario actual: no pide permisos de administrador.

#ifndef Version
  #define Version "0.1.14"
#endif
#ifndef Dist
  #define Dist "..\dist"
#endif

[Setup]
; El AppId identifica la instalación para actualizarla y desinstalarla: no cambiarlo nunca.
AppId={{7B0E6C52-3D8A-4F1E-9C27-5A4D1E8B2F63}
AppName=GitUpdater
AppVersion={#Version}
AppVerName=GitUpdater {#Version}
DefaultDirName={localappdata}\Programs\GitUpdater
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Si la aplicación está abierta la cierra el propio instalador (ver [Code]).
CloseApplications=no
SetupIconFile=..\GitUpdater.App\app.ico
UninstallDisplayIcon={app}\GitUpdater.exe
OutputDir={#Dist}
OutputBaseFilename=GitUpdater-Setup-{#Version}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "escritorio"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Dist}\GitUpdater.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\GitUpdater"; Filename: "{app}\GitUpdater.exe"
Name: "{autodesktop}\GitUpdater"; Filename: "{app}\GitUpdater.exe"; Tasks: escritorio

[Registry]
; El arranque con Windows lo activa la propia aplicación; al desinstalar hay que quitarlo.
; Los ajustes y el historial (%AppData%\GitUpdater) se conservan.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "GitUpdater"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\GitUpdater.exe"; Description: "{cm:LaunchProgram,GitUpdater}"; Flags: nowait postinstall skipifsilent
; El actualizador interno instala en silencio y pide que se vuelva a abrir.
Filename: "{app}\GitUpdater.exe"; Parameters: "--restart"; Flags: nowait; Check: Relaunch

[Code]
function OpenEvent(Access: Cardinal; Inherit: Boolean; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): Boolean;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function Relaunch: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

function IsUpgrade: Boolean;
begin
  Result := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{7B0E6C52-3D8A-4F1E-9C27-5A4D1E8B2F63}_is1');
end;

// Espera hasta que la aplicación suelte su mutex.
function WaitClosed(Seconds: Integer): Boolean;
var
  I: Integer;
begin
  for I := 1 to Seconds * 4 do
  begin
    if not CheckForMutexes('GitUpdater.SingleInstance') then break;
    Sleep(250);
  end;
  Result := not CheckForMutexes('GitUpdater.SingleInstance');
end;

// Primero se le pide que salga. Las versiones anteriores a la 0.1.7 no saben: se pregunta antes de forzar.
function CloseApp: Boolean;
var
  Event: THandle;
  Code: Integer;
begin
  Result := not CheckForMutexes('GitUpdater.SingleInstance');
  if Result then exit;

  Event := OpenEvent($0002, False, 'Local\GitUpdater.Exit');
  if Event <> 0 then
  begin
    SetEvent(Event);
    CloseHandle(Event);
    Result := WaitClosed(10);
    if Result then
    begin
      Sleep(1000); // para que el proceso termine de soltar el .exe
      exit;
    end;
  end;

  if SuppressibleMsgBox('GitUpdater está abierto y hay que cerrarlo para continuar.' + #13#10#13#10 +
      'Si está actualizando repositorios, espera a que termine. ¿Cerrarlo ahora?', mbConfirmation, MB_YESNO, IDYES) <> IDYES then
    exit;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM GitUpdater.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := WaitClosed(5);
  Sleep(1000);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not CloseApp then
    Result := 'GitUpdater sigue abierto. Ciérralo desde el icono de la bandeja (Salir) y vuelve a intentarlo.';
end;

function InitializeUninstall: Boolean;
begin
  Result := CloseApp;
end;

// Al actualizar no se vuelve a preguntar nada: la carpeta y el acceso directo se quedan como estaban.
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := IsUpgrade and ((PageID = wpSelectDir) or (PageID = wpSelectTasks));
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if IsUpgrade and (CurPageID = wpReady) then
  begin
    WizardForm.PageNameLabel.Caption := 'Actualizar GitUpdater';
    WizardForm.PageDescriptionLabel.Caption := 'Ya está instalado en este equipo.';
    WizardForm.ReadyLabel.Caption := 'Se actualizará a la versión {#Version}. Tus ajustes e historial se conservan.';
    WizardForm.ReadyMemo.Visible := False;
    WizardForm.NextButton.Caption := '&Actualizar';
  end;
end;
