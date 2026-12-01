; Installeur Windows de CertSight : docs/deployment.md §4.6.
; Compilé par .github/scripts/package.sh (ISCC -DAppVersion -DNumericVersion -DSourceDir -DOutputDir -DOutputBaseFilename).

#ifndef AppVersion
  #error AppVersion manquant : utiliser .github/scripts/package.sh.
#endif

[Setup]
AppId={{79249BC6-4EB9-4895-9FBF-AAC0BFC92244}
AppName=CertSight
AppMutex=Global\CertSight.Server.Console
UninstallAppMutex=Global\CertSight.Server.Console
AppVersion={#AppVersion}
AppVerName=CertSight {#AppVersion}
AppPublisher=Miiraak
AppPublisherURL=https://github.com/Miiraak/CertSight
AppSupportURL=https://github.com/Miiraak/CertSight/issues
VersionInfoVersion={#NumericVersion}
DefaultDirName={sd}\CertSight
DirExistsWarning=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
ChangesEnvironment=yes
CloseApplications=no
SetupLogging=yes
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
UninstallDisplayName=CertSight
UninstallDisplayIcon={app}\server\CertSight-Serveur.exe

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Files]
Source: "{#SourceDir}\migrate\certsight-migrate.exe"; Flags: dontcopy
Source: "{#SourceDir}\deploy\install-services.ps1"; Flags: dontcopy
Source: "{#SourceDir}\web\*"; DestDir: "{app}\web"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\worker\*"; DestDir: "{app}\worker"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\server\*"; DestDir: "{app}\server"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\migrate\*"; DestDir: "{app}\migrate"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\deploy\*"; DestDir: "{app}\deploy"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\docs\*"; DestDir: "{app}\docs"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{commondesktop}\CertSight Serveur"; Filename: "{app}\server\CertSight-Serveur.exe"
Name: "{commonprograms}\CertSight Serveur"; Filename: "{app}\server\CertSight-Serveur.exe"

[Run]
Filename: "{app}\server\CertSight-Serveur.exe"; Description: "Ouvrir l'administration locale CertSight Serveur"; Flags: postinstall nowait skipifsilent runascurrentuser; Check: ServicesInstalled

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\deploy\install-services.ps1"" -Uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveServices"

[Code]
const
  EnvironmentKey = 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment';
  ConnectionVariable = 'ConnectionStrings__CertSight';
  KeysVariable = 'DataProtection__KeysPath';
  CertificatePathVariable = 'Kestrel__Certificates__Default__Path';
  CertificatePasswordVariable = 'Kestrel__Certificates__Default__Password';

var
  DatabasePage: TInputQueryWizardPage;
  AccessPage: TInputQueryWizardPage;
  BrowseButton: TNewButton;
  ExistingConnection: String;
  ServicesExisted: Boolean;
  ConfigurationFailed: Boolean;

function SetEnvironmentVariable(Name: String; Value: String): Boolean;
  external 'SetEnvironmentVariableW@kernel32.dll stdcall';

function MachineVariable(Name: String): String;
begin
  if not RegQueryStringValue(HKLM, EnvironmentKey, Name, Result) then
    Result := '';
end;

{ Silent installs pass the configuration as /NAME=value; see docs/deployment.md §4.6. }
function CommandLineValue(Name: String; var Value: String): Boolean;
var
  I: Integer;
  Prefix: String;
begin
  Result := False;
  Prefix := '/' + Uppercase(Name) + '=';
  for I := 1 to ParamCount do
    if Pos(Prefix, Uppercase(ParamStr(I))) = 1 then
    begin
      Value := Copy(ParamStr(I), Length(Prefix) + 1, MaxInt);
      Result := True;
    end;
end;

function InitialValue(Name, Default: String): String;
begin
  if not CommandLineValue(Name, Result) then
    Result := GetPreviousData(Name, Default);
end;

function InitialSecret(Name: String): String;
begin
  if not CommandLineValue(Name, Result) then
    Result := '';
end;

{ An empty database password on an existing installation keeps its database and certificate settings. }
function KeepConfiguration: Boolean;
begin
  Result := (ExistingConnection <> '') and (DatabasePage.Values[4] = '');
end;

function IsSafeValue(Value: String): Boolean;
begin
  Result := (Trim(Value) <> '') and (Pos(';', Value) = 0) and (Pos('=', Value) = 0)
    and (Pos('"', Value) = 0) and (Pos('''', Value) = 0);
end;

function DatabaseError: String;
var
  Port: Integer;
begin
  Result := '';
  if KeepConfiguration then
    Exit;
  Port := StrToIntDef(Trim(DatabasePage.Values[1]), 0);
  if not (IsSafeValue(DatabasePage.Values[0]) and IsSafeValue(DatabasePage.Values[2]) and IsSafeValue(DatabasePage.Values[3])) then
    Result := 'Le serveur, la base et l''utilisateur sont obligatoires et ne doivent contenir ni « ; », ni « = », ni guillemets.'
  else if (Port < 1) or (Port > 65535) then
    Result := 'Le port PostgreSQL doit être compris entre 1 et 65535.'
  else if DatabasePage.Values[4] = '' then
    Result := 'Le mot de passe PostgreSQL est obligatoire.';
end;

function AccessError: String;
var
  Urls, Certificate: String;
begin
  Result := '';
  Urls := Lowercase(Trim(AccessPage.Values[0]));
  Certificate := Trim(AccessPage.Values[1]);
  if (Urls = '') or (Pos(' ', Urls) > 0) or (Pos('"', Urls) > 0)
    or ((Pos('http://', Urls) <> 1) and (Pos('https://', Urls) <> 1)) then
    Result := 'Indiquer une ou plusieurs adresses http:// ou https:// séparées par « ; », sans espace.'
  else if KeepConfiguration then
    Exit
  else if Certificate <> '' then
  begin
    if not FileExists(Certificate) then
      Result := 'Certificat introuvable : ' + Certificate;
  end
  else if (Pos('https://', Urls) > 0) and not FileExists(AddBackslash(WizardDirValue) + 'web\appsettings.Production.json') then
    Result := 'Une adresse HTTPS exige un certificat PFX (ou appsettings.Production.json, voir docs\deployment.md §4.5).';
end;

function ConnectionString: String;
var
  Password: String;
begin
  if KeepConfiguration then
  begin
    Result := ExistingConnection;
    Exit;
  end;
  Password := DatabasePage.Values[4];
  StringChangeEx(Password, '"', '""', True);
  Result := 'Host=' + Trim(DatabasePage.Values[0]) + ';Port=' + Trim(DatabasePage.Values[1])
    + ';Database=' + Trim(DatabasePage.Values[2]) + ';Username=' + Trim(DatabasePage.Values[3])
    + ';Password="' + Password + '"';
end;

function RunPowerShell(Arguments: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := ExecAndLogOutput(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass ' + Arguments, '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode, nil) and (ResultCode = 0);
end;

procedure BrowseCertificate(Sender: TObject);
var
  FileName: String;
begin
  FileName := AccessPage.Values[1];
  if GetOpenFileName('', FileName, '', 'Certificats PFX (*.pfx;*.p12)|*.pfx;*.p12|Tous les fichiers (*.*)|*.*', 'pfx') then
    AccessPage.Values[1] := FileName;
end;

procedure InitializeWizard;
var
  Note: String;
begin
  ExistingConnection := MachineVariable(ConnectionVariable);
  ServicesExisted := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\CertSightWeb');

  Note := 'Base créée selon docs\deployment.md §2. Les migrations sont appliquées avant la copie des fichiers.';
  if ExistingConnection <> '' then
    Note := Note + #13#10#13#10 + 'Une configuration existe déjà : laisser le mot de passe vide pour la conserver (base et certificat).';
  DatabasePage := CreateInputQueryPage(wpSelectDir, 'Base de données', 'Connexion de CertSight à PostgreSQL.', Note);
  DatabasePage.Add('&Serveur :', False);
  DatabasePage.Add('&Port :', False);
  DatabasePage.Add('&Base de données :', False);
  DatabasePage.Add('&Utilisateur :', False);
  DatabasePage.Add('&Mot de passe :', True);
  DatabasePage.Values[0] := InitialValue('DbHost', 'localhost');
  DatabasePage.Values[1] := InitialValue('DbPort', '5432');
  DatabasePage.Values[2] := InitialValue('DbName', 'certsight');
  DatabasePage.Values[3] := InitialValue('DbUser', 'certsight');
  DatabasePage.Values[4] := InitialSecret('DbPassword');

  AccessPage := CreateInputQueryPage(DatabasePage.ID, 'Accès à l''interface', 'Adresses d''écoute et certificat HTTPS de CertSight Web.',
    'Le certificat PFX doit rester à cet emplacement, lisible par le compte LocalSystem. Derrière un reverse proxy local, écouter en http://127.0.0.1:5000 sans certificat (docs\deployment.md §4.5).');
  AccessPage.Add('&Adresses d''écoute (séparées par « ; ») :', False);
  AccessPage.Add('&Certificat PFX :', False);
  AccessPage.Add('Mot de passe du c&ertificat :', True);
  AccessPage.Values[0] := InitialValue('Urls', 'https://0.0.0.0:443');
  AccessPage.Values[1] := InitialValue('CertPath', '');
  AccessPage.Values[2] := InitialSecret('CertPassword');

  BrowseButton := TNewButton.Create(AccessPage);
  BrowseButton.Parent := AccessPage.Surface;
  BrowseButton.Caption := SetupMessage(msgButtonWizardBrowse);
  BrowseButton.Width := ScaleX(80);
  BrowseButton.Height := AccessPage.Edits[1].Height + ScaleY(2);
  AccessPage.Edits[1].Width := AccessPage.Edits[1].Width - BrowseButton.Width - ScaleX(8);
  BrowseButton.Left := AccessPage.Edits[1].Left + AccessPage.Edits[1].Width + ScaleX(8);
  BrowseButton.Top := AccessPage.Edits[1].Top - ScaleY(1);
  BrowseButton.Anchors := [akTop, akRight];
  BrowseButton.OnClick := @BrowseCertificate;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = AccessPage.ID then
  begin
    AccessPage.Edits[1].Enabled := not KeepConfiguration;
    AccessPage.Edits[2].Enabled := not KeepConfiguration;
    BrowseButton.Enabled := not KeepConfiguration;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Error: String;
begin
  Error := '';
  if CurPageID = DatabasePage.ID then
    Error := DatabaseError
  else if CurPageID = AccessPage.ID then
    Error := AccessError;
  if Error <> '' then
    SuppressibleMsgBox(Error, mbError, MB_OK, IDOK);
  Result := Error = '';
end;

{ Order of docs/deployment.md §6: stop the services, migrate, replace the files, restart. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  PreserveArgument: String;
begin
  Result := DatabaseError;
  if Result = '' then
    Result := AccessError;
  if Result <> '' then
    Exit;

  if ServicesExisted then
    RunPowerShell('-Command "Stop-Service -Name CertSightWeb, CertSightWorker -ErrorAction SilentlyContinue"');

  { The bundle reads the connection string from the environment: no password on a command line. }
  ExtractTemporaryFile('certsight-migrate.exe');
  ExtractTemporaryFile('install-services.ps1');
  SetEnvironmentVariable(ConnectionVariable, ConnectionString);
  PreserveArgument := '';
  if KeepConfiguration then
    PreserveArgument := ' -PreserveConfiguration';
  if not RunPowerShell('-File "' + ExpandConstant('{tmp}\install-services.ps1')
    + '" -MigrationBundle "' + ExpandConstant('{tmp}\certsight-migrate.exe') + '"' + PreserveArgument) then
  begin
    if ServicesExisted then
      RunPowerShell('-Command "Start-Service -Name CertSightWeb, CertSightWorker -ErrorAction SilentlyContinue"');
    Result := 'Échec de la mise à jour de la base de données. Vérifier la connexion PostgreSQL ; détails dans le journal d''installation.';
  end;
end;

procedure WriteVariable(Name, Value: String);
begin
  if not RegWriteStringValue(HKLM, EnvironmentKey, Name, Value) then
    RaiseException('Écriture de la variable machine ' + Name + ' impossible.');
end;

procedure ConfigureServices;
var
  KeysPath, Certificate, PreserveArgument: String;
  ResultCode: Integer;
begin
  { docs/deployment.md §4.2: shared Data Protection keys, readable only by LocalSystem and administrators. }
  KeysPath := MachineVariable(KeysVariable);
  if KeysPath = '' then
  begin
    KeysPath := ExpandConstant('{commonappdata}\CertSight\keys');
    WriteVariable(KeysVariable, KeysPath);
  end;
  if not DirExists(KeysPath) then
  begin
    if not ForceDirectories(KeysPath) then
      RaiseException('Création du dossier de clés impossible : ' + KeysPath);
    if not Exec(ExpandConstant('{sys}\icacls.exe'), '"' + KeysPath + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
      RaiseException('Restriction des droits du dossier de clés impossible : ' + KeysPath);
  end;

  if not KeepConfiguration then
  begin
    WriteVariable(ConnectionVariable, ConnectionString);
    Certificate := Trim(AccessPage.Values[1]);
    if Certificate = '' then
      RegDeleteValue(HKLM, EnvironmentKey, CertificatePathVariable)
    else
      WriteVariable(CertificatePathVariable, Certificate);
    if (Certificate = '') or (AccessPage.Values[2] = '') then
      RegDeleteValue(HKLM, EnvironmentKey, CertificatePasswordVariable)
    else
      WriteVariable(CertificatePasswordVariable, AccessPage.Values[2]);
  end;

  PreserveArgument := '';
  if KeepConfiguration then
    PreserveArgument := ' -PreserveConfiguration';
  if not RunPowerShell('-File "' + ExpandConstant('{app}\deploy\install-services.ps1') + '" -InstallDir "'
    + ExpandConstant('{app}') + '" -Urls "' + Trim(AccessPage.Values[0]) + '"' + PreserveArgument) then
    RaiseException('Installation des services Windows impossible.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  try
    ConfigureServices;
  except
    ConfigurationFailed := True;
    Log('Configuration failed: ' + GetExceptionMessage);
    SuppressibleMsgBox(GetExceptionMessage + #13#10#13#10 + 'Consulter le journal d''installation ('
      + ExpandConstant('{log}') + ') puis relancer l''installeur.', mbError, MB_OK, IDOK);
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if ConfigurationFailed then
    Result := 1
  else
    Result := 0;
end;

function ServicesInstalled: Boolean;
begin
  Result := not ConfigurationFailed;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'DbHost', Trim(DatabasePage.Values[0]));
  SetPreviousData(PreviousDataKey, 'DbPort', Trim(DatabasePage.Values[1]));
  SetPreviousData(PreviousDataKey, 'DbName', Trim(DatabasePage.Values[2]));
  SetPreviousData(PreviousDataKey, 'DbUser', Trim(DatabasePage.Values[3]));
  SetPreviousData(PreviousDataKey, 'Urls', Trim(AccessPage.Values[0]));
  SetPreviousData(PreviousDataKey, 'CertPath', Trim(AccessPage.Values[1]));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    MsgBox('Les services CertSight sont supprimés. La base PostgreSQL, le dossier de clés Data Protection et les variables machine sont conservés (docs\deployment.md §4.6).',
      mbInformation, MB_OK);
end;
