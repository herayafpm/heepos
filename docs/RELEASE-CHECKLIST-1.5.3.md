# Checklist HeePOS 1.5.3 / skema 16

Status: rilis 1.5.3 diterbitkan 22 Desember 2026; validasi otomatis, uji installer, dan uji wizard/UI upgrade di Windows Sandbox lulus; validasi perangkat dan signing belum.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 282 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 21 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`, 631 pemeriksaan).
- [x] `tests/InstallerTest.ps1` di Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin,
  PowerShell 5.1, tanpa .NET): **60 pemeriksaan lulus, 0 gagal** — pasang baru, penolakan backup
  terenkripsi tanpa kunci dan lima backup tidak valid sebelum instalasi, restore senyap skema 2–16
  dengan cadangan `sebelum-restore-*`, sumber tidak berubah, restore invalid mempertahankan data dan
  binary, uninstall mempertahankan data, upgrade 1.5.2 → 1.5.3 mempertahankan database, dan uninstall
  sesudah upgrade. SHA256 installer cocok dengan `SHA256SUMS.txt`.
- [x] Uji wizard/UI upgrade 1.5.2 → 1.5.3 di Windows Sandbox (Windows 11 NT 10.0.26100, akun
  standar non-admin `qa`, PowerShell 5.1): **118 pemeriksaan lulus, 0 gagal** — data dibuat lewat
  UI 1.5.2 (pemilik, 3 produk, member, kas Rp 150.000, penjualan Tunai Rp 16.000 dan QRIS
  Rp 24.000), aplikasi ditutup, wizard 1.5.3 interaktif dengan opsi Advanced melewati halaman
  Update/Restore Data/Backup Key/Clean Data/Additional Tasks/Ready to Update/Updating/selesai,
  lalu aplikasi 1.5.3 menampilkan semua data yang sama (produk, member, kas, riwayat transaksi).
- [x] Uji wizard/UI mode OpenApp (aplikasi 1.5.2 masih terbuka): **113 pemeriksaan lulus, 0 gagal**
  — halaman "Preparing to Install" mendeteksi HeePOS, installer menutup aplikasi, update selesai,
  dan data toko tetap utuh di 1.5.3.
- [x] Uji wizard/UI mode Clean (opsi Advanced + "Start with clean data"): **93 pemeriksaan lulus,
  0 gagal** — data lama dipindah ke `HeePOS-cadangan-*` (pos.db utuh), 1.5.3 meminta akun pemilik
  baru. Catatan: halaman Ready masih menulis "Your store data is kept." pada jalur ini.
- [x] Rilis GitHub `v1.5.3` diterbitkan sebagai rilis terbaru (bukan pre-release) dengan aset
  `HeePOS-Setup-1.5.3.exe` dan `SHA256SUMS.txt`.

## Belum dijalankan

- [ ] Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan).
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
