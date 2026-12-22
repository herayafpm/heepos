# Rilis HeePOS 1.6.0 / skema 17

Tanggal rilis: 22 Desember 2026.

Status: rilis 1.6.0 diterbitkan dari branch `main` (commit kode `09f8ba5`); tag `v1.6.0` dan GitHub Release diterbitkan. Rilis ini **unsigned** tanpa manifest update bertanda tangan atas keputusan pemilik. Skema database naik dari 16 ke **17**; migrasi hanya menambah indeks katalog produk dan tidak mengubah data lama.

## Paket

- Installer `HeePOS-Setup-1.6.0.exe`, dibangun dari commit bersih `09f8ba5` dengan `build-installer.ps1` memakai Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.533.877 byte. SHA256: `31e562b6806b14e5750f73756bad15bf1edda5e4fecbd935eac0c89b5424eca4` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.6.0.0. `ProductVersion` aplikasi dan helper: `1.6.0+09f8ba5734d0a22d05dd60039df87334f8898d60`.
- `tools/VerifyRelease.ps1 -AllowUnsignedManifest`: **19 pemeriksaan lulus**; laporan di `installer/output/verification-1.6.0.json`. Mode default verifikasi tetap menolak paket tanpa manifest bertanda tangan.
- `tests/PackagingVerificationSelfTest.ps1`: **5 pemeriksaan negatif lulus** pada salinan sementara; folder `installer/output` tidak berubah.

Checklist validasi: [RELEASE-CHECKLIST-1.6.0.md](RELEASE-CHECKLIST-1.6.0.md).

## Perubahan utama

- Keamanan: izin `backup.key` diperketat secara deterministik saat kunci dibuat dan diterapkan ulang saat aplikasi dibuka untuk instalasi lama. Hanya pengguna Windows aktif yang tersisa; pewarisan serta ACE eksplisit lain (termasuk `SYSTEM` dan `Administrators` pada runner/administrator) dihapus.
- Keamanan: kunci otomatis sesi operator saat idle tersedia sebagai opsi di **Pengaturan → Keamanan** (bawaan nonaktif, 0–480 menit); keranjang tersimpan tidak dihapus.
- Keamanan: backup baru memakai kontainer bertahap `HEEPOS-BACKUP-2` (blok 1 MiB, AES-256-GCM per blok dengan nonce turunan dan AAD terikat); backup `HEEPOS-BACKUP-1` dan plaintext lama tetap dapat dipulihkan.
- Keamanan/audit: keluar sesi (`operator.logout`) dan kunci idle (`operator.idle.lock`) tercatat di audit; kegagalan audit tidak membuat sesi tetap terbuka.
- Installer: halaman **Pulihkan Data** kini memvalidasi backup dan menampilkan konfirmasi setelah kunci dipilih di halaman **Backup Key**, sehingga backup terenkripsi dari komputer lain dapat dipulihkan lewat wizard interaktif.
- Performa: skema 17 menambah indeks `ix_products_catalog` dan `ix_products_active_catalog`; jalur katalog produk aktif, nonaktif, dan pencarian dipisah agar urutan tidak memindai seluruh tabel.
- Pembatalan: `ProductRepository.GetAll`/`Search` dan `TextReportExcel.Write` menerima `CancellationToken`; ekspor Excel laporan teks berjalan di latar dengan progres, tombol Batalkan, dan penggantian berkas atomik lewat berkas sementara.
- Katalog: `ProductsViewModel` memuat halaman produk di latar dengan `CancellationToken`; permintaan lama dibatalkan saat pencarian/paginasi berubah, hasil basi diabaikan, tombol halaman dinonaktifkan selama pemuatan, dan refresh sesudah menyimpan produk menunggu data terbaru sebelum memilih ulang produk.
- Perawatan/rilis: versi bersumber tunggal dari `Directory.Build.props`; `tools/BumpRelease.ps1`, `tools/CheckVersionConsistency.ps1`, dan `tests/VersioningSelfTest.ps1` tersedia dan dijalankan di CI. Job `package` CI memeriksa sintaks semua skrip PowerShell, memasang Inno Setup 6.7.4 terverifikasi SHA256, membangun installer tanpa kunci privat, memverifikasi paket, lalu menjalankan uji negatif packaging.

Daftar lengkap ada di [CHANGELOG](../CHANGELOG.md).

## Verifikasi

- Build solusi Release `-warnaserror`: 0 warning, 0 error.
- 322 tes xUnit lulus di Windows (22 Desember 2026).
- 638 pemeriksaan smoke lulus di Windows.
- 137 pemeriksaan matriks restore skema 2–17 lulus, termasuk skema 17.
- Uji beban `--perf 10000 50000` lulus seluruh ambang: impor Excel 10.000 produk 3.259 ms, muat semua produk 90 ms, halaman katalog tengah 8 ms, produk terlaris 365 hari 939 ms, snapshot laporan 1.363 ms, ekspor Excel 168 ms, cari riwayat 257 ms, backup database besar 3.370 ms (batas 60.000 ms).
- `tools/CheckVersionConsistency.ps1` lulus; `tools/CheckPowerShellScripts.ps1` lulus untuk 20 skrip di PowerShell 5.1 dan 7.7.1; `tests/VersioningSelfTest.ps1` lulus.
- `tests/PackagingVerificationSelfTest.ps1` lulus: mode default menolak paket tanpa manifest, kontrol positif lolos dengan `-AllowUnsignedManifest`, serta manifest saja, signature saja, dan signature tidak valid tetap ditolak.
- CI GitHub Actions untuk PR #22 (merge commit `09f8ba5`): job `verify` lulus (322 xUnit, smoke, matriks restore skema 2–17) dan job `package` lulus (sintaks skrip, uji versi/bump, Inno Setup 6.7.4, build installer, verifikasi paket, uji negatif packaging).
- Uji installer final di Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin `qa`, tanpa .NET di PATH): `tests/InstallerTest.ps1` **63/63 pemeriksaan lulus** — instalasi baru, penolakan backup terenkripsi tanpa kunci dan lima backup tidak valid, restore senyap skema 2–17 dengan `/RESTOREKEY` beserta cadangan `sebelum-restore-*`, restore invalid mempertahankan data/binary, uninstall mempertahankan data, upgrade binary 1.5.4 → 1.6.0, dan uninstall sesudah upgrade.
- Uji wizard/UI upgrade 1.5.4 → 1.6.0 di Windows Sandbox dengan installer final (akun standar `qa`, PowerShell 5.1): **Advanced 118 PASS/1 NOTE/0 gagal**, **OpenApp 113 PASS/3 NOTE/0 gagal**, dan **Clean 94 PASS/1 NOTE/0 gagal**. Data toko dibuat lewat UI 1.5.4 lalu diverifikasi sesudah upgrade; Clean memindahkan data lama ke `HeePOS-cadangan-*` dan menampilkan pembuatan akun pemilik baru.
- Uji restore lintas mesin Windows + wizard **Pulihkan Data** interaktif di dua sesi Windows Sandbox terpisah (data toko dibuat lewat UI 1.5.4: pemilik, 3 produk, member, kas terbuka, penjualan Tunai + QRIS; backup dibuat lewat tombol **Backup Sekarang** berformat `HEEPOS-BACKUP-1`, lalu dipulihkan dengan `backup.key` lewat wizard 1.6.0 di Sandbox target bersih): **52 PASS/1 NOTE/0 gagal** — halaman Restore Data → Backup Key → konfirmasi → instalasi/restore, login pemilik, produk/harga, member, kas, dan riwayat Tunai/QRIS utuh; bug urutan validasi yang ditemukan pada percobaan pertama sudah diperbaiki di `installer/HeePOS.iss`.
- Setelah perubahan katalog asinkron, uji UI `Advanced` diulang dengan installer final `48dbe28`: **118 PASS/1 NOTE/0 gagal**.

## Keputusan rilis unsigned dan batasan

- Pemilik memilih menerbitkan rilis 1.6.0 tanpa sertifikat Authenticode produksi. Installer, aplikasi, dan helper berstatus `NotSigned`; peringatan dan langkah SmartScreen/Smart App Control dijelaskan di [panduan SmartScreen](panduan/14-peringatan-smartscreen.md).
- `update.json` dan `update.json.sig` tidak disertakan karena kunci privat update tidak tersedia; pembaruan otomatis dari paket rilis ini tidak dikonfigurasi. Upgrade manual dilakukan dengan menjalankan installer 1.6.0.
- Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum diuji.
- Uji pembaruan end-to-end bertanda tangan tidak dilakukan.

## Pembaruan dari 1.5.4

Jalankan installer 1.6.0 di atas 1.5.4; database dimigrasikan otomatis ke skema 17 (hanya menambah dua indeks katalog, data lama tidak diubah) dengan cadangan pra-migrasi seperti biasa. Backup dari 1.6.0 tidak dapat dibuka oleh aplikasi skema lama; gunakan 1.6.0 atau lebih baru untuk memulihkannya.
