# Checklist HeePOS 1.5.3 / skema 16

Status: validasi otomatis lulus; uji installer di Windows Sandbox, perangkat, dan signing belum.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 282 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 21 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`, 631 pemeriksaan).

## Belum dijalankan

- [ ] `tests/InstallerTest.ps1` di Windows Sandbox, termasuk upgrade dari 1.5.2 dengan data uji.
- [ ] Perangkat fisik (printer struk, scanner, laci kas, timbangan, layar pelanggan).
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
