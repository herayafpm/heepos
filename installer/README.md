# Model Instalasi HeePOS

Distribusi resmi hanya berupa **installer Windows**. Tidak ada paket portable/ZIP untuk pengguna toko.
Folder `publish\` hanya dipakai sebagai bahan pembuatan installer.

`HeePOS-Setup-1.2.0.exe` memasang aplikasi per pengguna Windows, membuat shortcut, dan
menyediakan opsi restore data saat instalasi.

## Installer Windows

File:

```
installer\output\HeePOS-Setup-1.2.0.exe
```

Karakteristik:

- Instalasi **per pengguna Windows** (`%LOCALAPPDATA%\Programs\HeePOS`), tidak memerlukan hak administrator dan tidak memunculkan UAC.
- Shortcut Start Menu dan Desktop (opsional).
- Uninstaller tersedia di Start Menu dan Windows Settings.
- Aplikasi 64-bit untuk Windows 10/11.
- Data toko tetap di `%LOCALAPPDATA%\HeePOS` dan **tidak dihapus saat uninstall**.
- Upgrade dilakukan dengan menjalankan installer versi baru; data lama dipertahankan.

### Restore data saat instalasi

Pada halaman **Pulihkan Data**, pilih file backup `.db` jika ingin memulihkan transaksi.

- Kosongkan kolom file untuk memakai data yang ada atau memulai dari awal.
- File backup biasanya bernama `pos-YYYYMMDD-HHMMSS.db` dan dibuat oleh menu **Backup** di aplikasi.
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
dijalankan otomatis dan database lama dicadangkan menjadi `pos-sebelum-update-YYYYMMDD-HHMMSS.db`.

### Instalasi senyap (unattended)

```powershell
.\HeePOS-Setup-1.2.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART `
  /RESTOREFILE="D:\Backup\pos-20261106-120000.db"
```

- Hapus `/RESTOREFILE` jika tidak ingin restore.
- `/DIR` opsional; default-nya folder per pengguna.
- Pesan berhasil/gagal restore tidak ditampilkan dalam mode senyap; periksa log setup di `%TEMP%\Setup Log*.txt` dan `restore-info.txt`.
- Jika restore gagal di mode senyap, setup dibatalkan dan data lama tidak diganti (kecuali proses sudah sampai penggantian file; cadangan tersedia).

### Pembaruan otomatis dari aplikasi

Aplikasi versi 1.2.0 dapat memeriksa pembaruan dari folder lokal/USB/network share:

1. Letakkan installer versi baru dan `update.json` di folder sumber.
2. Buka **Pengaturan → Tentang**, pilih folder, lalu **Periksa Pembaruan**.
3. Klik **Pasang Pembaruan**; aplikasi menutup, installer berjalan senyap, lalu aplikasi dibuka kembali.

`update.json` berisi `version`, `file`, `sha256`, dan opsional `notes`. Checksum yang tidak cocok akan
ditolak. Data toko tidak dihapus. Installer tetap belum ditandatangani, sehingga Smart App Control
dapat memblokir proses pembaruan pada PC yang kebijakannya aktif.

### Upgrade dan uninstall

- **Upgrade:** jalankan installer versi baru. Jika memilih restore, data lama tetap dicadangkan lebih dulu.
- **Uninstall:** data di `%LOCALAPPDATA%\HeePOS` **tidak dihapus**. Hapus manual hanya jika benar-benar ingin menghapus semua transaksi.
- **Pindah komputer:** salin file backup `.db`, jalankan installer di komputer baru, lalu pilih file tersebut pada halaman **Pulihkan Data**.

## Membangun installer

Mesin pemulihan kini memakai `tools/PosRestoreTool`, helper console yang dibangun
self-contained bersama installer. Validator, migrasi salinan, kunci akses database,
dan penggantian atomik berasal dari source yang sama dengan aplikasi. Pemeriksaan
backup dijalankan sebelum instalasi; file staging diperiksa lagi saat pemulihan.
Helper disimpan sementara dan tidak memerlukan .NET SDK di komputer toko.
Jika Application Control memblokir helper, instalasi dengan restore dibatalkan;
periksa log setup. Uji end-to-end pada PC bersih tetap diperlukan.

Build setelah koreksi audit masih merupakan paket uji lokal bernomor 1.2.0 dengan
skema database 3. Jangan mendistribusikannya sebagai rilis lama; tetapkan versi dan
checksum rilis baru setelah seluruh pemeriksaan produksi selesai.

Prasyarat: Inno Setup 6 sudah terpasang.

```powershell
# Membuat publish aplikasi lalu installer
powershell -ExecutionPolicy Bypass -File build-installer.ps1

# Jika publish sudah ada dan tidak perlu dibuat ulang
powershell -ExecutionPolicy Bypass -File build-installer.ps1 -SkipPublish
```

Hasil: `installer\output\HeePOS-Setup-1.2.0.exe`.

Script installer: `installer\HeePOS.iss`.
Teks yang ditampilkan setelah instalasi: `installer\after-install.txt`.

## Catatan keamanan

- Installer dan aplikasi belum ditandatangani secara digital. Jika **Smart App Control** aktif, Windows dapat memblokir aplikasi. Gunakan PC yang SAC-nya tidak aktif atau tanda tangani aplikasi dengan sertifikat code signing yang dipercaya.
- Jangan pernah menyertakan `tools\SupportKey/support-key.private.pem` di installer atau komputer toko.
- Installer per pengguna tidak meminta hak administrator. Jika ingin memasang untuk semua pengguna, perlu penyesuaian kebijakan instalasi dan hak akses.
