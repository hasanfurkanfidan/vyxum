; Vyxum setup program (Inno Setup 6). Built by installer\build-installer.ps1, which passes
; AppVersion, PublishDir and RepoDir. Keep this file saved as UTF-8 with BOM (Turkish text).

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef RepoDir
  #define RepoDir ".."
#endif
#ifndef PublishDir
  #define PublishDir RepoDir + "\artifacts\publish"
#endif

#define AppIdGuid "{6430d8d8-6570-4484-895b-838265c32d00}"
#define WebService "Vyxum Web"
#define AgentService "Vyxum Agent"

[Setup]
; Fixed forever: the same id lets a newer setup recognise an installed Vyxum and update it.
AppId={{6430d8d8-6570-4484-895b-838265c32d00}
AppName=Vyxum
AppVersion={#AppVersion}
AppVerName=Vyxum {#AppVersion}
AppPublisher=Vyxum
DefaultDirName={autopf}\Vyxum
DefaultGroupName=Vyxum
OutputBaseFilename=VyxumSetup-{#AppVersion}
VersionInfoVersion={#AppVersion}
; Windows 10 version 1607 (build 14393) is the oldest Windows that .NET 10 supports. Older Windows
; (7, 8, 8.1) and 32-bit Windows stop here with the clear message in [Messages] before anything is copied.
MinVersion=10.0.14393
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
; Shortest possible wizard: no welcome, ready or start-menu pages; the folder page is skipped on updates.
DisableWelcomePage=yes
DisableReadyPage=yes
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableReadyMemo=yes
ShowLanguageDialog=auto
UsePreviousLanguage=no
CloseApplications=yes
RestartApplications=no
SetupIconFile={#RepoDir}\src\Desktop\Vyxum.Desktop\vyxum.ico
UninstallDisplayIcon={app}\Vyxum.exe
UninstallDisplayName=Vyxum
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Messages]
; Inno Setup's own texts name only a build number ("10.0.14393") or a processor type. Say plainly what is needed.
tr.WinVersionTooLowError=Vyxum için Windows 10 ya da 11, 64 bit gerekir. Windows 7, 8 ve 8.1 desteklenmez.%n%nBu bilgisayara Vyxum kurulamaz. Bilgisayarı Windows 10 ya da 11'e yükseltin veya Vyxum'u başka bir bilgisayara kurun.
en.WinVersionTooLowError=Vyxum requires Windows 10 or 11, 64-bit. Windows 7, 8 and 8.1 are not supported.%n%nVyxum cannot be installed on this computer. Upgrade it to Windows 10 or 11, or install Vyxum on another computer.
tr.OnlyOnTheseArchitectures=Vyxum için Windows 10 ya da 11, 64 bit gerekir. Bu bilgisayardaki Windows 32 bit.%n%nBu bilgisayara Vyxum kurulamaz. 64 bit Windows 10 ya da 11 yüklü bir bilgisayar kullanın.
en.OnlyOnTheseArchitectures=Vyxum requires Windows 10 or 11, 64-bit. The Windows on this computer is 32-bit.%n%nVyxum cannot be installed on this computer. Use a computer with 64-bit Windows 10 or 11.

[CustomMessages]
tr.LaunchVyxum=Vyxum'u aç
en.LaunchVyxum=Open Vyxum
tr.ServicesStopFailed=Vyxum servisleri durdurulamadı. Lütfen bilgisayarı yeniden başlatıp kurulumu tekrar çalıştırın.
en.ServicesStopFailed=The Vyxum services could not be stopped. Please restart the computer and run the setup again.
tr.DeleteDataQuestion=Vyxum kaldırıldı.%n%nVeritabanı, ayarlar ve yedekler de silinsin mi?%n(%1)%n%nBu işlem geri alınamaz. "Hayır" derseniz verileriniz korunur ve Vyxum'u sonradan yeniden kurabilirsiniz.
en.DeleteDataQuestion=Vyxum has been removed.%n%nDo you also want to delete the database, settings and backups?%n(%1)%n%nThis cannot be undone. If you choose "No", your data is kept and you can reinstall Vyxum later.
tr.AllowLan=Telefonların ve yerel ağdaki diğer bilgisayarların Vyxum'u açmasına izin ver
en.AllowLan=Allow phones and other computers on the local network to open Vyxum
tr.ServiceWebDescription=Vyxum web uygulaması (tartım, kayıt ve ürün yönetimi).
en.ServiceWebDescription=Vyxum web application (weighing, records and product management).
tr.ServiceAgentDescription=Vyxum cihaz bağlantısı (terazi ve yazıcı iletişimi).
en.ServiceAgentDescription=Vyxum device connection (scale and printer communication).
tr.ServiceFailed=Vyxum servisi oluşturulamadı veya başlatılamadı: %1%n%nKurulum tamamlandı; servisi Windows Hizmetler ekranından başlatabilirsiniz.
en.ServiceFailed=The Vyxum service could not be created or started: %1%n%nSetup has finished; you can start the service from the Windows Services screen.

[Tasks]
; Off by default: the free version has no sign-in, so the network is opened only when the customer chooses it.
Name: "lan"; Description: "{cm:AllowLan}"; Flags: unchecked

[Dirs]
; Rights are set in SecureDataDirectory (only SYSTEM, administrators and the Vyxum services).
Name: "{commonappdata}\Vyxum"; Flags: uninsneveruninstall

[InstallDelete]
; Remove files of the previous version so no stale assemblies are left behind. Data in %ProgramData%\Vyxum is never touched.
Type: filesandordirs; Name: "{app}\Web"
Type: filesandordirs; Name: "{app}\Agent"
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.json"
Type: filesandordirs; Name: "{app}\runtimes"
Type: filesandordirs; Name: "{app}\tr"
Type: filesandordirs; Name: "{app}\en"

[Files]
Source: "{#PublishDir}\web\*"; DestDir: "{app}\Web"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\agent\*"; DestDir: "{app}\Agent"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\desktop\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RepoDir}\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
; Written by build-installer.ps1: the core's notices plus the paid modules' when they are included.
Source: "{#PublishDir}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
; Shared settings file: written once, never overwritten on update and never removed by the uninstaller.
Source: "{#SourcePath}\vyxum.default.json"; DestDir: "{commonappdata}\Vyxum"; DestName: "vyxum.json"; Flags: onlyifdoesntexist uninsneveruninstall

[Icons]
Name: "{autodesktop}\Vyxum"; Filename: "{app}\Vyxum.exe"
Name: "{autoprograms}\Vyxum"; Filename: "{app}\Vyxum.exe"

[Run]
Filename: "{app}\Vyxum.exe"; Description: "{cm:LaunchVyxum}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
const
  WebServiceName = '{#WebService}';
  AgentServiceName = '{#AgentService}';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppIdGuid}_is1';

function RunSc(const Params: String): Integer;
var
  ResultCode: Integer;
begin
  if Exec(ExpandConstant('{sys}\sc.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Result := ResultCode
  else
    Result := -1;
end;

function ServiceExists(const Name: String): Boolean;
begin
  Result := RunSc('query "' + Name + '"') = 0;
end;

function IsServiceStopped(const Name: String): Boolean;
var
  TmpFile: String;
  Output: AnsiString;
  ResultCode: Integer;
begin
  Result := True;
  TmpFile := ExpandConstant('{tmp}\vyxum-sc.txt');
  DeleteFile(TmpFile);
  if Exec(ExpandConstant('{cmd}'), '/C sc query "' + Name + '" > "' + TmpFile + '" 2>&1', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    if LoadStringFromFile(TmpFile, Output) then
      Result := (Pos('STOPPED', Output) > 0) or (Pos('1060', Output) > 0);
end;

{ Stops a service and waits until it has stopped (up to 30 seconds). A missing service counts as stopped. }
function StopServiceAndWait(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := True;
  if not ServiceExists(Name) then Exit;
  RunSc('stop "' + Name + '"');
  for I := 1 to 60 do
  begin
    if IsServiceStopped(Name) then Exit;
    Sleep(500);
  end;
  Result := IsServiceStopped(Name);
end;

procedure BackupDatabase(const OldVersion: String);
var
  DataDir, BackupDir, Stamp, Target, Ext: String;
  Exts: array[0..2] of String;
  I: Integer;
begin
  DataDir := ExpandConstant('{commonappdata}\Vyxum');
  if not FileExists(DataDir + '\vyxum.db') then Exit;
  BackupDir := DataDir + '\backups';
  ForceDirectories(BackupDir);
  Stamp := GetDateTimeString('yyyymmdd-hhnnss', #0, #0);
  Exts[0] := '.db';
  Exts[1] := '.db-wal';
  Exts[2] := '.db-shm';
  for I := 0 to 2 do
  begin
    Ext := Exts[I];
    if FileExists(DataDir + '\vyxum' + Ext) then
    begin
      Target := BackupDir + '\vyxum-' + Stamp + '-before-setup-' + OldVersion + Ext;
      if not CopyFile(DataDir + '\vyxum' + Ext, Target, False) then
        Log('Backup of vyxum' + Ext + ' failed.');
    end;
  end;
end;

{ Runs before files are copied: stops the services of an installed version and backs up the database. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  OldVersion: String;
begin
  Result := '';
  if not StopServiceAndWait(WebServiceName) or not StopServiceAndWait(AgentServiceName) then
  begin
    Result := ExpandConstant('{cm:ServicesStopFailed}');
    Exit;
  end;
  if not RegQueryStringValue(HKLM, UninstallKey, 'DisplayVersion', OldVersion) then
    OldVersion := 'first-install';
  BackupDatabase(OldVersion);
end;

procedure ConfigureService(const Name, Exe, Description: String);
var
  Quoted, Account: String;
begin
  Quoted := '"\"' + Exe + '\""';
  { Each service runs as its own virtual account (NT SERVICE\<name>) instead of LocalSystem, so a flaw in the
    web application does not give full control of the computer. Updates move older installations over too. }
  Account := ' obj= "NT SERVICE\' + Name + '"';
  if ServiceExists(Name) then
    { Already installed: refresh the binary path and the account, keep everything else. }
    RunSc('config "' + Name + '" binPath= ' + Quoted + ' start= auto' + Account)
  else if RunSc('create "' + Name + '" binPath= ' + Quoted + ' start= auto' + Account + ' DisplayName= "' + Name + '"') <> 0 then
  begin
    MsgBox(FmtMessage(CustomMessage('ServiceFailed'), [Name]), mbError, MB_OK);
    Exit;
  end;
  RunSc('description "' + Name + '" "' + Description + '"');
  { Restart after 5 s, three times, counter resets after a day. The failure flag makes Windows apply
    this also when the process exits with a non-zero code on its own (the Web host does that on purpose
    to restart itself after the database was changed in the setup wizard). }
  RunSc('failure "' + Name + '" reset= 86400 actions= restart/5000/restart/5000/restart/5000');
  RunSc('failureflag "' + Name + '" 1');
end;

{ Gives the installation its own agent key in vyxum.json (web and agent) unless it has one. Without a key, any
  program on this computer, a web page in the browser included, could report weights. An existing key is kept. }
procedure EnsureAgentKey;
var
  ResultCode: Integer;
begin
  if not Exec(ExpandConstant('{app}\Web\Vyxum.Host.exe'), '--ensure-agent-key', ExpandConstant('{app}\Web'), SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    Log('Writing the agent key failed with code ' + IntToStr(ResultCode) + '.');
end;

{ The data folder holds the database, the backups and vyxum.json (database password, agent key). It must not inherit
  the ProgramData rights, which let every Windows user read it and create files in it. Afterwards only SYSTEM,
  administrators and the two services have access: the web service may change files, the agent may only read.
  Runs after the services exist, because their accounts are only known then. }
procedure SecureDataDirectory;
var
  DataDir: String;
  ResultCode: Integer;
begin
  DataDir := ExpandConstant('{commonappdata}\Vyxum');
  ForceDirectories(DataDir);
  if not Exec(ExpandConstant('{sys}\icacls.exe'),
    '"' + DataDir + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F "NT SERVICE\' + WebServiceName + ':(OI)(CI)M" "NT SERVICE\' + AgentServiceName + ':(OI)(CI)RX" /Q',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    Log('Setting the rights of the data folder failed with code ' + IntToStr(ResultCode) + '.');
  { Files written before (by an older version) get only the rights inherited from the folder. }
  if not Exec(ExpandConstant('{sys}\icacls.exe'), '"' + DataDir + '\*" /reset /T /C /Q', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Log('Resetting the rights of the data files failed.');
end;

{ In-app update (Settings > About): the web service has no administrator rights, so it cannot start a setup itself. It
  writes a request and raises the Application event "Vyxum Update" (ID 100); this task (SYSTEM, highest rights) fires on that
  event and runs "Vyxum.Host.exe --apply-update", which verifies the update package again with the compiled-in update key and
  starts the setup. The event source is created here (with ID 101, which does not fire the task), while the setup has administrator rights. }
procedure RegisterUpdateTask;
var
  ResultCode: Integer;
  Exe: String;
begin
  Exe := ExpandConstant('{app}\Web\Vyxum.Host.exe');
  Exec(ExpandConstant('{sys}\eventcreate.exe'), '/ID 101 /L APPLICATION /T INFORMATION /SO "Vyxum Update" /D "Vyxum update helper registered."', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if not Exec(ExpandConstant('{sys}\schtasks.exe'),
    '/Create /F /TN "Vyxum Update" /SC ONEVENT /EC Application /MO "*[System[Provider[@Name=''Vyxum Update''] and EventID=100]]" /RU SYSTEM /RL HIGHEST /TR "\"' + Exe + '\" --apply-update"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    Log('Registering the update task failed with code ' + IntToStr(ResultCode) + '.');
end;

{ Local network access (task "lan"): the web server listens on all interfaces and Windows Firewall lets the local
  subnet reach its port on domain and private networks. Unchecked: localhost only and the rule is removed. The port is
  the one in vyxum.json (5000 by default); the firewall rule uses 5000. }
procedure ApplyNetworkAccess;
var
  ResultCode: Integer;
  Switch: String;
begin
  if WizardIsTaskSelected('lan') then Switch := 'on' else Switch := 'off';
  if not Exec(ExpandConstant('{app}\Web\Vyxum.Host.exe'), '--set-network-access ' + Switch, ExpandConstant('{app}\Web'), SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    Log('Setting the network access failed with code ' + IntToStr(ResultCode) + '.');
  Exec(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall delete rule name="Vyxum"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if Switch = 'on' then
    if not Exec(ExpandConstant('{sys}\netsh.exe'),
      'advfirewall firewall add rule name="Vyxum" dir=in action=allow protocol=TCP localport=5000 remoteip=localsubnet profile=domain,private',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
      Log('Adding the firewall rule failed with code ' + IntToStr(ResultCode) + '.');
end;

{ An update keeps the earlier choice. Setups of versions without this option have no remembered task, so the
  current vyxum.json decides: an address that listens on all interfaces keeps the box checked. }
procedure InitializeWizard;
var
  Json: AnsiString;
begin
  if LoadStringFromFile(ExpandConstant('{commonappdata}\Vyxum\vyxum.json'), Json) then
    if (Pos('//0.0.0.0', Json) > 0) or (Pos('//*', Json) > 0) or (Pos('//+', Json) > 0) then
      WizardSelectTasks('lan');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    EnsureAgentKey;
    ApplyNetworkAccess;
    ConfigureService(WebServiceName, ExpandConstant('{app}\Web\Vyxum.Host.exe'), ExpandConstant('{cm:ServiceWebDescription}'));
    ConfigureService(AgentServiceName, ExpandConstant('{app}\Agent\Vyxum.Agent.exe'), ExpandConstant('{cm:ServiceAgentDescription}'));
    SecureDataDirectory;
    RegisterUpdateTask;
    RunSc('start "' + WebServiceName + '"');
    RunSc('start "' + AgentServiceName + '"');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Services first, so no file is in use while the uninstaller removes the program folder. }
    StopServiceAndWait(AgentServiceName);
    StopServiceAndWait(WebServiceName);
    RunSc('delete "' + AgentServiceName + '"');
    Exec(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall delete rule name="Vyxum"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    RunSc('delete "' + WebServiceName + '"');
    Exec(ExpandConstant('{sys}\schtasks.exe'), '/Delete /F /TN "Vyxum Update"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{commonappdata}\Vyxum');
    if DirExists(DataDir) then
      { Default button is "No": silent uninstalls and a stray Enter keep the data. }
      if SuppressibleMsgBox(FmtMessage(CustomMessage('DeleteDataQuestion'), [DataDir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;
