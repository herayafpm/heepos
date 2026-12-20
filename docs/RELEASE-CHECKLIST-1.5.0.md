# Checklist HeePOS 1.5.0 / skema 15

Status: validasi otomatis lulus; uji installer di Windows Sandbox, perangkat, tampilan manual, dan signing belum.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 282 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 20 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`).
- [x] Mode pembaruan wizard dicoba dengan salinan installer terpisah (AppId uji).

## Belum dijalankan

- [ ] `tests/InstallerTest.ps1` di Windows Sandbox, termasuk upgrade dari 1.4.0 dengan data uji.
- [ ] Upgrade dari 1.4.0 dengan data toko asli (migrasi skema 13/14 ke 15).
- [ ] Perangkat fisik (printer struk, scanner, laci kas, timbangan, layar pelanggan).
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
