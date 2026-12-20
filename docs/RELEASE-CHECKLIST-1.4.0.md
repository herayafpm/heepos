# Checklist HeePOS 1.4.0 / skema 13

Status: validasi otomatis lulus; validasi perangkat, tampilan manual, dan signing belum.

## Sudah lulus

- [x] Build Release (solusi): 0 warning/0 error.
- [x] 259 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 20 Desember 2026).
- [x] 602 pemeriksaan smoke lulus di Windows (`tests/RunSmokeTest.ps1`).

## Belum dijalankan

- [ ] `tests/InstallerTest.ps1` di Windows Sandbox.
- [ ] Upgrade 1.3.0 → 1.4.0: data utuh, aplikasi terbuka, uninstall tidak menghapus data.
- [ ] Cek mata: popup detail dan pembayaran di layar PC toko (termasuk layar kecil).
- [ ] Perangkat fisik (lihat daftar di [checklist 1.3.0](RELEASE-CHECKLIST-1.3.0.md)).
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
