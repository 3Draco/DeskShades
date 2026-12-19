; Setup für DeskShades (Inno Setup 6). Gebaut von tools\build-installer.ps1, das vorher veröffentlicht:
;   AppVersion  Versionsnummer (aus DeskShades.csproj)
;   PublishDir  Ordner mit dem self-contained Build (inkl. DeskShades.tpp)
;   OutputDir   Zielordner für die Setup-EXE
; Installation pro Benutzer ohne Adminrechte nach %LOCALAPPDATA%\Programs\DeskShades – derselbe Ordner,
; den DeskShades für Autostart erwartet.

#ifndef AppVersion
  #error AppVersion fehlt – bitte über tools\build-installer.ps1 bauen
#endif

#define AppName "DeskShades"
#define AppExe "DeskShades.exe"
#define AppMutex "Local\DeskShades.SingleInstance"

[Setup]
AppId={{6F0C2B7E-5D1A-4C3B-9E8F-0A1B2C3D4E5F}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=3Draco
AppPublisherURL=https://github.com/3Draco/DeskShades
AppSupportURL=https://github.com/3Draco/DeskShades/issues
AppUpdatesURL=https://github.com/3Draco/DeskShades/releases
AppCopyright=Copyright © 2026 3Draco
VersionInfoVersion={#AppVersion}
VersionInfoCompany=3Draco
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoDescription={#AppName} Setup
VersionInfoCopyright=Copyright © 2026 3Draco
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
LicenseFile=..\LICENSE
SetupIconFile=..\src\DeskShades\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=DeskShades-Setup-{#AppVersion}
; DeskShades wird selbst sauber beendet (--exit), sonst blieben die Desktop-Icons versteckt
CloseApplications=no

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
de.TaskDesktopIcon=Verknüpfung auf dem Desktop
en.TaskDesktopIcon=Desktop shortcut
de.TaskTouchPortal=Touch-Portal-Plugin importieren (benötigt das .NET 10 Runtime)
en.TaskTouchPortal=Import the Touch Portal plugin (requires the .NET 10 Runtime)
de.NoDotNetForPlugin=Das Touch-Portal-Plugin braucht das .NET 10 Runtime, das auf diesem PC fehlt.%n%nDeskShades selbst läuft trotzdem. Das Plugin lässt sich später in den Einstellungen (Fernsteuerung) installieren, sobald .NET 10 installiert ist.
en.NoDotNetForPlugin=The Touch Portal plugin needs the .NET 10 Runtime, which is missing on this PC.%n%nDeskShades itself still works. You can install the plugin later in the settings (Remote control) once .NET 10 is installed.
de.LaunchApp=DeskShades jetzt starten
en.LaunchApp=Start DeskShades now

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; Flags: unchecked
Name: "touchportal"; Description: "{cm:TaskTouchPortal}"; Check: IsTouchPortalInstalled

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Reste einer älteren Version (z.B. umbenannte Formen) entfernen, bevor neu kopiert wird
Type: filesandordirs; Name: "{app}\shapes"
Type: filesandordirs; Name: "{app}\lang"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[Code]
// Läuft DeskShades, über --exit beenden (holt die Desktop-Icons zurück) und bis zu 10 s warten
procedure ExitRunningDeskShades(const Exe: String);
var
  ResultCode, Waited: Integer;
begin
  if not CheckForMutexes('{#AppMutex}') then Exit;
  // Als ursprünglicher Benutzer: läuft das Setup per „Als Administrator ausführen“, würde sonst die
  // EXE aus dem benutzerbeschreibbaren Programmordner erhöht gestartet
  if FileExists(Exe) then
    ExecAsOriginalUser(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Waited := 0;
  while CheckForMutexes('{#AppMutex}') and (Waited < 10000) do
  begin
    Sleep(200);
    Waited := Waited + 200;
  end;
end;

function IsTouchPortalInstalled: Boolean;
begin
  Result := DirExists(ExpandConstant('{userappdata}\TouchPortal'));
end;

function IsDotNet10Installed: Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.NETCore.App\10.*'), FindRec);
  if Result then FindClose(FindRec);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  ExitRunningDeskShades(ExpandConstant('{app}\{#AppExe}'));
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('touchportal') then
  begin
    if IsDotNet10Installed then
      // Öffnet den Import-Dialog von Touch Portal - als ursprünglicher Benutzer, sonst startet ein noch
      // nicht laufendes Touch Portal ggf. erhöht
      ShellExecAsOriginalUser('open', ExpandConstant('{app}\DeskShades.tpp'), '', '', SW_SHOWNORMAL, ewNoWait, ResultCode)
    else
      MsgBox(CustomMessage('NoDotNetForPlugin'), mbInformation, MB_OK);
  end;
end;

function InitializeUninstall: Boolean;
begin
  ExitRunningDeskShades(ExpandConstant('{app}\{#AppExe}'));
  Result := True;
end;

// Autostart entfernen, den DeskShades selbst angelegt hat (Run-Schlüssel und Schnellstart-Aufgabe).
// Die Einstellungen in %AppData%\DeskShades bleiben erhalten.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppName}');
    // Programmpfad für das Touch-Portal-Plugin (einziger Eintrag dort)
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\{#AppName}');
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /TN "{#AppName} Autostart (' + GetUserNameString + ')" /F',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;
