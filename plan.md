# Rencana kerja HeePOS

Status pekerjaan: 22 Desember 2026. Kandidat rilis 1.6.0 / skema 17 ([catatan rilis](docs/RELEASE-1.6.0.md)); rilis terakhir yang diterbitkan 1.5.4. Riwayat rencana sampai rilis 1.5.4 diarsipkan di [docs/PLAN-ARCHIVE.md](docs/PLAN-ARCHIVE.md); daftar di bawah hanya berisi pekerjaan setelah 1.5.4.

## Kandidat rilis 1.6.0 (skema 17)

- [x] ACL `backup.key` diperketat secara deterministik saat kunci dibuat dan diterapkan ulang saat aplikasi dibuka sehingga instalasi lama juga terlindungi; hanya pengguna Windows aktif yang tersisa, pewarisan serta ACE eksplisit lain (termasuk `SYSTEM` dan `Administrators`) dihapus.
- [x] Versi rilis bersumber tunggal dari `Directory.Build.props` (`HeePosVersion`); `AppInfo.Version` dihasilkan saat build dan skrip rilis membaca sumber yang sama.
- [x] `tools/CheckVersionConsistency.ps1` memeriksa proyek, installer, README, panduan, CHANGELOG, `update.example.json`, dan default uji UI; dijalankan sebagai langkah CI.
- [x] Status `plan.md` diselaraskan dengan rilis 1.5.4/skema 16 dan judul bagian skema 8 yang salah label di `CHANGELOG.md` diperbaiki.
- [x] Kunci otomatis sesi operator saat idle (opsional, bawaan nonaktif, 0–480 menit di Pengaturan → Keamanan; keranjang tersimpan tidak dihapus).
- [x] Enkripsi/dekripsi backup bertahap dengan kontainer `HEEPOS-BACKUP-2`: blok 1 MiB diautentikasi AES-256-GCM dengan nonce turunan dan AAD yang mengikat header/indeks/panjang/flag akhir, keluaran sementara atomik, serta penolakan blok tertukar/terpotong/data berlebih. Kontainer `HEEPOS-BACKUP-1` lama tetap dapat didekripsi dan backup plaintext lama tetap dapat dipulihkan.
- [x] Pembersihan dan audit sesi operator: `OperatorSession` dirapikan dan didokumentasikan, logout (`operator.logout`) serta kunci idle (`operator.idle.lock`) dicatat ke audit best-effort tanpa pernah membiarkan sesi terbuka saat audit gagal, dan label aksi operator dilengkapi. Mode fail-open hanya berlaku bila belum ada akun operator.
- [x] Otomasi versi rilis `tools/BumpRelease.ps1`: memperbarui semua referensi versi yang diperiksa CI secara transaksional, mempromosikan bagian `## Belum dirilis` di `CHANGELOG.md`, mendukung `-Root` untuk salinan uji, lalu menjalankan `CheckVersionConsistency.ps1`. Uji mandiri dan uji drift negatif ada di `tests/VersioningSelfTest.ps1`.
- [x] Pengerasan CI packaging: job `package` memasang Inno Setup 6.7.4 dengan verifikasi SHA256, memeriksa sintaks semua skrip PowerShell (`tools/CheckPowerShellScripts.ps1`), menjalankan uji versi/bump, membangun installer tanpa kunci privat, lalu memverifikasi paket dengan `tools/VerifyRelease.ps1 -AllowUnsignedManifest`. Mode default verifikasi tetap mewajibkan manifest pembaruan bertanda tangan dan menolak manifest/signature yang hanya ada salah satu.
- [x] Uji negatif packaging `tests/PackagingVerificationSelfTest.ps1`: menyalin installer ke folder sementara, memastikan mode default menolak paket tanpa manifest serta manifest saja, signature saja, atau signature tidak valid tetap ditolak dengan `-AllowUnsignedManifest`, tanpa mengubah `installer/output`; dijalankan di job `package`.
- [x] Optimasi katalog data besar: skema 17 menambah indeks `ix_products_catalog` dan `ix_products_active_catalog`; `ProductRepository.GetAll` memisahkan jalur tanpa kata kunci, produk aktif/nonaktif, dan pencarian tanpa mengubah urutan, filter, atau paginasi.
- [x] Pembatalan: `ProductRepository.GetAll`/`Search` dan `TextReportExcel.Write` menerima `CancellationToken`; ekspor Excel laporan teks memakai operasi latar dengan progres, tombol Batalkan, berkas staging, dan penggantian atomik sehingga laporan lama aman saat dibatalkan.
- [x] Bagian historis `plan.md` dipindahkan ke `docs/PLAN-ARCHIVE.md`; `docs/PENGEMBANGAN.md` dan `installer/README.md` diperbarui untuk alur bump/verifikasi baru.
- [x] Uji installer dan wizard/UI upgrade 1.5.4 -> 1.6.0 di Windows Sandbox (akun standar non-admin `qa`, tanpa .NET di PATH): `InstallerTest.ps1` 63/63 lulus; wizard/UI Advanced 118 PASS/1 NOTE, OpenApp 113 PASS/3 NOTE, Clean 94 PASS/1 NOTE, semuanya 0 gagal. `Select-Nav` diuji ulang memakai `SelectionItemPattern`/`ScrollIntoView` agar tahan layar 1280x720.
- [x] Perbaikan installer + uji restore lintas mesin interaktif: validasi backup dan konfirmasi dipindah ke halaman Backup Key setelah kunci dipilih; dua sesi Windows Sandbox terpisah (backup asli UI 1.5.4 via tombol Backup Sekarang + backup.key -> wizard Pulihkan Data 1.6.0 di Sandbox target bersih) lulus 52 PASS/1 NOTE/0 gagal, data produk/member/kas/riwayat terverifikasi lewat UI.
- [ ] Sertifikat Authenticode produksi, uji perangkat fisik, dan uji update end-to-end tetap memerlukan lingkungan/aset eksternal.
- [ ] Menerbitkan tag `v1.6.0` dan rilis GitHub beserta installer serta `SHA256SUMS.txt` setelah validasi eksternal di atas selesai.

## Verifikasi lokal terakhir

- Build Release `-warnaserror`: 0 warning, 0 error.
- 320 tes xUnit lulus (termasuk uji ACL `backup.key` dengan ACE eksplisit `SYSTEM`/`Administrators`), 637 pemeriksaan smoke lulus, dan 137 pemeriksaan matriks restore skema 2–17 lulus.
- Uji beban `--perf 10000 50000` lulus seluruh ambang (muat semua produk 90 ms, halaman katalog tengah 8 ms, produk terlaris 365 hari 939 ms, snapshot laporan 1.363 ms, backup database besar 3.370 ms).
- `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1` (20 skrip, PowerShell 5.1 dan 7.7.1), dan `tests/VersioningSelfTest.ps1` lulus.
- Build installer 1.6.0 tanpa kunci privat dengan Inno Setup 6.7.4 lulus 19 pemeriksaan `tools/VerifyRelease.ps1 -AllowUnsignedManifest`; `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif pada salinan sementara dan tidak mengubah `installer/output`.
- Job CI `verify` dan `package` di GitHub Actions lulus untuk PR #22 (commit kode `4502cb0`); branch `release/1.6.0`. Installer kandidat final dibangun ulang dari commit bersih `4502cb0` (ukuran 76.534.379 byte, SHA256 `f9b7e40bdca90f76bc6268573b78b7e665d5f70e59ef6e453a9a8f2d322900da`, `ProductVersion` `1.6.0+4502cb0...`).
- Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin `qa`, PowerShell 5.1, tanpa .NET di PATH) dengan installer final: `InstallerTest.ps1` 63/63 lulus; wizard/UI upgrade 1.5.4 -> 1.6.0 Advanced 118 PASS/1 NOTE, OpenApp 113 PASS/3 NOTE, Clean 94 PASS/1 NOTE; restore lintas mesin + wizard Pulihkan Data interaktif 52 PASS/1 NOTE; semuanya 0 gagal.
