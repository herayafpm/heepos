# Rilis HeePOS 1.11.1 / skema 22

Tanggal rilis: 23 Desember 2026.

Status: rilis 1.11.1 diterbitkan dari branch `main` (commit versi `5a7d397`); tag `v1.11.1` dan GitHub Release diterbitkan. Installer **unsigned** (Authenticode `NotSigned`), manifest `update.json`/`update.json.sig` bertanda tangan kunci RSA-PSS 3072-bit 1.6.1. Tidak ada perubahan skema database (tetap skema 22) dan tidak ada migrasi data.

## Paket

- Installer `HeePOS-Setup-1.11.1.exe`, dibangun dari commit `5a7d397` dengan Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.665.385 byte. SHA256: `f838fe8ce22af8a4255363758a54b019c1a5f93da9be8e74429f6990ddc9f906` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.11.1.0. `ProductVersion`: `1.11.1`.
- `update.json` dan `update.json.sig`: manifest bertanda tangan RSA-PSS/SHA256 untuk `HeePOS-Setup-1.11.1.exe`.
- `tools/VerifyRelease.ps1` (tanpa mode unsigned): **22 pemeriksaan lulus**; laporan di `installer/output/verification-1.11.1.json` (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).

## Perubahan

- **Sidebar lebih ringkas**: menu utama (Beranda, Kasir, Riwayat, Laporan, Kas, Pengaturan) tampil langsung; menu lain dikelompokkan ke tiga grup dropdown (**Inventaris**, **Penjualan**, **Operasional**) dengan perilaku accordion yang terbuka otomatis saat halaman di dalamnya dipilih. Item menu satu baris, grup tanpa akses disembunyikan untuk kasir, dan bug wheel-scroll diperbaiki untuk seluruh area sidebar.
- **Mode Kasir layar penuh tanpa sidebar**: jendela Kasir otomatis tanpa bingkai dan maximized penuh dengan kolom sidebar 0; tombol **Menu** di header membuka sidebar sementara untuk berpindah halaman. Memilih halaman lain memulihkan bingkai, ukuran, dan sidebar jendela normal.
- **Layar pelanggan (monitor 2) dirombak**: header toko dengan jam dan tanggal real-time, daftar belanja responsif dengan kolom proporsional dan scroll otomatis ke item terakhir, ringkasan subtotal/diskon/pajak/pembulatan, jumlah item dan pcs, banner member, QRIS 240 px, panel terima kasih, serta tampilan kosong yang jelas. Total nominal memakai `Viewbox` agar tetap muat pada layar 1280×720 maupun 1024×768.
- Tidak ada perubahan skema database; data dan pengaturan tetap kompatibel dengan 1.11.0.

## Verifikasi

- Build Release `-warnaserror`: 0 warning, 0 error.
- 358 tes xUnit lulus.
- 681 pemeriksaan smoke lulus, termasuk pemeriksaan mode Kasir layar penuh, pemulihan jendela, dan elemen layar pelanggan.
- 172 pemeriksaan matriks restore skema 2–22 lulus.
- `tools/CheckVersionConsistency.ps1` (1.11.1) dan `tools/CheckPowerShellScripts.ps1` (20 skrip valid) lulus; `tests/VersioningSelfTest.ps1` lulus.
- Build installer 1.11.1 final: 22 pemeriksaan verifikasi rilis lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`); `tests/PackagingVerificationSelfTest.ps1` lulus.
- Catatan CI: budget GitHub Actions repositori masih habis sehingga CI tidak dijalankan; verifikasi dilakukan lokal lengkap di atas.

## Batasan

- Perubahan UI belum diuji pada monitor kedua fisik/perangkat toko nyata; tangkapan layar panduan belum tentu mencerminkan tampilan 1.11.1.
- Uji E2E auto-update terhadap rilis publik GitHub nyata menunggu repositori dijadikan publik.
- Batasan fungsional 1.11.0 tetap berlaku: laporan konsolidasi lintas database outlet belum otomatis, perubahan master setelah database outlet dibuat tidak otomatis tersebar, retur pemasok terminal disinkronkan sebagai nilai finansial, konflik master memakai jam `updated_at`, dan TLS memakai sertifikat self-signed.
