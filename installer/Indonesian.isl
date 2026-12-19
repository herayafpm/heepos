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
ReadyLabel1=Pemasangan siap memasang [name] di komputer Anda.
WizardInstalling=Memasang
InstallingLabel=Mohon tunggu, [name] sedang dipasang di komputer Anda.
FinishedHeadingLabel=Pemasangan [name] Selesai
FinishedLabelNoIcons=[name] sudah terpasang di komputer Anda.
FinishedLabel=[name] sudah terpasang di komputer Anda. Aplikasi dapat dijalankan dari shortcut yang tersedia.
ClickFinish=Klik Selesai untuk menutup pemasangan.

[CustomMessages]
id.TaskDesktopIcon=Buat shortcut di Desktop
id.TaskGroupExtra=Shortcut tambahan:
id.RunApp=Jalankan %1
id.RestoreEngineFailed=Mesin restore gagal dijalankan (kode %1). Periksa kebijakan Application Control dan log installer.
id.ValidateFailed=Validasi backup gagal: %1
id.RestorePageTitle=Pulihkan Data
id.RestorePageSubtitle=Pulihkan data toko dari backup?
id.RestorePageBody=Pilih file backup .db jika ingin memulihkan transaksi dari pemasangan sebelumnya. Kosongkan jika ingin memakai data yang ada atau memulai baru.%n%nBackup terenkripsi dari komputer lain juga memerlukan file backup.key pada halaman berikutnya.%nData yang ada akan dicadangkan otomatis sebelum dipulihkan.%nLokasi data: %1
id.RestoreFileLabel=File backup:
id.RestoreFileFilter=Backup HeePOS (*.db)|*.db|Semua file (*.*)|*.*
id.KeyPageTitle=Kunci Backup
id.KeyPageSubtitle=Pilih kunci backup bila backup berasal dari komputer lain
id.KeyPageBody=Backup baru dienkripsi AES-256-GCM. Untuk backup terenkripsi dari komputer asal, pilih file backup.key dari komputer tersebut. Kosongkan bila backup tidak terenkripsi atau kunci sudah tersedia di folder data HeePOS.
id.KeyFileLabel=File kunci (opsional):
id.KeyFileFilter=Kunci backup|backup.key|Semua file (*.*)|*.*
id.BackupMissing=File backup tidak ditemukan.
id.KeyMissing=File kunci backup tidak ditemukan.
id.ConfirmReplace=Data toko yang ada akan dicadangkan, lalu diganti dengan data dari file backup. Lanjutkan?
id.UnknownError=Terjadi kesalahan yang tidak diketahui.
id.RestoreFailedLog=Restore gagal: %1
id.RestoreFailedBox=Pemulihan data gagal: %1%n%nData lama (jika ada) tidak diubah, kecuali proses sudah mencapai penggantian file. Periksa folder data untuk file cadangan sebelum mencoba lagi.
id.RestoreFailed=Pemulihan data gagal: %1
