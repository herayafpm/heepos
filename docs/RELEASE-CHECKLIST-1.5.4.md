# Checklist HeePOS 1.5.4 / skema 16

Status: rilis 1.5.4 diterbitkan 22 Desember 2026; validasi otomatis, uji installer, dan uji wizard/UI upgrade di Windows Sandbox lulus; validasi perangkat dan signing belum.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 282 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 22 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`, 631 pemeriksaan).
- [x] `tests/InstallerTest.ps1` di Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin,
  PowerShell 5.1, tanpa .NET): **60 pemeriksaan lulus, 0 gagal** — pasang baru, penolakan backup
  tidak valid sebelum instalasi, restore senyap skema 2–16, uninstall mempertahankan data,
  upgrade 1.5.3 → 1.5.4 mempertahankan database, dan uninstall sesudah upgrade.
- [x] Uji wizard/UI upgrade 1.5.3 → 1.5.4 di Windows Sandbox: **Advanced 118/118**, **OpenApp
  113/113**, **Clean 94/94** lulus. Data dibuat lewat UI 1.5.3 (pemilik, 3 produk, member, kas
  Rp 150.000, penjualan Tunai Rp 16.000 dan QRIS Rp 24.000). Halaman Ready menampilkan teks
  sesuai mode; mode Clean tidak lagi menampilkan "Your store data is kept." dan data lama pindah
  ke `HeePOS-cadangan-*`.
- [x] Rilis GitHub `v1.5.4` diterbitkan sebagai rilis terbaru (bukan pre-release) dengan aset
  `HeePOS-Setup-1.5.4.exe` dan `SHA256SUMS.txt`.

## Belum dijalankan

- [ ] Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan).
- [ ] Jalur Pulihkan Data interaktif penuh dengan file backup `.db`.
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
