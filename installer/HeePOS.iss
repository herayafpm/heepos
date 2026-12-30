; Inno Setup script untuk HeePOS
; Build: "C:\Users\<user>\AppData\Local\Programs\Inno Setup 6\ISCC.exe" installer\HeePOS.iss

#define MyAppName "HeePOS"
#ifndef MyAppVersion
#define MyAppVersion "1.21.0"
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
en.KeyFileFilter=Backup key|backup.key|Encrypted key (*.key)|*.key|All files (*.*)|*.*
en.KeyPasswordPageTitle=Encrypted Backup Key
en.KeyPasswordPageSubtitle=Enter the password for the encrypted backup key
en.KeyPasswordPageBody=The selected key file is password-protected (HEEPOS-BACKUP-KEY-AESGCM-1). Enter the password that was set when the key was exported. Leave empty if the key file is a plain backup.key.
en.KeyPasswordLabel=Key password:
en.BackupMissing=The backup file was not found.
en.KeyMissing=The backup key file was not found.
en.ConfirmReplace=Existing store data will be backed up and then replaced with the data from the backup file. Continue?
en.UnknownError=An unknown error occurred.
en.CleanPageTitle=Clean Data
en.CleanPageSubtitle=Start over with an empty store?
en.CleanPageBody=Use this only if you want to start from scratch, for example after losing the owner account. All accounts, products, and transactions will be gone from the app.%n%nThe old data is not deleted: its folder is renamed to HeePOS-cadangan-<date> next to the data folder. Leave unchecked for a normal install or update.
en.CleanCheck=Start with clean data
en.ConfirmClean=The app will start empty: accounts, products, and transactions will no longer appear. The old data is kept in a backup folder. Continue?
en.CleanWithRestore=Choose either clean data or restoring a backup, not both.
en.CleanFailed=The old data folder could not be moved. Close HeePOS and any window showing that folder, then try again.%n%n%1
en.CleanDone=Old data moved to: %1
en.RestoreFailedLog=Restore failed: %1
en.RestoreFailedBox=Data restore failed: %1%n%nExisting data (if any) is unchanged unless the process had already reached the file replacement step. Check the data folder for a backup copy before trying again.
en.RestoreFailed=Data restore failed: %1
en.UpdatePageTitle=Update HeePOS
en.UpdateFrom=Update from version %1 to %2.
en.UpdateSame=Version %1 is already installed. Its program files will be replaced.
en.UpdateOlder=Version %1 is installed, which is NEWER than %2. The older app may not be able to open your data.
en.UpdatePageBody=Store data, accounts, and settings are kept.
en.UpdateOnly=Update the app only (recommended)
en.UpdateAdvanced=Advanced: restore a backup or start with clean data
en.UpdateButton=&Update
en.UpdateWindow=Update - HeePOS
en.UpdateReadyTitle=Ready to Update
en.UpdateReadyText=HeePOS is ready to be updated. Your store data is kept.
en.UpdateReadyClean=HeePOS is ready to be updated. Old store data will be moved to a HeePOS-cadangan folder and the app will start empty.
en.UpdateReadyRestore=HeePOS is ready to be updated. Existing store data will be backed up, then replaced with the backup file.
en.UpdateRunningTitle=Updating
en.UpdateRunningText=Please wait while HeePOS is being updated.
en.UpdateDoneTitle=HeePOS Has Been Updated
en.UpdateDoneText=HeePOS is now at version %1.
en.UpdateNews=What is new:

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; GroupDescription: "{cm:TaskGroupExtra}"

[Files]
Source: "{#MyRestoreDir}\*"; DestDir: "{tmp}\RestoreEngine"; Flags: dontcopy recursesubdirs createallsubdirs; Excludes: "*.pdb"
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"
Source: "after-install.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\CHANGELOG.md"; Flags: dontcopy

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
  KeyPasswordPage: TInputQueryWizardPage;
  CleanPage: TInputOptionWizardPage;
  RestoreError: String;
  RestoreEngineExtracted: Boolean;
  UpdatePage: TInputOptionWizardPage;
  InstalledVersion: String;
  InstalledDir: String;

procedure FailRestore(const Message: String);
begin
  RestoreError := Message;
  RaiseException(Message);
end;

function GetDataDirectory: String;
var
  CustomDir: String;
begin
  CustomDir := Trim(GetEnv('HEEPOS_DATA'));
  if CustomDir <> '' then
    Result := CustomDir
  else
    Result := ExpandConstant('{localappdata}\HeePOS');
end;

function RunRestoreEngine(const Operation, SourceFile, KeyFile, KeyPassword: String): Boolean;
var
  ExitCode: Integer;
  ReportFile: String;
  PasswordFile: String;
  ReportText: AnsiString;
  Parameters: String;
begin
  if not RestoreEngineExtracted then
  begin
    ExtractTemporaryFiles('{tmp}\RestoreEngine\*');
    RestoreEngineExtracted := True;
  end;
  ReportFile := ExpandConstant('{tmp}\restore-result.txt');
  PasswordFile := ExpandConstant('{tmp}\restore-key-password.txt');
  DeleteFile(ReportFile);
  DeleteFile(PasswordFile);
  Parameters := Operation + ' "' + SourceFile + '" "' +
    GetDataDirectory + '" "' + ReportFile + '"';
  if KeyFile <> '' then
  begin
    Parameters := Parameters + ' "' + KeyFile + '"';
    if KeyPassword <> '' then
    begin
      SaveStringToFile(PasswordFile, KeyPassword, False);
      Parameters := Parameters + ' "' + PasswordFile + '"';
    end;
  end;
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
  DeleteFile(PasswordFile);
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

function HasRestoreKeyPasswordParam: Boolean;
begin
  Result := ExpandConstant('{param:RESTOREKEYPASSWORD|}') <> '';
end;

function GetRestoreKeyPassword: String;
begin
  Result := '';
  if (KeyPasswordPage <> nil) and (KeyPasswordPage.Values[0] <> '') then
    Result := KeyPasswordPage.Values[0]
  else
    Result := ExpandConstant('{param:RESTOREKEYPASSWORD|}');
end;

function IsEncryptedKeyFile(const FileName: String): Boolean;
var
  Data: AnsiString;
begin
  Result := False;
  if (FileName = '') or (not FileExists(FileName)) then Exit;
  if LoadStringFromFile(FileName, Data) then
    Result := Copy(Data, 1, 26) = 'HEEPOS-BACKUP-KEY-AESGCM-1';
end;

function ValidateRestoreSelection: Boolean;
var
  FileName: String;
  KeyFile: String;
  KeyPassword: String;
begin
  Result := True;
  FileName := GetRestoreFile;
  if FileName = '' then Exit;
  if not FileExists(FileName) then
  begin
    if not WizardSilent then MsgBox(CustomMessage('BackupMissing'), mbError, MB_OK);
    Result := False;
    Exit;
  end;
  KeyFile := GetRestoreKey;
  KeyPassword := GetRestoreKeyPassword;
  if (KeyFile <> '') and IsEncryptedKeyFile(KeyFile) and (KeyPassword = '') then
  begin
    if not WizardSilent then MsgBox(CustomMessage('KeyPasswordPageBody'), mbError, MB_OK);
    Result := False;
    Exit;
  end;
  RestoreError := '';
  if not RunRestoreEngine('validate', FileName, KeyFile, KeyPassword) then
  begin
    if not WizardSilent then MsgBox(RestoreError, mbError, MB_OK);
    Result := False;
    Exit;
  end;
  if not WizardSilent then
    if MsgBox(CustomMessage('ConfirmReplace'),
        mbConfirmation, MB_YESNO) <> IDYES then Result := False;
end;

// Sengaja halaman tersendiri, bukan [Tasks]: pilihan Tasks diingat saat pembaruan berikutnya.
function CleanRequested: Boolean;
begin
  Result := ExpandConstant('{param:CLEANDATA|0}') = '1';
  if (CleanPage <> nil) and CleanPage.Values[0] then Result := True;
end;

// Data lama hanya diganti nama, tidak dihapus. Folder MinimarketPos ikut dipindah
// karena aplikasi menyalin ulang datanya bila folder HeePOS kosong.
function MoveDataAside(const Folder: String): String;
var
  Target: String;
begin
  Result := '';
  if not DirExists(Folder) then Exit;
  Target := Folder + '-cadangan-' + GetDateTimeString('yyyymmdd-hhnnss', #0, #0);
  if RenameFile(Folder, Target) then
    Log(FmtMessage(CustomMessage('CleanDone'), [Target]))
  else
    Result := FmtMessage(CustomMessage('CleanFailed'), [Folder]);
end;

procedure DoRestore;
var
  SourceFile: String;
  KeyFile: String;
  KeyPassword: String;
begin
  RestoreError := '';
  SourceFile := GetRestoreFile;
  KeyFile := GetRestoreKey;
  KeyPassword := GetRestoreKeyPassword;
  if SourceFile = '' then Exit;
  if not RunRestoreEngine('restore', SourceFile, KeyFile, KeyPassword) then
    FailRestore(RestoreError);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  SourceFile: String;
  KeyFile: String;
  KeyPassword: String;
begin
  Result := '';
  RestoreError := '';
  SourceFile := GetRestoreFile;
  KeyFile := GetRestoreKey;
  KeyPassword := GetRestoreKeyPassword;
  if CleanRequested then
  begin
    if SourceFile <> '' then
    begin
      Result := CustomMessage('CleanWithRestore');
      Exit;
    end;
    // Di sini, bukan di ssInstall: pesan yang dikembalikan membatalkan pemasangan.
    Result := MoveDataAside(GetDataDirectory);
    if (Result = '') and (Lowercase(GetDataDirectory) <> Lowercase(ExpandConstant('{localappdata}\HeePOS'))) then
      Result := MoveDataAside(ExpandConstant('{localappdata}\HeePOS'));
    if Result = '' then
      Result := MoveDataAside(ExpandConstant('{localappdata}\MinimarketPos'));
    Exit;
  end;
  if SourceFile = '' then Exit;
  try
    if not RunRestoreEngine('validate', SourceFile, KeyFile, KeyPassword) then Result := RestoreError;
  except
    Result := FmtMessage(CustomMessage('ValidateFailed'), [GetExceptionMessage]);
  end;
end;

// Pemasangan lama dikenali dari entri uninstall milik AppId yang sama.
procedure DetectInstalled;
var
  Key: String;
begin
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{9C4E2A6B-7D3F-4B1E-8A5C-2F6D9E1B3C47}_is1';
  if not RegQueryStringValue(HKA, Key, 'DisplayVersion', InstalledVersion) then InstalledVersion := '';
  if not RegQueryStringValue(HKA, Key, 'Inno Setup: App Path', InstalledDir) then InstalledDir := '';
end;

function IsUpdate: Boolean;
begin
  Result := InstalledVersion <> '';
end;

function UpdateSummary: String;
var
  Installed, Current: Int64;
begin
  if InstalledVersion = '{#MyAppVersion}' then
    Result := FmtMessage(CustomMessage('UpdateSame'), [InstalledVersion])
  else if StrToVersion(InstalledVersion, Installed) and StrToVersion('{#MyAppVersion}', Current)
      and (ComparePackedVersion(Installed, Current) > 0) then
    Result := FmtMessage(CustomMessage('UpdateOlder'), [InstalledVersion, '{#MyAppVersion}'])
  else
    Result := FmtMessage(CustomMessage('UpdateFrom'), [InstalledVersion, '{#MyAppVersion}']);
end;

// Bagian CHANGELOG yang belum dimiliki pemasangan lama (minimal bagian teratas),
// tanpa tanda Markdown karena memo installer hanya teks biasa.
function WhatsNew: String;
var
  Lines: TArrayOfString;
  I, Sections: Integer;
  Line: String;
begin
  Result := '';
  Sections := 0;
  ExtractTemporaryFile('CHANGELOG.md');
  if not LoadStringsFromFile(ExpandConstant('{tmp}\CHANGELOG.md'), Lines) then Exit;
  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    Line := Lines[I];
    if Pos('## ', Line) = 1 then
    begin
      if (Sections > 0) and (Pos('[' + InstalledVersion + ']', Line) > 0) then Break;
      Sections := Sections + 1;
      Delete(Line, 1, 3);
      StringChangeEx(Line, '[', '', True);
      StringChangeEx(Line, ']', '', True);
    end
    else if Sections = 0 then
      Continue
    else if Pos('### ', Line) = 1 then
      Delete(Line, 1, 4)
    else if Pos('- ', Line) = 1 then
    begin
      Delete(Line, 1, 2);
      Line := #$2022 + ' ' + Line;
    end;
    StringChangeEx(Line, '**', '', True);
    StringChangeEx(Line, '`', '', True);
    Result := Result + Line + #13#10;
  end;
end;

procedure AddWhatsNew;
var
  Caption: TNewStaticText;
  Memo: TNewMemo;
begin
  UpdatePage.CheckListBox.Height := ScaleY(44);
  Caption := TNewStaticText.Create(UpdatePage);
  Caption.Parent := UpdatePage.Surface;
  Caption.Top := UpdatePage.CheckListBox.Top + UpdatePage.CheckListBox.Height + ScaleY(8);
  Caption.Caption := CustomMessage('UpdateNews');
  Memo := TNewMemo.Create(UpdatePage);
  Memo.Parent := UpdatePage.Surface;
  Memo.Top := Caption.Top + Caption.Height + ScaleY(4);
  Memo.Width := UpdatePage.SurfaceWidth;
  Memo.Height := UpdatePage.SurfaceHeight - Memo.Top;
  Memo.ReadOnly := True;
  Memo.WordWrap := True;
  Memo.ScrollBars := ssVertical;
  Memo.Text := WhatsNew;
end;

// Halaman pemulihan dan data bersih hanya tampil saat pembaruan bila diminta.
function AdvancedRequested: Boolean;
begin
  Result := (GetRestoreFile <> '') or CleanRequested or
    ((UpdatePage <> nil) and (UpdatePage.SelectedValueIndex = 1));
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if (KeyPasswordPage <> nil) and (PageID = KeyPasswordPage.ID) and
      ((not IsEncryptedKeyFile(GetRestoreKey)) or HasRestoreKeyPasswordParam) then
  begin
    Result := True;
    Exit;
  end;
  if not IsUpdate then Exit;
  if (PageID = wpSelectDir) or (PageID = wpInfoAfter) then
    Result := True
  else if (PageID = RestorePage.ID) or (PageID = KeyPage.ID) or
      (PageID = KeyPasswordPage.ID) or
      (PageID = CleanPage.ID) or (PageID = wpSelectTasks) then
    Result := not AdvancedRequested;
end;

function UpdateReadySummary: String;
begin
  if CleanRequested then
    Result := CustomMessage('UpdateReadyClean')
  else if GetRestoreFile <> '' then
    Result := CustomMessage('UpdateReadyRestore')
  else
    Result := CustomMessage('UpdateReadyText');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if not IsUpdate then Exit;
  WizardForm.Caption := CustomMessage('UpdateWindow');
  if CurPageID = wpReady then
  begin
    WizardForm.PageNameLabel.Caption := CustomMessage('UpdateReadyTitle');
    WizardForm.PageDescriptionLabel.Caption := UpdateSummary;
    WizardForm.ReadyLabel.Caption := UpdateReadySummary;
    WizardForm.NextButton.Caption := CustomMessage('UpdateButton');
  end
  else if CurPageID = wpInstalling then
  begin
    WizardForm.PageNameLabel.Caption := CustomMessage('UpdateRunningTitle');
    WizardForm.PageDescriptionLabel.Caption := CustomMessage('UpdateRunningText');
  end
  else if CurPageID = wpFinished then
  begin
    WizardForm.FinishedHeadingLabel.Caption := CustomMessage('UpdateDoneTitle');
    WizardForm.FinishedLabel.Caption := FmtMessage(CustomMessage('UpdateDoneText'), ['{#MyAppVersion}']);
  end;
end;

procedure InitializeWizard;
begin
  DetectInstalled;
  if IsUpdate then
  begin
    UpdatePage := CreateInputOptionPage(wpWelcome,
      CustomMessage('UpdatePageTitle'), UpdateSummary,
      CustomMessage('UpdatePageBody'), True, False);
    UpdatePage.Add(CustomMessage('UpdateOnly'));
    UpdatePage.Add(CustomMessage('UpdateAdvanced'));
    UpdatePage.SelectedValueIndex := 0;
    AddWhatsNew;
    // Perbarui di folder yang sama. Folder bernama lama (MinimarketPos) sengaja
    // tidak dipakai lagi karena dihapus oleh [InstallDelete].
    if (InstalledDir <> '') and (Pos('minimarketpos', Lowercase(InstalledDir)) = 0) and
        (ExpandConstant('{param:DIR|}') = '') then
      WizardForm.DirEdit.Text := InstalledDir;
  end;

  RestorePage := CreateInputFilePage(wpSelectDir,
    CustomMessage('RestorePageTitle'),
    CustomMessage('RestorePageSubtitle'),
    FmtMessage(CustomMessage('RestorePageBody'), [GetDataDirectory]));

  RestorePage.Add(CustomMessage('RestoreFileLabel'), CustomMessage('RestoreFileFilter'), '.db');

  KeyPage := CreateInputFilePage(RestorePage.ID,
    CustomMessage('KeyPageTitle'),
    CustomMessage('KeyPageSubtitle'),
    CustomMessage('KeyPageBody'));
  KeyPage.Add(CustomMessage('KeyFileLabel'), CustomMessage('KeyFileFilter'), 'backup.key');

  KeyPasswordPage := CreateInputQueryPage(KeyPage.ID,
    CustomMessage('KeyPasswordPageTitle'),
    CustomMessage('KeyPasswordPageSubtitle'),
    CustomMessage('KeyPasswordPageBody'));
  KeyPasswordPage.Add(CustomMessage('KeyPasswordLabel'), True);

  CleanPage := CreateInputOptionPage(KeyPasswordPage.ID,
    CustomMessage('CleanPageTitle'),
    CustomMessage('CleanPageSubtitle'),
    CustomMessage('CleanPageBody'), False, False);
  CleanPage.Add(CustomMessage('CleanCheck'));
  CleanPage.Values[0] := False;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  FileName: String;
  KeyFile: String;
begin
  Result := True;
  if RestorePage = nil then Exit;

  if (CleanPage <> nil) and (CurPageID = CleanPage.ID) then
  begin
    if not CleanPage.Values[0] then Exit;
    if GetRestoreFile <> '' then
    begin
      if not WizardSilent then MsgBox(CustomMessage('CleanWithRestore'), mbError, MB_OK);
      Result := False;
    end
    else if not WizardSilent then
      Result := MsgBox(CustomMessage('ConfirmClean'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
    Exit;
  end;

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
  end
  else if (KeyPage <> nil) and (CurPageID = KeyPage.ID) then
  begin
    KeyFile := GetRestoreKey;
    if (KeyFile <> '') and (not FileExists(KeyFile)) then
    begin
      if not WizardSilent then MsgBox(CustomMessage('KeyMissing'), mbError, MB_OK);
      Result := False;
      Exit;
    end;

    // Kunci terenkripsi kata sandi divalidasi di halaman kata sandi berikutnya.
    if IsEncryptedKeyFile(KeyFile) and (GetRestoreKeyPassword = '') then Exit;
    Result := ValidateRestoreSelection;
  end
  else if (KeyPasswordPage <> nil) and (CurPageID = KeyPasswordPage.ID) then
  begin
    Result := ValidateRestoreSelection;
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
