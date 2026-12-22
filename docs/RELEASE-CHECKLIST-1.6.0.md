# Checklist HeePOS 1.6.0 / skema 17

Status: kandidat di branch `release/1.6.0` (PR #22) pada 22 Desember 2026; validasi kode, uji beban, build installer, verifikasi paket, uji negatif packaging, job CI `verify`/`package`, serta uji installer dan wizard/UI upgrade di Windows Sandbox lulus. Restore lintas mesin dengan data toko nyata/jalur interaktif, perangkat fisik, signing produksi, dan rilis GitHub belum dijalankan.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 320 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 22 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`, 637 pemeriksaan).
- [x] Matriks restore skema 2–17 lulus (137 pemeriksaan).
- [x] Uji beban `--perf 10000 50000` lulus seluruh ambang.
- [x] `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1` (20 skrip, PowerShell 5.1 dan 7.7.1), dan `tests/VersioningSelfTest.ps1` lulus.
- [x] Build installer 1.6.0 tanpa kunci privat dengan Inno Setup 6.7.4 lulus 19 pemeriksaan `tools/VerifyRelease.ps1 -AllowUnsignedManifest` (Authenticode `NotSigned`).
- [x] `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif pada salinan sementara; manifest/signature parsial atau tidak valid ditolak dan `installer/output` tidak berubah.
- [x] Job CI `verify` dan `package` di GitHub Actions lulus (commit `f368500`, run `50971948729`), termasuk build installer dan uji negatif packaging di runner.
- [x] `tests/InstallerTest.ps1` di Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin `qa`, tanpa .NET di PATH): **63 pemeriksaan lulus, 0 gagal** — instalasi baru, backup terenkripsi tanpa kunci ditolak, lima backup tidak valid ditolak sebelum instalasi, restore senyap skema 2–17 dengan `/RESTOREKEY` beserta cadangan `sebelum-restore-*`, restore invalid mempertahankan data dan binary, uninstall mempertahankan data, upgrade binary 1.5.4 → 1.6.0 mempertahankan database, dan uninstall sesudah upgrade.
- [x] Uji wizard/UI upgrade 1.5.4 → 1.6.0 di Windows Sandbox (akun standar `qa`, PowerShell 5.1): **Advanced 118 PASS/1 NOTE/0 gagal**, **OpenApp 113 PASS/3 NOTE/0 gagal**, **Clean 94 PASS/1 NOTE/0 gagal**. Data dibuat lewat UI 1.5.4 (akun pemilik, 3 produk, member, kas, penjualan Tunai + QRIS) lalu diverifikasi sesudah upgrade; Clean memindahkan data lama ke `HeePOS-cadangan-*` dan meminta pembuatan akun pemilik baru.
- [x] `tests/ui/UiUpgradeTest.ps1` `Select-Nav` diperbaiki agar memilih item sidebar lewat `SelectionItemPattern` dan `ScrollIntoView`, sehingga uji UI tidak bergantung pada klik koordinat/resolusi 1280×720.

## Belum dijalankan

- [ ] Restore lintas mesin Windows dengan data toko nyata dan jalur Pulihkan Data interaktif penuh dengan file backup `.db` (restore senyap skema 2–17 via installer di Sandbox sudah lulus dengan fixture sintetis).
- [ ] Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
- [ ] Authenticode produksi, `update.json.sig`, dan uji pembaruan end-to-end bertanda tangan.
- [ ] Tag `v1.6.0` dan publikasi rilis GitHub beserta `HeePOS-Setup-1.6.0.exe` serta `SHA256SUMS.txt`.
