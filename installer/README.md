# Model Instalasi HeePOS

Distribusi resmi hanya berupa **installer Windows**. Tidak ada paket portable/ZIP untuk pengguna toko.
Folder `publish\` hanya dipakai sebagai bahan pembuatan installer.

`HeePOS-Setup-1.22.0.exe` memasang aplikasi per pengguna Windows, membuat shortcut, dan
menyediakan opsi restore data saat instalasi.

## Installer Windows

File:

```
installer\output\HeePOS-Setup-1.22.0.exe
```

Karakteristik:

- Instalasi **per pengguna Windows** (`%LOCALAPPDATA%\Programs\HeePOS`), tidak memerlukan hak administrator dan tidak memunculkan UAC.
- Shortcut Start Menu dan Desktop (opsional).
- Uninstaller tersedia di Start Menu dan Windows Settings.
- Aplikasi 64-bit untuk Windows 10/11.
- Data toko tetap di `%LOCALAPPDATA%\HeePOS` dan **tidak dihapus saat uninstall**.
- Upgrade dilakukan dengan menjalankan installer versi baru; data lama dipertahankan. Bila HeePOS sudah terpasang, installer masuk mode pembaruan: versi lama → baru dan catatan perubahan dari `CHANGELOG.md`, folder pemasangan lama dipakai, dan halaman pemulihan/data bersih hanya muncul lewat pilihan **Lanjutan** (atau parameter `/RESTOREFILE`, `/CLEANDATA`).

### Restore data saat instalasi

Pada halaman **Pulihkan Data**, pilih file backup `.db` jika ingin memulihkan transaksi.
Jika backup dibuat versi 1.2.7 atau lebih baru, lapisan luarnya terenkripsi AES-256-GCM dan
database di dalamnya memakai SQLCipher; pada halaman
**Kunci Backup** berikutnya pilih file `backup.key` dari komputer asal. Kunci yang dipilih
disimpan ke folder data bila folder tersebut belum memiliki kunci.

- Kosongkan kolom file untuk memakai data yang ada atau memulai dari awal.
- File backup biasanya bernama `pos-YYYYMMDD-HHMMSS.db` dan dibuat oleh menu **Backup** di aplikasi.
- Backup `.db` lama yang belum terenkripsi tetap dapat dipulihkan tanpa kunci.
- Sebelum restore, data yang ada dicadangkan otomatis ke:

  ```
  %LOCALAPPDATA%\HeePOS\sebelum-restore-YYYYMMDDHHMMSS
  ```

  Folder tersebut berisi `pos.db`, `pos.db-wal`, dan `pos.db-shm` bila ada.
- Hasil restore dicatat di `%LOCALAPPDATA%\HeePOS\restore-info.txt`.
- File backup divalidasi sebagai database SQLite yang memuat tabel HeePOS sebelum digunakan.

Restore juga dapat dilakukan dari aplikasi yang sudah terpasang melalui
**Pengaturan → Backup → Pulihkan dari Backup**. Setelah pemulihan berhasil, aplikasi menutup diri;
buka kembali untuk memakai data hasil pemulihan. Data lama tetap dicadangkan ke `sebelum-restore-*`.

Saat aplikasi pertama kali dibuka setelah upgrade dan database masih memakai skema lama, migrasi
dijalankan otomatis dan database lama dicadangkan menjadi `pos-sebelum-update-YYYYMMDD-HHMMSS.db`
(terenkripsi; sertakan `backup.key` bila memulihkannya di komputer lain).

### Instalasi senyap (unattended)

```powershell
.\HeePOS-Setup-1.22.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART `
  /RESTOREFILE="D:\Backup\pos-20261106-120000.db" `
  /RESTOREKEY="D:\Backup\backup.key"
```

- Hapus `/RESTOREFILE` jika tidak ingin restore.
- `/RESTOREKEY` hanya diperlukan untuk backup terenkripsi dari komputer lain. Kunci `backup.key` mentah atau file terenkripsi kata sandi (`*.key`) dapat dipakai; untuk file terenkripsi isi kata sandi di halaman **Kata Sandi Kunci Backup** atau gunakan `/RESTOREKEYPASSWORD` pada instalasi senyap.
- `/DIR` opsional; default-nya folder per pengguna.
- Pesan berhasil/gagal restore tidak ditampilkan dalam mode senyap; periksa log setup di `%TEMP%\Setup Log*.txt` dan `restore-info.txt`.
- Jika restore gagal di mode senyap, setup dibatalkan dan data lama tidak diganti (kecuali proses sudah sampai penggantian file; cadangan tersedia).

### Pembaruan otomatis dari aplikasi

Aplikasi versi 1.22.0 memeriksa pembaruan bertanda tangan dari folder lokal/USB/network share:

1. Letakkan installer versi baru dan `update.json` di folder sumber.
2. Buka **Pengaturan → Tentang**, pilih folder, lalu **Periksa Pembaruan**.
3. Klik **Pasang Pembaruan**; aplikasi menutup, installer berjalan senyap, lalu aplikasi dibuka kembali.

`update.json` berisi `version`, `file`, `sha256`, dan opsional `notes`; `update.json.sig` wajib.
Manifest/signature/checksum yang tidak cocok ditolak. Data toko tidak dihapus. Pipeline Authenticode
tersedia melalui `tools/SignArtifact.ps1`; paket tanpa sertifikat tetap belum ditandatangani,
sehingga Smart App Control dapat memblokir proses pembaruan pada PC yang kebijakannya aktif.

### Upgrade dan uninstall

- **Upgrade:** jalankan installer versi baru. Jika memilih restore, data lama tetap dicadangkan lebih dulu.
- **Uninstall:** data di `%LOCALAPPDATA%\HeePOS` **tidak dihapus**. Hapus manual hanya jika benar-benar ingin menghapus semua transaksi.
- **Pindah komputer:** salin file backup `.db` beserta `backup.key`, jalankan installer di komputer baru, lalu pilih keduanya pada halaman **Pulihkan Data** dan **Kunci Backup**.

## Membangun installer

Mesin pemulihan kini memakai `tools/PosRestoreTool`, helper console yang dibangun
self-contained bersama installer. Validator, migrasi salinan, kunci akses database,
dan penggantian atomik berasal dari source yang sama dengan aplikasi. Pemeriksaan
backup dijalankan sebelum instalasi; file staging diperiksa lagi saat pemulihan.
Helper disimpan sementara dan tidak memerlukan .NET SDK di komputer toko.
Jika Application Control memblokir helper, instalasi dengan restore dibatalkan;
periksa log setup. Uji end-to-end pada PC bersih tetap diperlukan.

Rilis saat ini 1.22.0 dengan skema database 22. Build otomatis memperbarui
SHA256SUMS.txt dan membuat update.json/update.json.sig jika kunci penandatanganan
tersedia. Tanpa kunci privat, build tetap menjalankan `tools/VerifyRelease.ps1 -AllowUnsignedManifest`
sehingga paket uji tanpa manifest tetap diperiksa versi, skema, runtime, checksum, dan
kebersihan isinya; mode default verifikasi tetap mewajibkan manifest bertanda tangan.
`tests/PackagingVerificationSelfTest.ps1` menguji negatif verifikasi paket pada salinan
sementara sehingga manifest/signature parsial atau tidak valid tidak pernah lolos.
Paket belum dinyatakan siap produksi sebelum uji PC/VM bersih selesai.

```powershell
pwsh -NoProfile -File build-installer.ps1
# Hasil: installer/output/HeePOS-Setup-1.22.0.exe

# Rilis produksi bertanda tangan (wajib sertifikat + kunci privat pembaruan):
pwsh -NoProfile -File build-installer.ps1 -RequireSigned
```

Build memerlukan .NET 10 SDK, Inno Setup 6, dan PowerShell 7 (`pwsh`) untuk signing
manifest serta verifikasi rilis. CI menjalankan build ini di job `package` dengan Inno Setup 6.7.4 terverifikasi SHA256. Mode `-RequireSigned` dan prosedur sertifikat dijelaskan di [docs/CODE-SIGNING.md](../docs/CODE-SIGNING.md).

## Catatan keamanan

- Installer dan aplikasi belum ditandatangani secara digital. Jika **Smart App Control** aktif, Windows dapat memblokir aplikasi. Gunakan PC yang SAC-nya tidak aktif atau tanda tangani aplikasi dengan sertifikat code signing yang dipercaya.
- Jangan pernah menyertakan `tools\SupportKey/support-key.private.pem` di installer atau komputer toko.
- `backup.key` membuka database utama SQLCipher dan backup terenkripsi. Cadangkan file itu terpisah dari folder data; tanpa kunci, data tidak dapat dipulihkan.
- Installer per pengguna tidak meminta hak administrator. Jika ingin memasang untuk semua pengguna, perlu penyesuaian kebijakan instalasi dan hak akses.

Rilis 1.22.0 masih memerlukan pengujian perangkat (laci kas, USB, timbangan) dan VM bersih.
Runner uji installer tersedia di [`tests/InstallerTest.ps1`](../tests/InstallerTest.ps1).
Signature manifest memverifikasi penerbit update; ini terpisah dari Authenticode Windows.

Build normal memakai `installer/build-stage/<id>` yang baru untuk aplikasi/helper;
file sisa publish lama tidak ikut paket. `installer/output/build-info.json` menunjuk
folder input yang benar. Verifikasi ulang dengan PowerShell 7:

```powershell
pwsh -NoProfile -File tools/VerifyRelease.ps1
# Paket uji tanpa update.json/update.json.sig:
pwsh -NoProfile -File tools/VerifyRelease.ps1 -AllowUnsignedManifest
```

Tanpa `-AllowUnsignedManifest`, verifikasi gagal bila manifest bertanda tangan tidak ada;
manifest atau signature yang hanya ada salah satu selalu ditolak. Mode tanpa manifest hanya
untuk paket uji dan tidak dapat dipakai oleh pembaruan otomatis.

## Bahasa installer

Installer tersedia dalam **Bahasa Indonesia** dan **English**. Bahasa mengikuti bahasa tampilan
Windows; jika tidak cocok, dialog pilihan bahasa muncul. Instalasi senyap dapat memaksa bahasa
dengan `/LANG=id` atau `/LANG=en`. Teks Indonesia ada di `installer\Indonesian.isl` (pesan
standar Inno Setup yang tidak diterjemahkan memakai bahasa Inggris); teks kustom halaman
Pulihkan Data dan Kunci Backup ada di bagian `[CustomMessages]` pada `HeePOS.iss`.
Bahasa installer hanya memengaruhi proses pemasangan; aplikasi tetap berbahasa Indonesia.
