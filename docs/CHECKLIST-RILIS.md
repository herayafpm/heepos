# Checklist rilis HeePOS

Checklist ini melengkapi [UJI-LAPANGAN.md](UJI-LAPANGAN.md) dan
[PROVENANCE.md](PROVENANCE.md). Isi tanggal, nama pemeriksa, dan tautan bukti
untuk setiap langkah. Jangan menandai selesai tanpa bukti yang dapat diperiksa
ulang.

## 1. Persiapan dan keputusan

- [ ] Versi target ditetapkan di `Directory.Build.props` (satu-satunya sumber versi).
- [ ] `CHANGELOG.md` memiliki bagian `## Belum dirilis` yang lengkap.
- [ ] Skema database diperiksa; bila berubah, matriks restore dan runbook
      [MIGRASI-ROLLBACK.md](MIGRASI-ROLLBACK.md) ditinjau.
- [ ] Status code signing diputuskan: unsigned untuk rilis uji atau `-RequireSigned`
      dengan sertifikat produksi.
- [ ] Status kunci privat manifest (`tools/UpdateKey/update-key.private.pem` atau
      `HEEPOS_UPDATE_KEY`) dan rencana rotasi (bila ada) dicatat.
- [ ] Working tree bersih di `main` dan sama dengan `origin/main`.

## 2. Pemeriksaan otomatis lokal

Jalankan dari `main` yang bersih:

```powershell
pwsh -NoProfile -File tools/CheckPowerShellScripts.ps1
pwsh -NoProfile -File tools/CheckVersionConsistency.ps1
pwsh -NoProfile -File tools/CheckSecrets.ps1
pwsh -NoProfile -File tests/SecretScanSelfTest.ps1
pwsh -NoProfile -File tests/CoverageCheckSelfTest.ps1
pwsh -NoProfile -File tests/VersioningSelfTest.ps1
pwsh -NoProfile -File tests/UpdateKeyRotationSelfTest.ps1
pwsh -NoProfile -File tests/SupportKeySafetySelfTest.ps1 -PosSupportToolExe tools/PosSupportTool/bin/Release/net10.0/PosSupportTool.exe
pwsh -NoProfile -File tests/SbomSelfTest.ps1
dotnet restore HeePOS.slnx --locked-mode --nologo
dotnet build HeePOS.slnx --configuration Release --no-restore --nologo -warnaserror
pwsh -NoProfile -File tests/RunUnitTests.ps1 -Configuration Release
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -Configuration Release -NoBuild
pwsh -NoProfile -File tests/PowerLossTest.ps1 -PublishDir tests/SmokeTest/bin/Release/net10.0-windows
pwsh -NoProfile -STA -Command "& ./tests/RunSmokeTest.ps1 -Configuration Release -NoBuild -TestArguments @('--release-restore', (Join-Path `$env:TEMP 'heepos-restore-final'))"
```

- [ ] Semua perintah di atas lulus; simpan ringkasan coverage dan jumlah pemeriksaan.
- [ ] Bila ada perubahan installer/paket, jalankan juga
      `tests/PackagingVerificationSelfTest.ps1` (lihat `docs/PENGEMBANGAN.md`
      untuk daftar self-test lengkap).

## 3. Build, verifikasi paket, dan SBOM

- [ ] Build installer memakai `tools/Release.ps1` (disarankan) atau
      `build-installer.ps1` dengan kunci manifest yang benar.
- [ ] `tools/VerifyRelease.ps1` lulus 22 pemeriksaan dan laporan
      `installer/output/verification-<versi>.json` disimpan.
- [ ] Status Authenticode sesuai keputusan (rilis unsigned wajib mencantumkan
      `NotSigned` di catatan rilis dan README).
- [ ] `update.json`, `update.json.sig`, dan `.sig2` (bila rilis transisi) ada
      serta lolos verifikasi public key embedded.
- [ ] SBOM CycloneDX dibuat: `tools/New-ReleaseSbom.ps1 -OutputPath <folder>/sbom-<versi>.cdx.json`.
- [ ] `SHA256SUMS.txt` cocok dengan SHA256 installer.

## 4. QA Windows Sandbox

Jalankan QA pada installer kandidat final (lihat [UJI-LAPANGAN.md](UJI-LAPANGAN.md)):

- [ ] Installer/upgrade (`Start-InstallerSandbox.ps1`).
- [ ] Wizard restore installer (`Start-InstallerRestoreSandbox.ps1`).
- [ ] Backup + kunci + restore (`Start-BackupRestoreSandbox.ps1`).
- [ ] LAN host + terminal (`Start-LanSyncSandbox.ps1`).
- [ ] PIN step-up + kunci idle (`Start-AuditUxSandbox.ps1`).
- [ ] Dasbor web LAN + multi-outlet (`Start-DashboardSandbox.ps1`).
- [ ] Ekspor laporan terjadwal (`Start-ReportExportSandbox.ps1`).
- [ ] Semua blok hasil QA lulus dan tercatat di
      `qa-summary-<versi>.json`/`.md` (dibuat `tools/Release.ps1`; bila installer
      rilis sebelumnya tersedia, `Release.ps1` juga menjalankan QA update
      aplikasi mode folder dan menambah blok `app-update-folder`).
- [ ] QA update aplikasi mode GitHub Releases (setelah rilis terbit) dan wizard
      upgrade interaktif dari rilis stabil sebelumnya dijalankan terpisah dan
      buktinya dicatat di `docs/UJI-LAPANGAN.md`.

## 5. QA manual perangkat nyata

Gunakan [TEMPLATE-LOG-UJI-LAPANGAN.md](TEMPLATE-LOG-UJI-LAPANGAN.md) dan
selesaikan seluruh butir wajib di [UJI-LAPANGAN.md](UJI-LAPANGAN.md):

- [ ] Printer thermal 58/80 mm, printer A4, laci kas.
- [ ] Scanner barcode USB, timbangan/EAN-13.
- [ ] QRIS nyata dan pembayaran campuran.
- [ ] Backup/restore lintas PC dan folder USB/network.
- [ ] Multi-PC LAN, firewall, TLS pin, outage host, multi-outlet.
- [ ] Smart App Control/SmartScreen di PC bersih (sesuai status signing).
- [ ] Power loss fisik dan penyimpanan hampir penuh.
- [ ] Log uji lapangan ditandatangani dan disimpan bersama bukti.

## 6. PR, tag, dan publikasi

- [ ] PR rilis dibuat ke `main` dengan perubahan versi/CHANGELOG dan metadata.
- [ ] Check wajib `verify` dan `package` lulus; PR di-merge tanpa force-push.
- [ ] Tag anotasi `v<versi>` dibuat di commit merge dan di-push.
- [ ] GitHub Release dibuat (bukan draft/prerelease) dengan installer,
      `update.json`, `update.json.sig`/`.sig2`, `SHA256SUMS.txt`, SBOM, dan
      `qa-summary-<versi>.json`/`.md`.
- [ ] Workflow `installer-qa.yml` untuk tag lulus.
- [ ] CI `main` setelah merge lulus.

## 7. Verifikasi pasca-rilis

- [ ] Unduh ulang semua aset rilis dan cocokkan SHA256 dengan `SHA256SUMS.txt`
      serta manifest.
- [ ] Jalankan `tools/VerifyRelease.ps1` pada folder aset unduhan.
- [ ] Uji update dalam aplikasi dari rilis sebelumnya ke rilis baru melalui
      GitHub Releases dan mode folder lokal/USB di Windows Sandbox/VM.
- [ ] Periksa halaman rilis menampilkan catatan rilis dan tautan aset benar.
- [ ] Catat hasil di `docs/UJI-LAPANGAN.md` atau dokumen bukti rilis internal.

## 8. Rollback dan komunikasi

- [ ] Bila rilis bermasalah, hentikan distribusi dan ikuti
      [MIGRASI-ROLLBACK.md](MIGRASI-ROLLBACK.md) untuk rollback berbasis backup
      pra-upgrade (jangan menurunkan skema database secara manual).
- [ ] Umumkan perbaikan melalui rilis patch; jangan menghapus riwayat Git atau
      menandai ulang tag yang sudah dipublikasikan.
- [ ] Simpan log QA, SBOM, laporan verifikasi, dan checksum di arsip rilis.
