; Inno Setup script untuk HeePOS
; Build: "C:\Users\<user>\AppData\Local\Programs\Inno Setup 6\ISCC.exe" installer\HeePOS.iss

#define MyAppName "HeePOS"
#ifndef MyAppVersion
#define MyAppVersion "1.3.0"
#endif
#ifndef MyPublishDir
#define MyPublishDir "..\publish"
#endif
#ifndef MyRestoreDir
#define MyRestoreDir "restore-engine"
#endif
#define MyAppPublisher "HeePOS"
#define MyAppExeName "HeePOS.exe"
#define MyAppId "{{9C4E2A6B-7D3F-4B1E-8A5C-2F6D9E1B3C47}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=Installer {#MyAppName}
VersionInfoProductName={#MyAppName}

; Instalasi per pengguna Windows, tidak memerlukan hak administrator.
DefaultDirName={localappdata}\Programs\HeePOS
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest

; Aplikasi 64-bit untuk Windows 10/11.
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

OutputDir=output
OutputBaseFilename=HeePOS-Setup-{#MyAppVersion}
SetupIconFile=..\src\HeePOS\Resources\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}

Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes
UsePreviousAppDir=no
UsePreviousTasks=yes
UsePreviousGroup=no
SetupLogging=yes
InfoAfterFile=after-install.txt
ShowLanguageDialog=auto
LanguageDetectionMethod=uilanguage

[Languages]
Name: "id"; MessagesFile: "Indonesian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
en.TaskDesktopIcon=Create a Desktop shortcut
en.TaskGroupExtra=Additional shortcuts:
en.RunApp=Launch %1
en.RestoreEngineFailed=The restore engine could not run (code %1). Check the Application Control policy and the installer log.
en.ValidateFailed=Backup validation failed: %1
en.RestorePageTitle=Restore Data
en.RestorePageSubtitle=Restore store data from a backup?
en.RestorePageBody=Choose a .db backup file to restore transactions from a previous installation. Leave empty to keep existing data or start fresh.%n%nAn encrypted backup from another computer also needs its backup.key file on the next page.%nExisting data is backed up automatically before it is restored.%nData location: %1
en.RestoreFileLabel=Backup file:
en.RestoreFileFilter=HeePOS backup (*.db)|*.db|All files (*.*)|*.*
en.KeyPageTitle=Backup Key
en.KeyPageSubtitle=Choose the backup key if the backup came from another computer
en.KeyPageBody=New backups are encrypted with AES-256-GCM. For an encrypted backup from the original computer, choose the backup.key file from that computer. Leave empty if the backup is not encrypted or the key is already in the HeePOS data folder.
en.KeyFileLabel=Key file (optional):
en.KeyFileFilter=Backup key|backup.key|All files (*.*)|*.*
en.BackupMissing=The backup file was not found.
en.KeyMissing=The backup key file was not found.
en.ConfirmReplace=Existing store data will be backed up and then replaced with the data from the backup file. Continue?
en.UnknownError=An unknown error occurred.
en.RestoreFailedLog=Restore failed: %1
en.RestoreFailedBox=Data restore failed: %1%n%nExisting data (if any) is unchanged unless the process had already reached the file replacement step. Check the data folder for a backup copy before trying again.
en.RestoreFailed=Data restore failed: %1

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; GroupDescription: "{cm:TaskGroupExtra}"

[Files]
Source: "{#MyRestoreDir}\*"; DestDir: "{tmp}\RestoreEngine"; Flags: dontcopy recursesubdirs createallsubdirs; Excludes: "*.pdb"
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"
Source: "after-install.txt"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; Bersihkan pemasangan dengan nama lama agar upgrade menjadi HeePOS tidak menyisakan file ganda.
Type: filesandordirs; Name: "{localappdata}\Programs\MinimarketPos"
Type: filesandordirs; Name: "{autoprograms}\Minimarket POS"
Type: files; Name: "{autoprograms}\Minimarket POS.lnk"
Type: files; Name: "{autoprograms}\Uninstall Minimarket POS.lnk"
Type: files; Name: "{autodesktop}\Minimarket POS.lnk"

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autoprograms}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:RunApp,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

; CATATAN KEAMANAN:
; Data toko sengaja TIDAK dihapus saat uninstall. Data tersimpan di:
;   {localappdata}\HeePOS
; Jadi pemasangan ulang/upgrade tidak menghilangkan transaksi.
;
; Jangan menambahkan [UninstallDelete] yang mengarah ke folder data tersebut.

[Code]
var
  RestorePage: TInputFileWizardPage;
  KeyPage: TInputFileWizardPage;
  RestoreError: String;
  RestoreEngineExtracted: Boolean;

procedure FailRestore(const Message: String);
begin
  RestoreError := Message;
  RaiseException(Message);
end;

function RunRestoreEngine(const Operation, SourceFile, KeyFile: String): Boolean;
var
  ExitCode: Integer;
  ReportFile: String;
  ReportText: AnsiString;
  Parameters: String;
begin
  if not RestoreEngineExtracted then
  begin
    ExtractTemporaryFiles('{tmp}\RestoreEngine\*');
    RestoreEngineExtracted := True;
  end;
  ReportFile := ExpandConstant('{tmp}\restore-result.txt');
  DeleteFile(ReportFile);
  Parameters := Operation + ' "' + SourceFile + '" "' +
    ExpandConstant('{localappdata}\HeePOS') + '" "' + ReportFile + '"';
  if KeyFile <> '' then
    Parameters := Parameters + ' "' + KeyFile + '"';
  ExitCode := -1;
  Result := Exec(ExpandConstant('{tmp}\RestoreEngine\PosRestoreTool.exe'),
    Parameters, ExpandConstant('{tmp}\RestoreEngine'), SW_HIDE, ewWaitUntilTerminated, ExitCode);
  Result := Result and (ExitCode = 0);
  if LoadStringFromFile(ReportFile, ReportText) then
  begin
    Log(String(ReportText));
    if not Result then RestoreError := String(ReportText);
  end;
  if (not Result) and (RestoreError = '') then
    RestoreError := FmtMessage(CustomMessage('RestoreEngineFailed'), [IntToStr(ExitCode)]);
end;

function GetRestoreFile: String;
begin
  Result := '';
  if RestorePage <> nil then
    Result := Trim(RestorePage.Values[0]);

  if Result = '' then
    Result := Trim(ExpandConstant('{param:RESTOREFILE|}'));
end;

function GetRestoreKey: String;
begin
  Result := '';
  if KeyPage <> nil then
    Result := Trim(KeyPage.Values[0]);

  if Result = '' then
    Result := Trim(ExpandConstant('{param:RESTOREKEY|}'));
end;

procedure DoRestore;
var
  SourceFile: String;
  KeyFile: String;
begin
  RestoreError := '';
  SourceFile := GetRestoreFile;
  KeyFile := GetRestoreKey;
  if SourceFile = '' then Exit;
  if not RunRestoreEngine('restore', SourceFile, KeyFile) then
    FailRestore(RestoreError);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  SourceFile: String;
  KeyFile: String;
begin
  Result := '';
  RestoreError := '';
  SourceFile := GetRestoreFile;
  KeyFile := GetRestoreKey;
  if SourceFile = '' then Exit;
  try
    if not RunRestoreEngine('validate', SourceFile, KeyFile) then Result := RestoreError;
  except
    Result := FmtMessage(CustomMessage('ValidateFailed'), [GetExceptionMessage]);
  end;
end;

procedure InitializeWizard;
begin
  RestorePage := CreateInputFilePage(wpSelectDir,
    CustomMessage('RestorePageTitle'),
    CustomMessage('RestorePageSubtitle'),
    FmtMessage(CustomMessage('RestorePageBody'), [ExpandConstant('{localappdata}\HeePOS')]));

  RestorePage.Add(CustomMessage('RestoreFileLabel'), CustomMessage('RestoreFileFilter'), '.db');

  KeyPage := CreateInputFilePage(RestorePage.ID,
    CustomMessage('KeyPageTitle'),
    CustomMessage('KeyPageSubtitle'),
    CustomMessage('KeyPageBody'));
  KeyPage.Add(CustomMessage('KeyFileLabel'), CustomMessage('KeyFileFilter'), 'backup.key');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  FileName: String;
  KeyFile: String;
begin
  Result := True;
  if RestorePage = nil then Exit;

  if CurPageID = RestorePage.ID then
  begin
    FileName := GetRestoreFile;
    if FileName = '' then Exit;

    if not FileExists(FileName) then
    begin
      if not WizardSilent then MsgBox(CustomMessage('BackupMissing'), mbError, MB_OK);
      Result := False;
      Exit;
    end;

    KeyFile := GetRestoreKey;
    if (KeyFile <> '') and (not FileExists(KeyFile)) then
    begin
      if not WizardSilent then MsgBox(CustomMessage('KeyMissing'), mbError, MB_OK);
      Result := False;
      Exit;
    end;

    RestoreError := '';
    if not RunRestoreEngine('validate', FileName, KeyFile) then
    begin
      if not WizardSilent then MsgBox(RestoreError, mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if not WizardSilent then
      if MsgBox(CustomMessage('ConfirmReplace'),
          mbConfirmation, MB_YESNO) <> IDYES then Result := False;
  end
  else if (KeyPage <> nil) and (CurPageID = KeyPage.ID) then
  begin
    KeyFile := GetRestoreKey;
    if (KeyFile <> '') and (not FileExists(KeyFile)) then
    begin
      if not WizardSilent then MsgBox(CustomMessage('KeyMissing'), mbError, MB_OK);
      Result := False;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    try
      DoRestore;
    except
      if RestoreError = '' then
        RestoreError := CustomMessage('UnknownError');
      Log(FmtMessage(CustomMessage('RestoreFailedLog'), [RestoreError]));
      if not WizardSilent then
        MsgBox(FmtMessage(CustomMessage('RestoreFailedBox'), [RestoreError]),
               mbError, MB_OK);
      RaiseException(FmtMessage(CustomMessage('RestoreFailed'), [RestoreError]));
    end;
  end;
end;
