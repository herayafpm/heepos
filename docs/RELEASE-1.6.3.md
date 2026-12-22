# Rilis HeePOS 1.6.3 / skema 17

Tanggal rilis: 22 Desember 2026.

Status: rilis 1.6.3 diterbitkan dari branch `main` (merge commit `b19e734`); tag `v1.6.3` dan GitHub Release diterbitkan. Installer tetap **unsigned** (Authenticode `NotSigned`), dengan manifest `update.json`/`update.json.sig` bertanda tangan kunci 1.6.1. Skema database tetap **17**; tidak ada perubahan data.

## Paket

- Installer `HeePOS-Setup-1.6.3.exe`, dibangun dari commit bersih `b19e734` dengan `build-installer.ps1` memakai Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.547.725 byte. SHA256: `9e4f8ff8361a6c055d8473c980e3afb617e16f0e3184e6d9266ac6a56e4fcee4` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.6.3.0. `ProductVersion` aplikasi dan helper: `1.6.3+b19e7345815379ea311bb4679d81918541b1a196`.
- `update.json` dan `update.json.sig`: manifest bertanda tangan RSA-PSS/SHA256 untuk `HeePOS-Setup-1.6.3.exe`.
- `tools/VerifyRelease.ps1` (tanpa mode unsigned): **22 pemeriksaan lulus**; laporan di `installer/output/verification-1.6.3.json`.

## Perubahan

- Pembaruan otomatis: sumber **GitHub Releases** ditambahkan di **Pengaturan → Tentang**:
  - Aplikasi memeriksa `https://github.com/<pemilik>/<repo>/releases/latest/download/update.json` dan `update.json.sig` (default repositori `herayafpm/heepos`, dapat diubah di Pengaturan).
  - Manifest diverifikasi dengan public key RSA-PSS yang tertanam; installer diunduh ke folder sementara dengan progress dan tombol Batalkan, lalu SHA256 diverifikasi sebelum pemasangan.
  - Mode folder lokal/USB/network tetap didukung. Instalasi lama yang sudah memakai folder tetap memakai folder; instalasi baru default ke GitHub Releases.
  - Pemeriksaan otomatis saat aplikasi dibuka mendukung kedua sumber.
- Dokumentasi: panduan pembaruan, README, dan panduan pengembang menjelaskan sumber GitHub Releases serta upgrade manual 1.6.0.

## Verifikasi

- Build Release `-warnaserror`: 0 warning, 0 error.
- 331 tes xUnit lulus, termasuk 9 tes baru sumber GitHub dengan HTTP handler stub: rilis bertanda tangan, unduh & verifikasi SHA256, progress, kunci salah/manifest diubah, validasi repositori, error HTTP/404, batas ukuran, versi sama/lebih lama, checksum tidak cocok, pembatalan unduhan, public key produksi menolak kunci uji, dan repositori dari pengaturan.
- 640 pemeriksaan smoke lulus, termasuk persistensi mode GitHub/repositori/folder.
- 137 pemeriksaan matriks restore skema 2–17 lulus.
- `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1`, dan `tests/VersioningSelfTest.ps1` lulus.
- Build installer 1.6.3 final: 22 pemeriksaan verifikasi rilis lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`); `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif.
- CI GitHub Actions PR #25 `verify` dan `package` lulus.

## Belum diuji

- End-to-end sumber GitHub terhadap rilis publik nyata di GitHub belum dijalankan karena repositori masih private; lapisan HTTP/URL `releases/latest/download` diuji dengan handler stub. Setelah repositori dijadikan publik, jalankan **Periksa Pembaruan** dari 1.6.3 ke rilis publik berikutnya dan verifikasi jalur unduh/pasang, termasuk repositori private menghasilkan pesan error yang jelas.
- Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dilakukan.

## Keputusan rilis unsigned dan batasan

- Installer/aplikasi/helper berstatus `NotSigned`; peringatan SmartScreen/Smart App Control dijelaskan di [panduan SmartScreen](panduan/14-peringatan-smartscreen.md).
- Upgrade dari 1.6.1/1.6.2 ke 1.6.3 dilakukan manual dengan installer atau lewat sumber folder lokal yang sudah ada; mulai 1.6.3 sumber GitHub Releases tersedia (setelah repositori publik).
