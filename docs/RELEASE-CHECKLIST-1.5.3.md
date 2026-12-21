# Checklist HeePOS 1.5.3 / skema 16

Status: validasi otomatis dan uji installer di Windows Sandbox lulus; validasi perangkat dan signing belum.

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

## Belum dijalankan

- [ ] Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan).
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
