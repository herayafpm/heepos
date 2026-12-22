# Rilis HeePOS 1.5.4 / skema 16

Tanggal rilis: 22 Desember 2026.

Rilis GitHub: tag `v1.5.4` (bukan pre-release, rilis terbaru). Skema database tetap **16**; tidak ada perubahan data.

## Paket

- Installer `HeePOS-Setup-1.5.4.exe`, dibangun dengan `build-installer.ps1`. Authenticode: `NotSigned`.
- Ukuran: 76.536.323 byte. SHA256: `5c3356918436c5f8fbabc8bc1847e8546835064ad4df3ca56fac5b6c4301f588` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.5.4.0.

Checklist validasi: [RELEASE-CHECKLIST-1.5.4.md](RELEASE-CHECKLIST-1.5.4.md).

## Perubahan utama

- Installer: halaman **Siap Memperbarui** kini menjelaskan pilihan mode pembaruan:
  - bawaan: "Data toko tetap tersimpan."
  - Data Bersih: "Data toko lama akan dipindahkan ke folder HeePOS-cadangan dan aplikasi mulai kosong."
  - Pulihkan Data: "Data toko yang ada akan dicadangkan, lalu diganti dengan data dari file backup."
- Teks tersedia dalam bahasa Indonesia dan Inggris; tidak ada perubahan fitur, perilaku aplikasi, maupun skema database. Daftar lengkap ada di [CHANGELOG](../CHANGELOG.md).

## Verifikasi

- Build solusi Release `-warnaserror`: 0 warning, 0 error.
- 282 tes xUnit lulus di Windows (22 Desember 2026).
- 631 pemeriksaan smoke lulus di Windows.
- `tests/InstallerTest.ps1` di Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin, PowerShell 5.1, tanpa .NET): **60 pemeriksaan lulus, 0 gagal** — instalasi baru, penolakan backup tidak valid, restore senyap skema 2–16, uninstall mempertahankan data, upgrade 1.5.3 → 1.5.4 mempertahankan database, dan uninstall sesudah upgrade.
- `tests/ui/` di Windows Sandbox (akun standar non-admin `qa`, PowerShell 5.1), upgrade 1.5.3 → 1.5.4 dengan data toko dibuat lewat UI:
  - Mode **Advanced** (data dipertahankan): **118/118 lulus**; halaman Ready menampilkan teks bawaan "Your store data is kept."
  - Mode **OpenApp** (aplikasi 1.5.3 masih terbuka): **113/113 lulus**; halaman "Preparing to Install" mendeteksi HeePOS, installer menutup aplikasi, data tetap utuh.
  - Mode **Clean** (Data Bersih): **94/94 lulus**; halaman Ready menampilkan teks Clean, "Your store data is kept." tidak muncul, data lama pindah ke `HeePOS-cadangan-*`, dan 1.5.4 meminta akun pemilik baru.
- CI "Build and smoke tests" lulus pada PR rilis 1.5.4.

## Belum diuji

- Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
- Jalur Pulihkan Data interaktif penuh dengan file backup `.db` (teks Ready-nya sudah dikompilasi dan lolos kompilasi installer; restore senyap diuji di `InstallerTest.ps1`).
- Authenticode produksi, `update.json.sig`, dan uji pembaruan end-to-end.

## Pembaruan dari 1.5.3

Jalankan installer 1.5.4 di atas 1.5.3; database tetap skema 16 dan tidak dimigrasikan. Tidak ada perubahan data.
