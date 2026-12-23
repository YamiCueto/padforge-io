#ifndef AppVersion
  #define AppVersion "1.0.0-beta.1"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

[Setup]
AppId={{8F9D4C21-6B7E-4B8F-9E2A-4D1F7A3C92E1}
AppName=PADFORGE
AppVersion={#AppVersion}
AppVerName=PADFORGE {#AppVersion}
AppPublisher=PADFORGE-IO
DefaultDirName={autopf}\PADFORGE
DefaultGroupName=PADFORGE
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
OutputDir={#OutputDir}
OutputBaseFilename=PADFORGE-Setup-{#AppVersion}-x64
SetupIconFile=..\src\PadForge.Desktop\Assets\padforge.ico
UninstallDisplayIcon={app}\PadForge.Desktop.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no
LicenseFile=..\THIRD-PARTY-NOTICES.md

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear acceso directo en el escritorio"; GroupDescription: "Accesos directos:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\PADFORGE"; Filename: "{app}\PadForge.Desktop.exe"
Name: "{autodesktop}\PADFORGE"; Filename: "{app}\PadForge.Desktop.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PadForge.Desktop.exe"; Description: "Iniciar PADFORGE (como usuario estándar)"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
const
  SingleInstanceMutex = 'Local\PADFORGE-IO-SingleInstance';
  ViGEmBusDriverPath = 'System32\drivers\ViGEmBus.sys';
  HidHideCliPath = 'C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe';
  GameInputDllPath = 'System32\GameInputRedist.dll';

function IsPadForgeRunning(): Boolean;
begin
  Result := CheckForMutexes(SingleInstanceMutex);
end;

function HasPendingRecoveryRecord(): Boolean;
var
  RecoveryPath: string;
begin
  RecoveryPath := ExpandConstant('{localappdata}\PADFORGE-IO\isolation-recovery.json');
  Result := FileExists(RecoveryPath);
end;

function IsHidHideCloakOn(): Boolean;
var
  ResultCode: Integer;
  TempFile: string;
  Content: AnsiString;
begin
  Result := False;
  if not FileExists(HidHideCliPath) then
    Exit;

  TempFile := ExpandConstant('{tmp}\padforge-hh-state.txt');
  if Exec(ExpandConstant('{cmd}'), '/C ""' + HidHideCliPath + '" --cloak-state > "' + TempFile + '" < NUL"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    if LoadStringFromFile(TempFile, Content) then
      Result := Pos('--cloak-on', String(Content)) > 0;
  end;
  DeleteFile(TempFile);
end;

function InitializeSetup(): Boolean;
var
  MissingMsg: string;
  HasViGEm, HasGameInput, HasHidHide: Boolean;
begin
  if IsPadForgeRunning() then
  begin
    MsgBox('PADFORGE está en ejecución actualmente. Ciérralo normalmente (sin forzar terminación) antes de instalar o actualizar.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  HasViGEm := FileExists(ExpandConstant('{win}\' + ViGEmBusDriverPath));
  HasGameInput := FileExists(ExpandConstant('{win}\' + GameInputDllPath)) or FileExists(ExpandConstant('{commonpf}\Microsoft GameInput\x64\GameInputRedist.dll'));
  HasHidHide := FileExists(HidHideCliPath);

  MissingMsg := '';
  if not HasViGEm then
    MissingMsg := MissingMsg + '- [OBLIGATORIO para salida virtual Xbox 360] ViGEmBus no detectado.' + #13#10 + '  Descarga oficial: https://github.com/nefarius/ViGEmBus/releases' + #13#10#13#10;
  if not HasGameInput then
    MissingMsg := MissingMsg + '- [RECOMENDADO para captura GameInput v4] Microsoft GameInput no detectado.' + #13#10 + '  Información oficial: https://learn.microsoft.com/en-us/gaming/gdk/' + #13#10#13#10;
  if not HasHidHide then
    MissingMsg := MissingMsg + '- [OPCIONAL para evitar entradas duplicadas] HidHide no detectado.' + #13#10 + '  Descarga oficial: https://github.com/nefarius/HidHide/releases' + #13#10#13#10;

  if MissingMsg <> '' then
    MsgBox('Estado de requisitos externos (este instalador NO instala ni modifica drivers):' + #13#10#13#10 + MissingMsg + 'Puedes continuar la instalación y configurar los componentes externos manualmente.', mbInformation, MB_OK);

  Result := True;
end;

function InitializeUninstall(): Boolean;
begin
  if IsPadForgeRunning() then
  begin
    MsgBox('PADFORGE está en ejecución. Ciérralo y restaura tus dispositivos antes de desinstalar.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if HasPendingRecoveryRecord() then
  begin
    MsgBox('Se detectó un registro de recuperación pendiente en %LOCALAPPDATA%\PADFORGE-IO\isolation-recovery.json.' + #13#10 + 'Abre PADFORGE, recupera o restaura HidHide y vuelve a intentar la desinstalación.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if IsHidHideCloakOn() then
  begin
    MsgBox('HidHide tiene el ocultamiento activo (--cloak-on) a nivel de equipo.' + #13#10 + 'Por seguridad, desactiva o revisa el aislamiento en HidHide/PADFORGE antes de desinstalar.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  MsgBox('Los perfiles, registros y configuraciones de usuario en %LOCALAPPDATA%\PADFORGE-IO\ y los drivers externos (ViGEmBus, HidHide, GameInput) NO serán eliminados.', mbInformation, MB_OK);
  Result := True;
end;
