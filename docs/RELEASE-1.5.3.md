# Rilis HeePOS 1.5.3 / skema 16

Tanggal rilis: 22 Desember 2026.

Rilis GitHub: tag `v1.5.3` (bukan pre-release, rilis terbaru). Skema database tetap **16**; tidak ada perubahan data.

## Paket

- Installer `HeePOS-Setup-1.5.3.exe`, dibangun dengan `build-installer.ps1`. Authenticode: `NotSigned`.
- SHA256: lihat `SHA256SUMS.txt`.
- Versi aplikasi, helper restore, dan installer: 1.5.3.0.

Checklist validasi: [RELEASE-CHECKLIST-1.5.3.md](RELEASE-CHECKLIST-1.5.3.md).

## Perubahan utama

- Perbaikan internal: `CashierViewModel`, `SettingsViewModel`, `SaleRepository`, dan `ProductRepository` dipecah menjadi `partial class` per bagian (`Cart`/`Checkout`, `Store`/`Backup`/`Payments`/`Security`/`Update`, `Returns`/`Helpers`, `Categories`/`Stock`) serta tipe pendukung ke berkas sendiri.
- Tidak ada perubahan perilaku aplikasi, fitur, maupun skema database. Daftar lengkap ada di [CHANGELOG](../CHANGELOG.md).

## Verifikasi

- Build solusi Release `-warnaserror`: 0 warning, 0 error.
- 282 tes xUnit lulus di Windows (21 Desember 2026).
- 631 pemeriksaan smoke lulus di Windows.
- `tests/InstallerTest.ps1` di Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin, PowerShell 5.1, tanpa .NET): **60 pemeriksaan lulus, 0 gagal**. Mencakup instalasi baru, penolakan backup terenkripsi tanpa kunci dan lima backup tidak valid sebelum instalasi, restore senyap skema 2–16 beserta cadangan `sebelum-restore-*`, sumber fixture tidak berubah, restore invalid mempertahankan data dan binary, uninstall mempertahankan data, upgrade 1.5.2 → 1.5.3 mempertahankan database, dan uninstall sesudah upgrade.
- Uji wizard/UI upgrade 1.5.2 → 1.5.3 di Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin `qa`, PowerShell 5.1): **118 pemeriksaan lulus, 0 gagal** (1 catatan: halaman Welcome dilewati karena wizard update langsung membuka halaman Update). Data dibuat lewat UI 1.5.2 — akun pemilik, 3 produk, 1 member, buka kas Rp 150.000, penjualan Tunai Rp 16.000 (bayar Rp 20.000, kembalian Rp 4.000) dan QRIS Rp 24.000 (konfirmasi manual) — lalu aplikasi ditutup dan installer 1.5.3 dijalankan interaktif: halaman Update menampilkan "Update from version 1.5.2 to 1.5.3.", opsi **Advanced** dipilih, halaman Restore Data, Backup Key, Clean Data (tidak dicentang), Additional Tasks, Ready to Update, Updating, dan "HeePOS Has Been Updated" tampil; Finish meluncurkan aplikasi 1.5.3. Sesudah upgrade, UI 1.5.3 menampilkan label versi 1.5.3, akun pemilik, ketiga produk beserta harganya, member, shift kas masih terbuka (kas awal Rp 150.000, "Kas seharusnya: Rp 166.000"), dan kedua invoice di Riwayat dengan metode serta total yang benar. Log aplikasi mencatat `Mulai HeePOS 1.5.3 (21 Desember 2026)`; 43 screenshot wizard/aplikasi diambil sebagai bukti (tidak di-commit).
- Uji wizard/UI mode **OpenApp** (aplikasi 1.5.2 masih terbuka saat wizard 1.5.3 dijalankan) di Windows Sandbox: **113 pemeriksaan lulus, 0 gagal**. Wizard menampilkan halaman "Preparing to Install" yang mendeteksi `HeePOS` dengan opsi "Automatically close the applications" terpilih; setelah Next, installer menutup aplikasi 1.5.2 (tanpa dialog konfirmasi, tercatat `Aplikasi ditutup` di log aplikasi), melanjutkan ke halaman Updating, dan setelah upgrade aplikasi 1.5.3 menampilkan semua data toko yang sama.
- Uji wizard/UI mode **Clean** (opsi Advanced + "Start with clean data" dicentang) di Windows Sandbox: **93 pemeriksaan lulus, 0 gagal**. Dialog konfirmasi "The app will start empty..." muncul, data lama dipindahkan ke `%LOCALAPPDATA%\HeePOS-cadangan-20261222-012039` (berisi `pos.db` 409.600 byte), dan aplikasi 1.5.3 baru meminta pembuatan akun pemilik. Catatan: halaman "Ready to Update" pada jalur ini masih menampilkan teks "Your store data is kept." meski data akan dikosongkan; tidak menghalangi proses.
- Runner uji wizard/UI ada di `tests/ui/`: `UiTestLib.ps1`, `UiUpgradeTest.ps1` (`-Mode Advanced|OpenApp|Clean`), `RunUiTest.ps1` (guest), dan `Start-UiSandbox.ps1` (host).
- CI "Build and smoke tests" lulus pada PR #15 dan `main` (`8bef1eb`).

## Belum diuji

- Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
- Authenticode produksi, `update.json.sig`, dan uji pembaruan end-to-end.

## Diketahui

- Pada jalur **Clean Data** di wizard upgrade, halaman "Ready to Update" masih menampilkan teks "Your store data is kept." meski data lama akan dipindahkan ke folder `HeePOS-cadangan-*`. Prosesnya sendiri sudah benar; teks sudah diperbaiki di [1.5.4](RELEASE-1.5.4.md).

## Pembaruan dari 1.5.2

Jalankan installer 1.5.3 di atas 1.5.2; database tetap skema 16 dan tidak dimigrasikan.
