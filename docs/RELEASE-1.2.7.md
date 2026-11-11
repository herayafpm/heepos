# Kandidat HeePOS 1.2.7 / skema 11

Tanggal: 11 November 2026.

Kandidat uji, bukan rilis produksi. Perubahan utama: otorisasi repository,
verifikasi total penjualan, guard satu instance, enkripsi backup AES-256-GCM,
penanganan `backup.key` pada restore aplikasi/installer, unit test xUnit +
coverage, dan pipeline code signing Authenticode.

## Paket

- `installer/output/HeePOS-Setup-1.2.7.exe`
- Ukuran: 76.020.216 byte (72,5 MiB)
- SHA256: `1d3e129cc4b4f509e7b6e52b9cf8059abaff8f22cf56aaa5a0621df7ba56d0d8`
- Self-contained Windows x64, installer per pengguna (tanpa hak administrator).
- Versi aplikasi, helper restore, dan installer: 1.2.7.0.
- Skema database: 11.

`SHA256SUMS.txt` memuat checksum paket di atas.

## Verifikasi lokal

- Locked restore dan build Release: 0 warning, 0 error.
- `tests/HeePOS.Tests`: 47 unit test lulus; coverage Cobertura dihasilkan oleh coverlet
  (line 9,66%, branch 7,70% untuk seluruh aplikasi termasuk UI WPF).
- Smoke suite: 578 pemeriksaan lulus.
- Matriks restore sintetis skema 2–11: 95 pemeriksaan lulus.
- Helper `PosRestoreTool` diuji langsung dengan argumen kelima `backup.key`:
  - `validate` backup terenkripsi + kunci: berhasil.
  - `restore` backup terenkripsi + kunci: berhasil, `pos.db` terpasang, `backup.key` disalin bila folder data belum memilikinya.
  - Backup terenkripsi tanpa kunci: ditolak dengan pesan kunci yang jelas.
- Installer 1.2.7 berhasil dikompilasi dengan Inno Setup 6 dan metadata versi 1.2.7.0.
- Pemeriksaan UI installer: halaman **Kunci Backup** tersedia setelah halaman **Pulihkan Data**; argumen senyap `/RESTOREKEY` didukung.

## Code signing

Pipeline `tools/SignArtifact.ps1` mendukung `signtool.exe` dan fallback
`Set-AuthenticodeSignature`.

- Pipeline diuji end-to-end dengan sertifikat uji self-signed pada aplikasi,
  `PosRestoreTool.exe`, dan installer. Ketiganya memiliki tanda tangan tertanam
  (status kepercayaan `UnknownError` karena sertifikat uji tidak dipercaya).
- Artefak uji bertanda tangan: `installer/output/HeePOS-Setup-1.2.7-test-signed.exe`
  (SHA256 `b8f1e8a451b26e4a519c757f29273939e492874c77250abf7bee55da5a5f3b7b`).
- Paket standar `HeePOS-Setup-1.2.7.exe` sengaja dibangun tanpa sertifikat,
  sehingga Authenticode masih `NotSigned`. Untuk produksi, set
  `HEEPOS_SIGN_PFX` (+ password) atau `HEEPOS_SIGN_CERT_SHA1` lalu bangun ulang.

## Catatan restore terenkripsi

- Backup baru memakai kontainer AES-256-GCM dan kunci 256-bit di
  `%LOCALAPPDATA%\HeePOS\backup.key`.
- Restore di komputer lain memerlukan file `backup.key` dari komputer asal.
- Aplikasi menyediakan **Pengaturan → Backup → Ekspor Kunci Backup**.
- Installer menyediakan halaman **Kunci Backup**; mode senyap memakai `/RESTOREKEY`.
- Backup `.db` lama yang belum terenkripsi tetap dapat dipulihkan tanpa kunci.

## Keterbatasan

- Manifest pembaruan `update.json`/`update.json.sig` tidak dibuat pada build ini
  karena kunci privat `tools/UpdateKey/update-key.private.pem` tidak tersedia.
- Sertifikat code signing produksi, SmartScreen, dan Smart App Control belum diuji.
- Instalasi/upgrade/restore/uninstall pada VM bersih, printer/scanner fisik,
  QRIS dua bank, simulasi listrik mati hardware, dan volume >100.000 transaksi
  belum dijalankan.
- Backup pra-migrasi `pos-sebelum-update-*.db` masih ditulis tanpa enkripsi.

## Reproduksi

```powershell
dotnet restore HeePOS.slnx --locked-mode
dotnet build HeePOS.slnx -c Release --no-restore -warnaserror
dotnet test HeePOS.slnx -c Release --no-build
tests/SmokeTest/bin/Release/net10.0-windows/SmokeTest.dll
pwsh -NoProfile -File build-installer.ps1
```
