# Status Kesiapan Produksi P0

Diperbarui: 25 Desember 2026. Status ini jujur membedakan pekerjaan yang sudah
disiapkan di repositori dari pekerjaan yang masih membutuhkan perangkat,
sertifikat, atau tindakan pemilik.

| # | Item P0 | Status | Bukti / catatan |
|---|---|---|---|
| 1 | Uji perangkat fisik, LAN nyata, restore lintas mesin | **BELUM DIJALANKAN (LAPANGAN)** | Checklist siap di [P0-UJI-PERANGKAT-LAN-RESTORE.md](P0-UJI-PERANGKAT-LAN-RESTORE.md). Baseline otomatis dan uji installer/restore senyap sudah lulus lokal (lihat bawah), tetapi perangkat toko fisik, dua PC/terminal, jaringan nyata, dan penguji belum ada. |
| 2 | Code signing produksi | **PIPELINE SIAP, SERTIFIKAT BELUM ADA** | Gate `-RequireSigned` ditambahkan ke `build-installer.ps1` dan `VerifyRelease.ps1`; runbook di [CODE-SIGNING.md](CODE-SIGNING.md). Installer tetap unsigned sampai sertifikat CA tersedia. |
| 3 | `LICENSE` + CI | **SEBAGIAN** | `LICENSE` MIT ditambahkan dan disertakan dalam publish; README memuat bagian Lisensi. Workflow CI sudah ada dan siap, tetapi kuota/anggaran GitHub Actions harus dipulihkan pemilik sebelum CI dapat berjalan kembali. |
| 4 | Dokumentasi migrasi & rollback | **SELESAI (DOKUMEN)** | Runbook di [MIGRASI-ROLLBACK.md](MIGRASI-ROLLBACK.md), termasuk backup pra-migrasi, batasan skema satu arah, rollback multi-outlet, dan latihan wajib di VM. |

## Tindak lanjut yang membutuhkan pemilik

1. **Uji lapangan**: siapkan perangkat dan dua PC/terminal, lalu jalankan
   checklist P0 dan simpan bukti. Jangan menandai lulus tanpa eksekusi.
2. **Sertifikat code signing**: beli/ambil sertifikat OV/EV, lalu build dengan
   `pwsh -NoProfile -File build-installer.ps1 -RequireSigned` sesuai
   [CODE-SIGNING.md](CODE-SIGNING.md).
3. **CI**: pulihkan kuota/billing GitHub Actions, lalu jalankan workflow
   `ci.yml` (push ke `main` atau `gh workflow run ci.yml --ref main`). Belum ada
   perubahan workflow yang diperlukan; kegagalan sebelumnya disebabkan kuota.
4. **Verifikasi dokumen**: tinjau pemegang hak cipta pada `LICENSE` (saat ini
   `herayafpm`) dan sesuaikan bila diperlukan.

## Catatan verifikasi lokal

Dijalankan 25 Desember 2026 di mesin pengembangan (akun non-admin):

- Toolchain disiapkan lokal: .NET SDK 10.0.403, PowerShell 7.7.1, dan Inno Setup
  6.7.4 (SHA256 terverifikasi).
- `dotnet restore --locked-mode` dan `dotnet build -c Release -warnaserror`:
  **0 warning, 0 error**.
- `tests/RunUnitTests.ps1`: **358/358 lulus**.
- `tests/RunSmokeTest.ps1`: **681/681 lulus**; matriks restore skema 2–22
  dijalankan ulang dan lulus.
- `tools/CheckPowerShellScripts.ps1`: **20 skrip valid**;
  `tools/CheckVersionConsistency.ps1` dan `tests/VersioningSelfTest.ps1` lulus.
- `tests/PackagingVerificationSelfTest.ps1`: seluruh uji negatif lulus, termasuk
  `-RequireSigned` menolak installer unsigned.
- `tests/PowerLossTest.ps1`: simulasi proses mati paksa lulus; `LICENSE` ada di
  folder publish.
- Uji end-to-end `build-installer.ps1 -RequireSigned` + `VerifyRelease.ps1
  -RequireSigned` memakai **sertifikat uji self-signed sementara** (bukan
  produksi, tanpa timestamp, root trust sementara): installer, `HeePOS.exe`, dan
  `PosRestoreTool.exe` berstatus `Valid`; laporan mencatat
  `codeSigningRequired=true`; 25 pemeriksaan verifikasi lulus. Sertifikat uji
  dan root trust telah dihapus, dan artefak `installer/output` dikembalikan ke
  build unsigned. Ini membuktikan pipeline, bukan kelayakan sertifikat produksi.
- `tests/InstallerTest.ps1 -DisposableMachine` pada akun bersih (installer lokal
  1.11.1 unsigned, upgrade dari 1.11.0): **78/78 pemeriksaan lulus** — instalasi
  per-user senyap, penolakan backup tidak valid/tanpa kunci, restore senyap
  skema 2–22 beserta pencadangan `sebelum-restore-*`, uninstall yang
  mempertahankan data, upgrade binary 1.11.0 → 1.11.1, dan uninstall sesudah
  upgrade. Data uji di `%LOCALAPPDATA%\HeePOS` sudah dihapus setelah pengujian.
- Belum dapat dijalankan: uji lapangan perangkat/LAN nyata, uji UI Windows
  Sandbox (butuh hak admin/sandbox), CI GitHub Actions (kuota/billing), dan rilis
  bertanda tangan sertifikat CA produksi.

**Yang masih menunggu pemilik** tetap: perangkat/PC/jaringan uji lapangan,
sertifikat OV/EV produksi, pemulihan kuota GitHub Actions, dan konfirmasi
pemegang hak cipta `LICENSE`.
