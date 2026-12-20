# Checklist HeePOS 1.5.1 / skema 15

Status: validasi otomatis lulus; uji installer di Windows Sandbox, perangkat, dan signing belum.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 282 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 20 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`).
- [x] Tampilan form Catat Biaya dicek lewat screenshot.

## Belum dijalankan

- [ ] `tests/InstallerTest.ps1` di Windows Sandbox, termasuk upgrade dari 1.5.0 dengan data uji.
- [ ] Perangkat fisik (printer struk, scanner, laci kas, timbangan, layar pelanggan).
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
