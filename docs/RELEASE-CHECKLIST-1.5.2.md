# Checklist HeePOS 1.5.2 / skema 16

Status: validasi otomatis lulus; uji installer di Windows Sandbox, perangkat, dan signing belum.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 282 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 20 Desember 2026).
- [x] Smoke lulus di Windows (`tests/RunSmokeTest.ps1`), termasuk mengetik, Enter, dan hapus pilihan produk di PO.

## Belum dijalankan

- [ ] Pilihan produk dicoba langsung dengan mouse dan scanner fisik.
- [ ] `tests/InstallerTest.ps1` di Windows Sandbox, termasuk upgrade dari 1.5.1 dengan data uji.
- [ ] Perangkat fisik (printer struk, scanner, laci kas, timbangan, layar pelanggan).
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
