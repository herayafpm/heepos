; Terjemahan Indonesia untuk installer HeePOS.
; Pesan yang tidak tercantum memakai teks Inggris dari Default.isl.

[LangOptions]
LanguageName=Bahasa Indonesia
LanguageID=$0421
LanguageCodePage=0

[Messages]
SetupAppTitle=Pemasangan
SetupWindowTitle=Pemasangan - %1
UninstallAppTitle=Hapus Pemasangan
UninstallAppFullTitle=Hapus %1
ButtonBack=< &Kembali
ButtonNext=&Lanjut >
ButtonInstall=&Pasang
ButtonOK=OK
ButtonCancel=Batal
ButtonYes=&Ya
ButtonNo=&Tidak
ButtonFinish=&Selesai
ButtonBrowse=&Cari...
ButtonWizardBrowse=C&ari...
ExitSetupTitle=Keluar dari Pemasangan
ExitSetupMessage=Pemasangan belum selesai. Jika keluar sekarang, program tidak akan terpasang.%n%nAnda dapat menjalankan pemasangan lagi nanti.%n%nKeluar dari pemasangan?
WizardSelectDir=Pilih Lokasi Pemasangan
SelectDirDesc=Di mana [name] akan dipasang?
SelectDirLabel3=Pemasangan akan memasang [name] ke folder berikut.
SelectDirBrowseLabel=Klik Lanjut untuk meneruskan. Klik Cari untuk memilih folder lain.
WizardSelectTasks=Pilih Tugas Tambahan
WizardReady=Siap Memasang
ReadyMemoDir=Lokasi pemasangan:
ReadyMemoTasks=Tugas tambahan:
ReadyLabel1=Pemasangan siap memasang [name] di komputer Anda.
WizardInstalling=Memasang
InstallingLabel=Mohon tunggu, [name] sedang dipasang di komputer Anda.
FinishedHeadingLabel=Pemasangan [name] Selesai
FinishedLabelNoIcons=[name] sudah terpasang di komputer Anda.
FinishedLabel=[name] sudah terpasang di komputer Anda. Aplikasi dapat dijalankan dari shortcut yang tersedia.
ClickFinish=Klik Selesai untuk menutup pemasangan.

[CustomMessages]
TaskDesktopIcon=Buat shortcut di Desktop
TaskGroupExtra=Shortcut tambahan:
RunApp=Jalankan %1
RestoreEngineFailed=Mesin restore gagal dijalankan (kode %1). Periksa kebijakan Application Control dan log installer.
ValidateFailed=Validasi backup gagal: %1
RestorePageTitle=Pulihkan Data
RestorePageSubtitle=Pulihkan data toko dari backup?
RestorePageBody=Pilih file backup .db jika ingin memulihkan transaksi dari pemasangan sebelumnya. Kosongkan jika ingin memakai data yang ada atau memulai baru.%n%nBackup terenkripsi dari komputer lain juga memerlukan file backup.key pada halaman berikutnya.%nData yang ada akan dicadangkan otomatis sebelum dipulihkan.%nLokasi data: %1
RestoreFileLabel=File backup:
RestoreFileFilter=Backup HeePOS (*.db)|*.db|Semua file (*.*)|*.*
KeyPageTitle=Kunci Backup
KeyPageSubtitle=Pilih kunci backup bila backup berasal dari komputer lain
KeyPageBody=Backup baru dienkripsi AES-256-GCM. Untuk backup terenkripsi dari komputer asal, pilih file backup.key dari komputer tersebut. Kosongkan bila backup tidak terenkripsi atau kunci sudah tersedia di folder data HeePOS.
KeyFileLabel=File kunci (opsional):
KeyFileFilter=Kunci backup|backup.key|Semua file (*.*)|*.*
BackupMissing=File backup tidak ditemukan.
KeyMissing=File kunci backup tidak ditemukan.
ConfirmReplace=Data toko yang ada akan dicadangkan, lalu diganti dengan data dari file backup. Lanjutkan?
UnknownError=Terjadi kesalahan yang tidak diketahui.
RestoreFailedLog=Restore gagal: %1
RestoreFailedBox=Pemulihan data gagal: %1%n%nData lama (jika ada) tidak diubah, kecuali proses sudah mencapai penggantian file. Periksa folder data untuk file cadangan sebelum mencoba lagi.
RestoreFailed=Pemulihan data gagal: %1
CleanPageTitle=Data Bersih
CleanPageSubtitle=Mulai lagi dengan toko kosong?
CleanPageBody=Pakai ini hanya bila ingin mulai dari nol, misalnya karena akun Pemilik terlupa. Semua akun, produk, dan transaksi tidak akan tampil lagi di aplikasi.%n%nData lama tidak dihapus: foldernya diganti nama menjadi HeePOS-cadangan-<tanggal> di sebelah folder data. Biarkan tidak dicentang untuk pemasangan atau pembaruan biasa.
CleanCheck=Mulai dengan data bersih
ConfirmClean=Aplikasi akan mulai dalam keadaan kosong: akun, produk, dan transaksi tidak tampil lagi. Data lama disimpan di folder cadangan. Lanjutkan?
CleanWithRestore=Pilih salah satu: data bersih atau pulihkan backup, tidak keduanya.
CleanFailed=Folder data lama tidak bisa dipindahkan. Tutup HeePOS dan jendela yang membuka folder itu, lalu coba lagi.%n%n%1
CleanDone=Data lama dipindahkan ke: %1
UpdatePageTitle=Perbarui HeePOS
UpdateFrom=Memperbarui versi %1 ke %2.
UpdateSame=Versi %1 sudah terpasang. Berkas programnya akan diganti dengan yang baru.
UpdateOlder=Yang terpasang versi %1, LEBIH BARU dari %2. Aplikasi lama mungkin tidak bisa membuka data Anda.
UpdatePageBody=Data toko, akun, dan pengaturan tetap tersimpan.
UpdateOnly=Perbarui aplikasi saja (disarankan)
UpdateAdvanced=Lanjutan: pulihkan cadangan atau mulai dengan data bersih
UpdateButton=Per&barui
UpdateWindow=Pembaruan - HeePOS
UpdateReadyTitle=Siap Memperbarui
UpdateReadyText=HeePOS siap diperbarui. Data toko tetap tersimpan.
UpdateRunningTitle=Memperbarui
UpdateRunningText=Mohon tunggu, HeePOS sedang diperbarui.
UpdateDoneTitle=HeePOS Sudah Diperbarui
UpdateDoneText=HeePOS sekarang versi %1.
UpdateNews=Yang baru:
