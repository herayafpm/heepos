# Checklist HeePOS 1.6.0 / skema 17

Status: rilis 1.6.0 diterbitkan 22 Desember 2026 (unsigned, keputusan pemilik) dari `main` commit `09f8ba5`; tag `v1.6.0` dan GitHub Release diterbitkan. Validasi kode, uji beban, build installer, verifikasi paket, uji negatif packaging, job CI `verify`/`package`, uji installer dan wizard/UI upgrade, serta uji restore lintas mesin + wizard Pulihkan Data interaktif di Windows Sandbox lulus.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 322 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 22 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`, 638 pemeriksaan).
- [x] Matriks restore skema 2–17 lulus (137 pemeriksaan).
- [x] Uji beban `--perf 10000 50000` lulus seluruh ambang.
- [x] `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1` (20 skrip, PowerShell 5.1 dan 7.7.1), dan `tests/VersioningSelfTest.ps1` lulus.
- [x] Build installer 1.6.0 final tanpa kunci privat dengan Inno Setup 6.7.4 lulus 19 pemeriksaan `tools/VerifyRelease.ps1 -AllowUnsignedManifest` (Authenticode `NotSigned`; SHA256 `31e562b6806b14e5750f73756bad15bf1edda5e4fecbd935eac0c89b5424eca4`).
- [x] `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif pada salinan sementara; manifest/signature parsial atau tidak valid ditolak dan `installer/output` tidak berubah.
- [x] Job CI `verify` dan `package` di GitHub Actions lulus (PR #22, merge commit `09f8ba5`), termasuk build installer dan uji negatif packaging di runner.
- [x] Katalog produk asinkron: `ProductsViewModel` memuat halaman di `Task.Run` dengan `CancellationToken`, membatalkan permintaan lama saat pencarian/paginasi berubah, mengabaikan hasil basi, menonaktifkan navigasi selama memuat, dan menunggu refresh sebelum memilih produk tersimpan; 2 tes xUnit baru + smoke pemeriksaan balapan pencarian lulus, dan UI `Advanced` diulang dengan installer final 118 PASS/1 NOTE/0 gagal.
- [x] `tests/InstallerTest.ps1` di Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin `qa`, tanpa .NET di PATH): **63 pemeriksaan lulus, 0 gagal** — instalasi baru, backup terenkripsi tanpa kunci ditolak, lima backup tidak valid ditolak sebelum instalasi, restore senyap skema 2–17 dengan `/RESTOREKEY` beserta cadangan `sebelum-restore-*`, restore invalid mempertahankan data dan binary, uninstall mempertahankan data, upgrade binary 1.5.4 → 1.6.0 mempertahankan database, dan uninstall sesudah upgrade.
- [x] Uji wizard/UI upgrade 1.5.4 → 1.6.0 di Windows Sandbox (akun standar `qa`, PowerShell 5.1): **Advanced 118 PASS/1 NOTE/0 gagal**, **OpenApp 113 PASS/3 NOTE/0 gagal**, **Clean 94 PASS/1 NOTE/0 gagal**. Data dibuat lewat UI 1.5.4 (akun pemilik, 3 produk, member, kas, penjualan Tunai + QRIS) lalu diverifikasi sesudah upgrade; Clean memindahkan data lama ke `HeePOS-cadangan-*` dan meminta pembuatan akun pemilik baru.
- [x] `tests/ui/UiUpgradeTest.ps1` `Select-Nav` diperbaiki agar memilih item sidebar lewat `SelectionItemPattern` dan `ScrollIntoView`, sehingga uji UI tidak bergantung pada klik koordinat/resolusi 1280×720.
- [x] Uji restore lintas mesin Windows + wizard **Pulihkan Data** interaktif di dua sesi Windows Sandbox (backup data toko asli buatan UI 1.5.4 via tombol **Backup Sekarang** + `backup.key`, dipulihkan ke 1.6.0 di Sandbox target bersih): **52 PASS/1 NOTE/0 gagal** — Restore Data → Backup Key → konfirmasi → restore, login pemilik, produk/harga, member, kas, dan riwayat Tunai/QRIS utuh.
- [x] Perbaikan installer: validasi backup + konfirmasi di halaman **Restore Data** dipindah ke halaman **Backup Key** setelah kunci dipilih, sehingga backup terenkripsi dari komputer lain tidak lagi gagal "Kunci backup tidak ditemukan" sebelum mencapai halaman kunci; installer final dibangun ulang dan seluruh uji Sandbox diulang (InstallerTest 63/63; Advanced 118 PASS, OpenApp 113 PASS, Clean 94 PASS, Restore 52 PASS; semuanya 0 gagal).

## Keputusan rilis unsigned

- [x] Pemilik memilih rilis 1.6.0 unsigned (tanpa Authenticode produksi) pada 22 Desember 2026; peringatan SmartScreen/Smart App Control didokumentasikan di `docs/panduan/14-peringatan-smartscreen.md`.
- [x] `update.json` dan `update.json.sig` tidak disertakan karena kunci privat update tidak tersedia; update otomatis dari paket rilis ini tidak dikonfigurasi, upgrade 1.5.4 → 1.6.0 dilakukan manual dengan installer.
- [x] Tag `v1.6.0` dan GitHub Release diterbitkan 22 Desember 2026 beserta `HeePOS-Setup-1.6.0.exe` dan `SHA256SUMS.txt`.

## Belum dijalankan

- [ ] Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
