# Checklist HeePOS 1.6.0 / skema 17

Status: kandidat di branch `release/1.6.0` (PR #22) pada 22 Desember 2026; validasi kode, uji beban, build installer, verifikasi paket, uji negatif packaging, dan job CI `verify`/`package` lulus. Uji VM bersih, perangkat fisik, signing produksi, dan rilis GitHub belum dijalankan.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 320 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 22 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`, 637 pemeriksaan).
- [x] Matriks restore skema 2–17 lulus (137 pemeriksaan).
- [x] Uji beban `--perf 10000 50000` lulus seluruh ambang.
- [x] `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1` (20 skrip, PowerShell 5.1 dan 7.7.1), dan `tests/VersioningSelfTest.ps1` lulus.
- [x] Build installer 1.6.0 tanpa kunci privat dengan Inno Setup 6.7.4 lulus 19 pemeriksaan `tools/VerifyRelease.ps1 -AllowUnsignedManifest` (Authenticode `NotSigned`).
- [x] `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif pada salinan sementara; manifest/signature parsial atau tidak valid ditolak dan `installer/output` tidak berubah.
- [x] Uji restore lintas OS di WSL 2 Ubuntu 24.04 dengan `PosRestoreTool` native `linux-x64` (source bersama): 29/29 pemeriksaan lulus untuk backup `HEEPOS-BACKUP-2`, restore ke target baru, rekey ke kunci lokal target berbeda, restore di atas database lama beserta cadangan `sebelum-restore-*`, database hasil restore tetap terenkripsi, serta penolakan kunci hilang/salah dan backup rusak. Ini parsial: bukan pengganti uji restore lintas mesin Windows/VM bersih, installer `/RESTOREFILE`, atau jalur Pulihkan Data interaktif.
- [x] Job CI `verify` dan `package` di GitHub Actions lulus (commit `f368500`, run `50971948729`), termasuk build installer dan uji negatif packaging di runner.

## Belum dijalankan

- [ ] Instalasi baru, upgrade 1.5.4 → 1.6.0, Data Bersih, dan uninstall pada VM/PC bersih (Windows Sandbox belum aktif di mesin ini; `Containers-DisposableClientVM` nonaktif dan memerlukan hak admin + reboot).
- [ ] Restore lintas mesin Windows (klien Windows lain) dan jalur Pulihkan Data interaktif penuh dengan file backup `.db`; uji parsial lintas OS di WSL sudah lulus.
- [ ] Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
- [ ] Authenticode produksi, `update.json.sig`, dan uji pembaruan end-to-end bertanda tangan.
- [ ] Tag `v1.6.0` dan publikasi rilis GitHub beserta `HeePOS-Setup-1.6.0.exe` serta `SHA256SUMS.txt`.
