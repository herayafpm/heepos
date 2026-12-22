# Kandidat Rilis HeePOS 1.6.0 / skema 17

Tanggal kandidat: 22 Desember 2026.

Status: kandidat di branch `release/1.6.0` (PR #22, kode commit `f368500`); job CI `verify` dan `package` lulus. Tag `v1.6.0` dan rilis GitHub belum diterbitkan. Skema database naik dari 16 ke **17**; migrasi hanya menambah indeks katalog produk dan tidak mengubah data lama.

## Paket

- Installer `HeePOS-Setup-1.6.0.exe`, dibangun lokal dari commit bersih `f368500` dengan `build-installer.ps1` memakai Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.535.605 byte. SHA256: `f8e5785801268d917f19760b1f96c0900e3e51cddfd08c3954677e7f942cbf72` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.6.0.0. `ProductVersion` aplikasi dan helper: `1.6.0+f3685008d24153e2b1d27da496539463afeb20e3`.
- `tools/VerifyRelease.ps1 -AllowUnsignedManifest`: **19 pemeriksaan lulus**; laporan di `installer/output/verification-1.6.0.json`. Mode default verifikasi tetap menolak paket tanpa manifest bertanda tangan.
- `tests/PackagingVerificationSelfTest.ps1`: **5 pemeriksaan negatif lulus** pada salinan sementara; folder `installer/output` tidak berubah.

Checklist validasi: [RELEASE-CHECKLIST-1.6.0.md](RELEASE-CHECKLIST-1.6.0.md).

## Perubahan utama

- Keamanan: izin `backup.key` diperketat secara deterministik saat kunci dibuat dan diterapkan ulang saat aplikasi dibuka untuk instalasi lama. Hanya pengguna Windows aktif yang tersisa; pewarisan serta ACE eksplisit lain (termasuk `SYSTEM` dan `Administrators` pada runner/administrator) dihapus.
- Keamanan: kunci otomatis sesi operator saat idle tersedia sebagai opsi di **Pengaturan → Keamanan** (bawaan nonaktif, 0–480 menit); keranjang tersimpan tidak dihapus.
- Keamanan: backup baru memakai kontainer bertahap `HEEPOS-BACKUP-2` (blok 1 MiB, AES-256-GCM per blok dengan nonce turunan dan AAD terikat); backup `HEEPOS-BACKUP-1` dan plaintext lama tetap dapat dipulihkan.
- Keamanan/audit: keluar sesi (`operator.logout`) dan kunci idle (`operator.idle.lock`) tercatat di audit; kegagalan audit tidak membuat sesi tetap terbuka.
- Performa: skema 17 menambah indeks `ix_products_catalog` dan `ix_products_active_catalog`; jalur katalog produk aktif, nonaktif, dan pencarian dipisah agar urutan tidak memindai seluruh tabel.
- Pembatalan: `ProductRepository.GetAll`/`Search` dan `TextReportExcel.Write` menerima `CancellationToken`; ekspor Excel laporan teks berjalan di latar dengan progres, tombol Batalkan, dan penggantian berkas atomik lewat berkas sementara.
- Perawatan/rilis: versi bersumber tunggal dari `Directory.Build.props`; `tools/BumpRelease.ps1`, `tools/CheckVersionConsistency.ps1`, dan `tests/VersioningSelfTest.ps1` tersedia dan dijalankan di CI. Job `package` CI memeriksa sintaks semua skrip PowerShell, memasang Inno Setup 6.7.4 terverifikasi SHA256, membangun installer tanpa kunci privat, memverifikasi paket, lalu menjalankan uji negatif packaging.

Daftar lengkap ada di [CHANGELOG](../CHANGELOG.md).

## Verifikasi

- Build solusi Release `-warnaserror`: 0 warning, 0 error.
- 320 tes xUnit lulus di Windows (22 Desember 2026).
- 637 pemeriksaan smoke lulus di Windows.
- 137 pemeriksaan matriks restore skema 2–17 lulus, termasuk skema 17.
- Uji beban `--perf 10000 50000` lulus seluruh ambang: impor Excel 10.000 produk 3.259 ms, muat semua produk 90 ms, halaman katalog tengah 8 ms, produk terlaris 365 hari 939 ms, snapshot laporan 1.363 ms, ekspor Excel 168 ms, cari riwayat 257 ms, backup database besar 3.370 ms (batas 60.000 ms).
- `tools/CheckVersionConsistency.ps1` lulus; `tools/CheckPowerShellScripts.ps1` lulus untuk 20 skrip di PowerShell 5.1 dan 7.7.1; `tests/VersioningSelfTest.ps1` lulus.
- `tests/PackagingVerificationSelfTest.ps1` lulus: mode default menolak paket tanpa manifest, kontrol positif lolos dengan `-AllowUnsignedManifest`, serta manifest saja, signature saja, dan signature tidak valid tetap ditolak.
- Uji lintas OS di WSL 2 Ubuntu 24.04 (Windows 11 Pro, WSL 2.3.24.0): `PosRestoreTool` native `linux-x64` yang dibangun dari source bersama lulus **29/29 pemeriksaan** — validasi backup terenkripsi `HEEPOS-BACKUP-2` dengan kunci eksplisit, restore ke data dir target baru, impor kunci sumber, restore ke target dengan `backup.key` berbeda (rekey ke kunci lokal target tanpa menimpa kunci target), restore ulang di atas database lama beserta cadangan `sebelum-restore-*`, database hasil restore tetap terenkripsi dan valid tanpa kunci eksplisit, serta penolakan kunci hilang/salah dan backup rusak. Ini bukan pengganti uji restore lintas mesin Windows/VM bersih, jalur installer `/RESTOREFILE`, atau jalur Pulihkan Data interaktif.
- CI GitHub Actions run `50971948729` pada commit `f368500`: job `verify` lulus (320 xUnit, smoke, matriks restore skema 2–17) dan job `package` lulus (sintaks skrip, uji versi/bump, Inno Setup 6.7.4, build installer, verifikasi paket, uji negatif packaging).

## Belum diuji

- Instalasi baru, upgrade 1.5.4 → 1.6.0, dan uninstall pada VM/PC bersih (Windows Sandbox belum aktif di mesin ini; fitur `Containers-DisposableClientVM` nonaktif dan memerlukan hak admin + reboot untuk mengaktifkannya).
- Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
- Restore lintas mesin Windows dan jalur Pulihkan Data interaktif penuh dengan file backup `.db` (restore engine sudah diuji lintas OS di WSL; lihat Verifikasi).
- Authenticode produksi, `update.json.sig`, dan uji pembaruan end-to-end bertanda tangan.

## Pembaruan dari 1.5.4

Jalankan installer 1.6.0 di atas 1.5.4; database dimigrasikan otomatis ke skema 17 (hanya menambah dua indeks katalog, data lama tidak diubah) dengan cadangan pra-migrasi seperti biasa. Backup dari 1.6.0 tidak dapat dibuka oleh aplikasi skema lama; gunakan 1.6.0 atau lebih baru untuk memulihkannya.
