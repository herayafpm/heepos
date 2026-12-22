# Rilis HeePOS 1.6.1 / skema 17

Tanggal rilis: 22 Desember 2026.

Status: rilis 1.6.1 diterbitkan dari branch `main` (merge commit `f2fde67`); tag `v1.6.1` dan GitHub Release diterbitkan. Installer tetap **unsigned** (Authenticode `NotSigned`) sesuai keputusan rilis, tetapi manifest pembaruan `update.json`/`update.json.sig` kini **bertanda tangan** dengan pasangan kunci RSA-PSS 3072-bit baru. Skema database tetap **17**; tidak ada migrasi data baru.

## Paket

- Installer `HeePOS-Setup-1.6.1.exe`, dibangun dari commit bersih `f2fde67` dengan `build-installer.ps1` memakai Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.545.281 byte. SHA256: `0acb1e4a04e7640224fd9470c5805094405d06d08e10912b22b5ff6b4f2479d0` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.6.1.0. `ProductVersion` aplikasi dan helper: `1.6.1+f2fde67fc7b04aacbc2479a19b5e65b35f6e02aa`.
- `update.json` dan `update.json.sig`: manifest bertanda tangan RSA-PSS/SHA256 untuk `HeePOS-Setup-1.6.1.exe`; public key baru tertanam di `src/HeePOS/Resources/update-public.pem`.
- `tools/VerifyRelease.ps1` (tanpa mode unsigned): **22 pemeriksaan lulus**; laporan di `installer/output/verification-1.6.1.json`. Mode default mewajibkan manifest bertanda tangan dan memverifikasi signature dengan public key embedded.

## Perubahan

- Pembaruan otomatis: pasangan kunci RSA-PSS baru (3072-bit) dibuat untuk menandatangani manifest `update.json`; public key baru tertanam di aplikasi dan private key disimpan lokal di `tools/UpdateKey/update-key.private.pem` (di-ignore Git, tidak boleh dibagikan/di-commit). Kunci ini harus dicadangkan agar rilis berikutnya tetap dapat ditandatangani.
- Upgrade dari 1.6.0 ke 1.6.1 dilakukan **manual sekali** dengan installer karena binary 1.6.0 masih memakai public key lama. Setelah 1.6.1 terpasang, pembaruan otomatis bertanda tangan ke versi berikutnya dapat diverifikasi.
- `build-installer.ps1` menerima `-UpdateNotes` opsional dan memakai catatan rilis yang lebih netral untuk manifest pembaruan.

## Verifikasi

- Build Release `-warnaserror`: 0 warning, 0 error.
- 322 tes xUnit lulus; 638 pemeriksaan smoke lulus; 137 pemeriksaan matriks restore skema 2–17 lulus.
- `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1` (20 skrip, PowerShell 5.1 dan 7.7.1), dan `tests/VersioningSelfTest.ps1` lulus.
- Build installer 1.6.1 dengan kunci update lokal: verifikasi rilis **22 pemeriksaan lulus**, `Manifest: bertanda tangan`, `Authenticode: NotSigned`; `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif.
- Uji E2E update otomatis di Windows Sandbox: **11/11 langkah lulus** — install baseline 1.6.1, seed data lewat harness 1.6.1, `UpdateService.Check` menerima manifest 1.6.2 bertanda tangan dan checksum cocok, `UpdateService.Apply` menjalankan installer senyap ke versi 1.6.2, aplikasi 1.6.2 dijalankan ulang tercatat di log, dan data toko (pengaturan, produk, penanda) utuh. Paket 1.6.2 yang dipakai hanya build uji sementara, bukan rilis.
- CI GitHub Actions untuk PR #23: job `verify` dan `package` lulus (termasuk build installer dan uji negatif packaging).

## Keputusan rilis unsigned dan batasan

- Installer/aplikasi/helper berstatus `NotSigned`; peringatan SmartScreen/Smart App Control dijelaskan di [panduan SmartScreen](panduan/14-peringatan-smartscreen.md).
- Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dilakukan.

## Upgrade dari 1.6.0

Jalankan installer 1.6.1 secara manual di atas 1.6.0; data toko dipertahankan dan skema tetap 17. Setelah itu, folder sumber pembaruan dapat berisi installer versi berikutnya beserta `update.json` dan `update.json.sig` yang ditandatangani kunci pembaruan 1.6.1.
