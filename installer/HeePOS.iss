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
ShowLanguageDialog=no

[Tasks]
Name: "desktopicon"; Description: "Buat shortcut di Desktop"; GroupDescription: "Shortcut tambahan:"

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
    RestoreError := 'Mesin restore gagal dijalankan (kode ' + IntToStr(ExitCode) +
      '). Periksa kebijakan Application Control dan log installer.';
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
    Result := 'Validasi backup gagal: ' + GetExceptionMessage;
  end;
end;

procedure InitializeWizard;
begin
  RestorePage := CreateInputFilePage(wpSelectDir,
    'Pulihkan Data',
    'Pulihkan data toko dari backup?',
    'Pilih file backup .db jika ingin memulihkan transaksi dari pemasangan sebelumnya. ' +
    'Kosongkan jika ingin memakai data yang ada atau memulai baru.' + #13#10 + #13#10 +
    'Backup terenkripsi dari komputer lain juga memerlukan file backup.key pada halaman berikutnya.' + #13#10 +
    'Data yang ada akan dicadangkan otomatis sebelum dipulihkan.' + #13#10 +
    'Lokasi data: ' + ExpandConstant('{localappdata}\HeePOS'));

  RestorePage.Add('File backup:',
    'Backup HeePOS (*.db)|*.db|Semua file (*.*)|*.*', '.db');

  KeyPage := CreateInputFilePage(RestorePage.ID,
    'Kunci Backup',
    'Pilih kunci backup bila backup berasal dari komputer lain',
    'Backup baru dienkripsi AES-256-GCM. Untuk backup terenkripsi dari komputer asal, ' +
    'pilih file backup.key dari komputer tersebut. Kosongkan bila backup tidak terenkripsi ' +
    'atau kunci sudah tersedia di folder data HeePOS.');
  KeyPage.Add('File kunci (opsional):',
    'Kunci backup|backup.key|Semua file (*.*)|*.*', 'backup.key');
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
      if not WizardSilent then MsgBox('File backup tidak ditemukan.', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    KeyFile := GetRestoreKey;
    if (KeyFile <> '') and (not FileExists(KeyFile)) then
    begin
      if not WizardSilent then MsgBox('File kunci backup tidak ditemukan.', mbError, MB_OK);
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
      if MsgBox('Data toko yang ada akan dicadangkan, lalu diganti dengan data dari file backup. Lanjutkan?',
          mbConfirmation, MB_YESNO) <> IDYES then Result := False;
  end
  else if (KeyPage <> nil) and (CurPageID = KeyPage.ID) then
  begin
    KeyFile := GetRestoreKey;
    if (KeyFile <> '') and (not FileExists(KeyFile)) then
    begin
      if not WizardSilent then MsgBox('File kunci backup tidak ditemukan.', mbError, MB_OK);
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
