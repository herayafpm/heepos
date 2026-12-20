# Checklist HeePOS 1.4.0 / skema 13

Status: validasi otomatis dan uji installer di Windows Sandbox lulus; validasi perangkat, tampilan manual, dan signing belum.

## Sudah lulus

- [x] Build Release (solusi): 0 warning/0 error.
- [x] 259 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 20 Desember 2026).
- [x] 602 pemeriksaan smoke lulus di Windows (`tests/RunSmokeTest.ps1`).

- [x] `tests/InstallerTest.ps1` di Windows Sandbox, akun non-admin tanpa .NET: 0 gagal (pasang baru,
  restore backup skema 2–13, backup rusak ditolak, upgrade dari 1.3.0, uninstall mempertahankan data).
- [x] Sandbox: 1.3.0 dipasang dan dibuka, lalu ditimpa 1.4.0 dan dibuka lagi (data uji buatan).
  Aplikasi terbuka sampai pembuatan akun pemilik. Galat "Backup gagal" di log kedua versi berasal dari
  folder backup milik data uji yang tidak ada di Sandbox.

## Belum dijalankan

- [ ] Cek mata: popup detail dan pembayaran di layar PC toko (termasuk layar kecil).
- [ ] Perangkat fisik (lihat daftar di [checklist 1.3.0](RELEASE-CHECKLIST-1.3.0.md)).
- [ ] Authenticode produksi; `update.json.sig` dan uji update end-to-end.
