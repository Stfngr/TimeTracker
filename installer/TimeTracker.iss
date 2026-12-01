; Keep AppId stable: it identifies this installation across releases.
[Setup]
AppId={{E8B85698-DC34-49A1-A4DF-EA9E6DA37DB9}
AppName=TimeTracker
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=TimeTracker
AppPublisherURL=https://github.com/Stfngr/TimeTracker
DefaultDirName={localappdata}\Programs\TimeTracker
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
SetupIconFile=..\src\TimeTracker\Assets\Clock.ico
UninstallDisplayIcon={app}\TimeTracker.exe
WizardStyle=modern
OutputDir={#OutputPath}
OutputBaseFilename=TimeTracker-Setup-{#AppVersion}-win-x64
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
CloseApplicationsFilter=TimeTracker.exe
RestartApplications=no

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
german.TimeTrackerRunning=TimeTracker ist noch aktiv.%n%nBitte Rechtsklick auf das Uhrsymbol im Infobereich und dann Beenden. Danach mit OK fortfahren.

[Files]
; Only publish output. SQLite data lives separately and is never installed or removed.
Source: "{#PublishPath}\*"; DestDir: "{app}"; Excludes: "*.pdb,*.sqlite,*.sqlite-*,*.sqlite3,*.sqlite3-*,*.db,*.db-*,*.csv"; Flags: ignoreversion recursesubdirs createallsubdirs; BeforeInstall: RequireTimeTrackerClosed

[Icons]
Name: "{autoprograms}\TimeTracker"; Filename: "{app}\TimeTracker.exe"

[Run]
Filename: "{app}\TimeTracker.exe"; Description: "TimeTracker starten"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValueName = 'TimeTracker';
  TourKey = 'Software\TimeTracker';
  TourBaselineName = 'TourUpgradeBaseline';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{E8B85698-DC34-49A1-A4DF-EA9E6DA37DB9}_is1';
  TimeTrackerMutex = 'Local\TimeTracker.Arbeitszeit';

var
  PreviousVersion: String;

function InitializeSetup: Boolean;
begin
  PreviousVersion := 'fresh';
  if not RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', PreviousVersion) then
    PreviousVersion := 'fresh';
  Result := True;
end;

function WaitForTimeTrackerToClose(Silent: Boolean): Boolean;
begin
  Result := False;
  while CheckForMutexes(TimeTrackerMutex) do begin
    Log('TimeTracker is still running.');
    if Silent then
      Exit;
    if SuppressibleMsgBox(CustomMessage('TimeTrackerRunning'), mbError, MB_OKCANCEL, IDCANCEL) <> IDOK then
      Exit;
  end;
  Result := True;
end;

{ AppMutex would block before Restart Manager gets a chance to close TimeTracker. }
procedure RequireTimeTrackerClosed;
begin
  if not WaitForTimeTrackerToClose(WizardSilent) then
    Abort;
end;

function InitializeUninstall: Boolean;
begin
  Result := WaitForTimeTrackerToClose(UninstallSilent);
end;

function InstalledRunCommand: String;
begin
  Result := '"' + ExpandConstant('{app}\TimeTracker.exe') + '" --tray';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Command: String;
begin
  if (CurStep = ssPostInstall) and not RegValueExists(HKCU, TourKey, TourBaselineName) then
    if not RegWriteStringValue(HKCU, TourKey, TourBaselineName, PreviousVersion) then
      Log('TimeTracker tour upgrade baseline could not be written.');

  if (CurStep = ssPostInstall) and RegQueryStringValue(HKCU, RunKey, RunValueName, Command) then begin
    { Keep existing autostart, including when moving from a portable installation. }
    if CompareText(Command, InstalledRunCommand) <> 0 then
      if not RegWriteStringValue(HKCU, RunKey, RunValueName, InstalledRunCommand) then
        Log('Existing TimeTracker autostart entry could not be updated.');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if (CurUninstallStep = usPostUninstall) and RegQueryStringValue(HKCU, RunKey, RunValueName, Command) then begin
    if CompareText(Command, InstalledRunCommand) = 0 then
      if not RegDeleteValue(HKCU, RunKey, RunValueName) then
        Log('Installed TimeTracker autostart entry could not be removed.');
  end;
end;
