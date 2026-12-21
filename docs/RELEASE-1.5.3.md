# Kandidat HeePOS 1.5.3 / skema 16

Tanggal: 21 Desember 2026.

Kandidat uji, bukan rilis produksi. Skema database tetap **16**; tidak ada perubahan data.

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
- CI "Build and smoke tests" lulus pada PR #15 dan `main` (`8bef1eb`).

## Belum diuji

- Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
- Tampilan wizard installer dan upgrade dengan aplikasi dibuka memakai data toko nyata (runner installer tidak membuka UI aplikasi).
- Authenticode produksi, `update.json.sig`, dan uji pembaruan end-to-end.

## Pembaruan dari 1.5.2

Jalankan installer 1.5.3 di atas 1.5.2; database tetap skema 16 dan tidak dimigrasikan.
