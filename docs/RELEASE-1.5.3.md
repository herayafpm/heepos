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

## Pembaruan dari 1.5.2

Jalankan installer 1.5.3 di atas 1.5.2; database tetap skema 16 dan tidak dimigrasikan.
