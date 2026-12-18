; Instalador de GitUpdater (Inno Setup 6). Lo genera publicar.ps1, que pasa la versión y la carpeta de salida:
;   ISCC.exe /DVersion=0.1.6 /DDist=C:\ruta\dist instalador\GitUpdater.iss
; Instala solo para el usuario actual: no pide permisos de administrador.

#ifndef Version
  #define Version "0.1.6"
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
; El mismo mutex que crea la aplicación: si está abierta, pide cerrarla antes de instalar o desinstalar.
AppMutex=GitUpdater.SingleInstance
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
