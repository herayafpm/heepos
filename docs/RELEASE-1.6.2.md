# Rilis HeePOS 1.6.2 / skema 17

Tanggal rilis: 22 Desember 2026.

Status: rilis 1.6.2 diterbitkan dari branch `main` (merge commit `5d3f365`); tag `v1.6.2` dan GitHub Release diterbitkan. Installer tetap **unsigned** (Authenticode `NotSigned`) sesuai keputusan rilis, dengan manifest `update.json`/`update.json.sig` bertanda tangan kunci 1.6.1. Skema database tetap **17**; tidak ada perubahan data.

## Paket

- Installer `HeePOS-Setup-1.6.2.exe`, dibangun dari commit bersih `5d3f365` dengan `build-installer.ps1` memakai Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.541.614 byte. SHA256: `9b3b9be94888a53f852fcc0194c461e619279e3c0d56336f1211d20a4e288afe` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.6.2.0. `ProductVersion` aplikasi dan helper: `1.6.2+5d3f365c6cfbcb16d4312369d910df599d23f273`.
- `update.json` dan `update.json.sig`: manifest bertanda tangan RSA-PSS/SHA256 untuk `HeePOS-Setup-1.6.2.exe`.
- `tools/VerifyRelease.ps1` (tanpa mode unsigned): **22 pemeriksaan lulus**; laporan di `installer/output/verification-1.6.2.json`.

## Perubahan

- Rilis perawatan untuk pembaruan otomatis dari 1.6.1: paket installer disertai `update.json`/`update.json.sig` bertanda tangan; tidak ada perubahan perilaku aplikasi atau skema database.
- README kini memuat informasi upgrade manual dari HeePOS 1.6.0 (pasang installer versi baru sekali karena kunci pembaruan 1.6.0 berbeda, cocokkan SHA256, lalu pembaruan otomatis berikutnya dapat diverifikasi).

## Verifikasi

- Build Release `-warnaserror`: 0 warning, 0 error.
- 322 tes xUnit lulus; 638 pemeriksaan smoke lulus; 137 pemeriksaan matriks restore skema 2–17 lulus.
- `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1`, dan `tests/VersioningSelfTest.ps1` lulus.
- Build installer 1.6.2 final: verifikasi 22 pemeriksaan lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`); `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif.
- Uji E2E UI update otomatis di Windows Sandbox dengan paket final: **21/21 pemeriksaan lulus** — install baseline 1.6.1, login pemilik, buka **Pengaturan → Tentang**, klik **Periksa Pembaruan** (dialog "Pembaruan 1.6.2 tersedia" + catatan manifest tampil), klik **Pasang Pembaruan** (konfirmasi + info installer), updater senyap memasang 1.6.2, aplikasi 1.6.2 dijalankan ulang otomatis (`Mulai HeePOS 1.6.2` di log), dan data toko/pengaturan utuh.
- CI GitHub Actions PR #24 `verify` dan `package` lulus.

## Keputusan rilis unsigned dan batasan

- Installer/aplikasi/helper berstatus `NotSigned`; peringatan SmartScreen/Smart App Control dijelaskan di [panduan SmartScreen](panduan/14-peringatan-smartscreen.md).
- Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dilakukan.

## Upgrade dari 1.6.0 atau 1.6.1

- Dari 1.6.0: pasang installer 1.6.2 secara manual sekali (kunci pembaruan 1.6.0 lama); setelah itu pembaruan otomatis bertanda tangan dapat dipakai.
- Dari 1.6.1: gunakan **Pengaturan → Tentang → Periksa Pembaruan → Pasang Pembaruan** dengan folder sumber berisi installer 1.6.2, `update.json`, dan `update.json.sig`; atau pasang installer secara manual.
