; Inno Setup script untuk HeePOS
; Build: "C:\Users\<user>\AppData\Local\Programs\Inno Setup 6\ISCC.exe" installer\HeePOS.iss

#define MyAppName "HeePOS"
#ifndef MyAppVersion
#define MyAppVersion "1.2.0"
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
ShowLanguageDialog=no

[Tasks]
Name: "desktopicon"; Description: "Buat shortcut di Desktop"; GroupDescription: "Shortcut tambahan:"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"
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
Filename: "{app}\{#MyAppExeName}"; Description: "Jalankan {#MyAppName}"; Flags: nowait postinstall skipifsilent

; CATATAN KEAMANAN:
; Data toko sengaja TIDAK dihapus saat uninstall. Data tersimpan di:
;   {localappdata}\HeePOS
; Jadi pemasangan ulang/upgrade tidak menghilangkan transaksi.
;
; Jangan menambahkan [UninstallDelete] yang mengarah ke folder data tersebut.

[Code]
var
  RestorePage: TInputFileWizardPage;
  RestoreError: String;

procedure FailRestore(const Message: String);
begin
  RestoreError := Message;
  RaiseException(Message);
end;

function IsPosBackup(const FileName: String): Boolean;
var
  Contents: AnsiString;
begin
  Result := False;
  if not FileExists(FileName) then Exit;

  try
    if not LoadStringFromFile(FileName, Contents) then Exit;
    Log('Backup check: length=' + IntToStr(Length(Contents)));

    if Length(Contents) < 4096 then Exit;
    if Copy(Contents, 1, 15) <> 'SQLite format 3' then Exit;

    Log('Backup check: create=' + IntToStr(Pos('CREATE TABLE', Contents)) +
        ' products=' + IntToStr(Pos('products', Contents)) +
        ' sales=' + IntToStr(Pos('sales', Contents)));

    Result := (Pos('CREATE TABLE', Contents) > 0) and
              (Pos('products', Contents) > 0) and
              (Pos('sales', Contents) > 0);
  except
    Result := False;
  end;
end;

function GetRestoreFile: String;
begin
  Result := '';
  if RestorePage <> nil then
    Result := Trim(RestorePage.Values[0]);

  if Result = '' then
    Result := Trim(ExpandConstant('{param:RESTOREFILE|}'));
end;

function BackupExistingData(const DataDir: String): String;
var
  Stamp: String;
  BackupDir: String;
begin
  Result := '';
  if not FileExists(DataDir + '\pos.db') then Exit;

  Stamp := GetDateTimeString('yyyymmddhhnnss', #0, #0);
  BackupDir := DataDir + '\sebelum-restore-' + Stamp;

  if not ForceDirectories(BackupDir) then
    FailRestore('Tidak dapat membuat folder cadangan data lama.');

  if not CopyFile(DataDir + '\pos.db', BackupDir + '\pos.db', False) then
    FailRestore('Gagal mencadangkan database lama.');

  if FileExists(DataDir + '\pos.db-wal') then
    CopyFile(DataDir + '\pos.db-wal', BackupDir + '\pos.db-wal', False);
  if FileExists(DataDir + '\pos.db-shm') then
    CopyFile(DataDir + '\pos.db-shm', BackupDir + '\pos.db-shm', False);

  Result := BackupDir;
end;

procedure DoRestore;
var
  DataDir: String;
  SourceFile: String;
  TempFile: String;
  BackupDir: String;
  Info: String;
begin
  RestoreError := '';
  SourceFile := GetRestoreFile;
  if SourceFile = '' then Exit;

  Log('Restore: sumber=' + SourceFile);

  if not FileExists(SourceFile) then
    FailRestore('File backup tidak ditemukan: ' + SourceFile);

  if not IsPosBackup(SourceFile) then
    FailRestore('File yang dipilih bukan backup database HeePOS yang valid.');

  DataDir := ExpandConstant('{localappdata}\HeePOS');
  if not ForceDirectories(DataDir) then
    FailRestore('Tidak dapat membuat folder data aplikasi.');

  TempFile := DataDir + '\restore-source.tmp';
  if FileExists(TempFile) then DeleteFile(TempFile);
  if not CopyFile(SourceFile, TempFile, False) then
    FailRestore('Gagal menyalin file backup ke folder data.');

  BackupDir := BackupExistingData(DataDir);
  Log('Restore: cadangan data lama=' + BackupDir);

  if FileExists(DataDir + '\pos.db') and (not DeleteFile(DataDir + '\pos.db')) then
    FailRestore('Gagal mengganti database lama. Data lama tidak dihapus.');
  DeleteFile(DataDir + '\pos.db-wal');
  DeleteFile(DataDir + '\pos.db-shm');

  if not RenameFile(TempFile, DataDir + '\pos.db') then
    FailRestore('Gagal memasang database hasil pemulihan.');

  Info := 'Data dipulihkan pada ' + GetDateTimeString('dd/mm/yyyy hh:nn:ss', #0, #0) + #13#10;
  Info := Info + 'Sumber: ' + SourceFile + #13#10;
  if BackupDir <> '' then
    Info := Info + 'Data lama dicadangkan di: ' + BackupDir + #13#10;
  SaveStringToFile(DataDir + '\restore-info.txt', Info, False);
  Log('Restore: selesai. Backup lama=' + BackupDir);

  if (BackupDir <> '') and (not WizardSilent) then
    MsgBox('Data berhasil dipulihkan.' + #13#10 + #13#10 +
           'Data lama dicadangkan di:' + #13#10 + BackupDir,
           mbInformation, MB_OK);
end;

procedure InitializeWizard;
begin
  RestorePage := CreateInputFilePage(wpSelectDir,
    'Pulihkan Data',
    'Pulihkan data toko dari backup?',
    'Pilih file backup .db jika ingin memulihkan transaksi dari pemasangan sebelumnya. ' +
    'Kosongkan jika ingin memakai data yang ada atau memulai baru.' + #13#10 + #13#10 +
    'Data yang ada akan dicadangkan otomatis sebelum dipulihkan.' + #13#10 +
    'Lokasi data: ' + ExpandConstant('{localappdata}\HeePOS'));

  RestorePage.Add('File backup:',
    'Backup HeePOS (*.db)|*.db|Semua file (*.*)|*.*', '.db');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  FileName: String;
begin
  Result := True;
  if (RestorePage = nil) or (CurPageID <> RestorePage.ID) then Exit;

  FileName := Trim(RestorePage.Values[0]);
  if FileName = '' then Exit;

  if not FileExists(FileName) then
  begin
    MsgBox('File backup tidak ditemukan.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if not IsPosBackup(FileName) then
  begin
    MsgBox('File yang dipilih bukan backup database HeePOS yang valid.',
      mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if MsgBox('Data toko yang ada akan dicadangkan, lalu diganti dengan data dari file backup. Lanjutkan?',
      mbConfirmation, MB_YESNO) <> IDYES then
    Result := False;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    try
      DoRestore;
    except
      if RestoreError = '' then
        RestoreError := 'Terjadi kesalahan yang tidak diketahui.';
      Log('Restore gagal: ' + RestoreError);
      if not WizardSilent then
        MsgBox('Pemulihan data gagal: ' + RestoreError + #13#10 + #13#10 +
               'Data lama (jika ada) tidak diubah, kecuali proses sudah mencapai penggantian file. ' +
               'Periksa folder data untuk file cadangan sebelum mencoba lagi.',
               mbError, MB_OK);
      RaiseException('Pemulihan data gagal: ' + RestoreError);
    end;
  end;
end;
