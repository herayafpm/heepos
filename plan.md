# Rencana kerja HeePOS

Status pekerjaan: 25 Desember 2026. Versi 1.7.0 sampai 1.11.1 sudah diterbitkan; rilis terbaru 1.11.1 (skema 22). Riwayat rencana sampai rilis 1.5.4 diarsipkan di [docs/PLAN-ARCHIVE.md](docs/PLAN-ARCHIVE.md).

## Pemeliharaan teknis (28 Desember 2026)

- [x] Coverage xUnit diperbaiki: `coverlet.collector` 6.0.2 → 10.1.1 (lock file diperbarui) sehingga laporan Cobertura terisi; verifikasi lokal 358/358 tes lulus dengan line 50,8% / branch 38,1%.
- [x] Berkas monolitik dipecah menjadi partial class per domain tanpa perubahan perilaku: `LanSyncService` (2.406 → 10 berkas), `Db.cs` (+ `Db.Files.cs`, `Db.Migrations.cs`, `Db.Schema.cs`), `LocalFeaturePages` (per halaman), serta `VoucherRepository`/`MemberTierRepository`/`GiftCardRepository` dan `StockLocationRepository`/`SupplierProductRepository` dipisah per kelas. `PosRestoreTool.csproj` diperbarui untuk berkas `Db.*` baru.
- [x] `.editorconfig` ditambahkan mengikuti gaya kode yang ada; status sinkronisasi LAN dan model ancaman LAN diperbarui di `docs/PENGEMBANGAN.md`.
- [x] Berkas komunitas open source ditambahkan: `SECURITY.md`, `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`, template issue/PR di `.github/`, dan `.github/dependabot.yml`; README ditambah bagian kontribusi dan ringkasan Inggris.
- [x] Verifikasi lokal: build Release 0 warning, 358/358 xUnit, 681/681 smoke, matriks restore skema 2–22, cek sintaks 20 skrip PowerShell, dan cek konsistensi versi lulus.
- [ ] Masih menunggu pemilik: pemulihan kuota GitHub Actions untuk CI, sertifikat code signing produksi, serta uji lapangan perangkat fisik/LAN/restore.

## Kesiapan produksi P0 (25 Desember 2026)

- [x] Tambah `LICENSE` MIT, salin ke folder publish, dan tautkan dari README.
- [x] Gate code signing produksi: `build-installer.ps1 -RequireSigned` mewajibkan sertifikat + kunci privat pembaruan; `tools/VerifyRelease.ps1 -RequireSigned` menolak Authenticode non-`Valid` untuk installer, aplikasi, dan mesin restore; laporan mencatat status ketiganya. Uji negatif ditambahkan di `tests/PackagingVerificationSelfTest.ps1`. Prosedur di [docs/CODE-SIGNING.md](docs/CODE-SIGNING.md).
- [x] Runbook migrasi/rollback di [docs/MIGRASI-ROLLBACK.md](docs/MIGRASI-ROLLBACK.md).
- [x] Checklist uji lapangan perangkat/LAN/restore di [docs/P0-UJI-PERANGKAT-LAN-RESTORE.md](docs/P0-UJI-PERANGKAT-LAN-RESTORE.md); status ringkas di [docs/P0-KESIAPAN-PRODUKSI.md](docs/P0-KESIAPAN-PRODUKSI.md).
- [x] Verifikasi lokal 25 Desember 2026: build Release 0 warning/error, 358/358 xUnit, 681/681 smoke, matriks restore skema 2–22, `InstallerTest.ps1` 78/78 (install/uninstall/restore/upgrade 1.11.0 → 1.11.1), `PowerLossTest`, `PackagingVerificationSelfTest`, cek 20 skrip PowerShell, cek versi, dan uji E2E `-RequireSigned` memakai sertifikat self-signed sementara (lalu dihapus; paket tetap unsigned).
- [ ] Belum: eksekusi uji perangkat fisik, LAN nyata, dan restore lintas mesin (butuh perangkat/penguji).
- [ ] Belum: sertifikat code signing produksi; installer masih `NotSigned`.
- [ ] Belum: pemulihan kuota GitHub Actions agar CI dapat berjalan kembali.

## Rilis 1.11.1 (penyempurnaan UI, skema 22)

- [x] Sidebar ringkas: menu utama langsung tampil, tiga grup dropdown (Inventaris, Penjualan, Operasional) dengan accordion otomatis, dan perbaikan wheel-scroll di seluruh area sidebar.
- [x] Mode Kasir layar penuh tanpa bingkai dan sidebar, tombol Menu untuk membuka sidebar sementara, serta pemulihan tampilan jendela saat keluar dari Kasir.
- [x] Tampilan layar pelanggan (monitor 2) dirombak: jam/tanggal real-time, daftar belanja responsif, ringkasan diskon/pajak/pembulatan, jumlah item, banner member, QRIS, dan empty state.
- [x] Tanpa perubahan skema (tetap 22); build Release 0 warning, 358 tes xUnit, 681 smoke, dan 172 matriks restore skema 2-22 lulus; verifikasi build, tes, dan installer final dicatat di [docs/RELEASE-1.11.1.md](docs/RELEASE-1.11.1.md).
- [x] Installer 1.11.1 final: 22 pemeriksaan verifikasi lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`), ukuran 76.665.385 byte, SHA256 `f838fe8ce22af8a4255363758a54b019c1a5f93da9be8e74429f6990ddc9f906`.
- [ ] Belum: uji perangkat toko nyata, monitor kedua fisik, dan uji lapangan LAN/TLS.

## Rilis 1.11.0 (host multi-outlet, retur pemasok, resolusi konflik)

- [x] Host multi-outlet satu PC: database SQLCipher terpisah per outlet (`outlets/<KODE>/pos.db`), salin master awal, routing request LAN berdasarkan `OutletCode`, pairing per outlet, dasbor `?outlet=KODE`, pengaturan kode outlet di terminal.
- [x] Sinkronisasi retur dan refund pemasok terminal → host secara idempoten.
- [x] Antrean resolusi konflik manual: simpan payload terminal, terapkan paksa atau pertahankan host, tandai selesai.
- [x] Skema 22, build Release 0 warning, 358 tes xUnit, 672 smoke, dan 172 matriks restore skema 2-22 lulus; dokumentasi diperbarui.
- [ ] Belum: laporan konsolidasi otomatis lintas database outlet; uji lapangan multi-PC/multi-outlet nyata.

## Rilis 1.10.0 (faktur pemasok, log konflik, format akuntansi)

- [x] Sinkronisasi faktur dan pembayaran utang pemasok terminal → host (outbox otomatis, idempoten, pembayaran tidak mengubah laci host).
- [x] Log/riwayat konflik sinkronisasi (`sync_conflicts`) saat perubahan master kalah oleh versi host lebih baru, tampil di halaman Sinkronisasi.
- [x] Ekspor jurnal format import akuntansi berkode akun (`jurnal_import_akuntansi.csv`).
- [x] Skema 21, build Release 0 warning, 357 tes xUnit, 671 smoke, dan 165 matriks restore skema 2-21 lulus; dokumentasi diperbarui.
- [ ] Belum: multi-outlet dengan database fisik terpisah per toko (masih satu database lokal dengan atribusi/laporan); retur/refund pemasok dari terminal; uji lapangan perangkat dan LAN nyata.

## Rilis 1.9.0 (master sync, TLS, multi-outlet, jurnal)

- [x] Sinkronisasi terminal → host untuk member, voucher, gift card, dan pembelian/PO (termasuk penerimaan stok idempoten dan kasbon penjualan sinkron).
- [x] TLS opsional LAN (`sync.tls`, pin fingerprint sertifikat self-signed) dan HTTPS opsional dasbor web (`dashboard.tls`).
- [x] Multi-outlet: outlet aktif, atribusi penjualan/kas/biaya/PO, sinkronisasi daftar outlet, laporan konsolidasi per outlet.
- [x] Ekspor jurnal umum CSV seimbang (debit = kredit).
- [x] Skema 20, build Release 0 warning, 356 tes xUnit, 670 smoke, dan 158 matriks restore skema 2-20 lulus; dokumentasi diperbarui.
- [ ] Belum diuji lapangan: multi-PC LAN nyata, TLS dari perangkat lain, dasbor dari ponsel fisik, perangkat toko nyata.
- [ ] Batasan: faktur/pembayaran utang pemasok dari terminal belum disinkronkan; multi-outlet berbagi database lokal yang sama.

## Rilis 1.8.0 (sinkronisasi lanjutan + fitur lokal lanjutan)

- [x] Sinkronisasi shift kas terminal → host (buka/tutup/serah terima/mutasi/hitung pecahan), tautan penjualan ke shift asal, shift lokal host tidak terblokir shift terminal (unik per perangkat).
- [x] Sinkronisasi perubahan master produk terminal → host (LWW, stok host otoritatif) dan transfer stok terminal → host; outbox dan penerapan idempoten.
- [x] Paket sync delta berdasarkan `updated_at`; indikator status sinkronisasi di sidebar.
- [x] Promo otomatis bundle / buy X get Y di Promo & Member, checkout, dan validasi repository.
- [x] Dasbor web pemilik read-only di host LAN (HTML/JSON, kode pasangan, port terpisah).
- [x] Jenis lokasi outlet/gudang dan laporan nilai stok + rekonsiliasi selisih per lokasi.
- [x] Impor katalog Excel multi-sheet (Produk + Satuan) dan ekspor riwayat penjualan Excel (Penjualan, Item, Pembayaran).
- [x] Skema 19, build Release 0 warning, 352 tes xUnit, 667 smoke, dan 151 pemeriksaan matriks restore skema 2-19 lulus; dokumen/panduan 1.8.0 diperbarui.
- [ ] Belum diuji lapangan: multi-PC LAN nyata, dasbor dari ponsel fisik, perangkat toko nyata (printer/scanner/timbangan/laci kas/QRIS).
- [ ] Belum disinkronkan: pembelian/PO dan perubahan member/voucher/gift card dari terminal; TLS bersertifikat.

## Rilis 1.7.0 (fitur lokal lanjutan + sinkronisasi LAN)

- [x] Fondasi sync: `sync_uuid`, device ID, change log, tombstone, outbox/inbox idempoten, backup multi-tujuan SHA-256, dan paket sync `.heeposync` terenkripsi.
- [x] Host LAN + terminal local-first: TCP AES-256-GCM dengan kode pasangan/token, terminal menjual offline lalu push penjualan dan pull katalog setiap 3 detik, UI Sinkronisasi, status di sidebar.
- [x] Voucher, gift card prabayar (top up, refund void/retur), tier member (diskon + pengali poin) di halaman Promo & Member dan checkout Kasir.
- [x] Stok multi-lokasi (transfer atomik) dan pemetaan pemasok/harga beli di halaman Lokasi Stok; harga pemasok diperbarui dari penerimaan PO.
- [x] Peringatan kedaluwarsa + markdown otomatis berbasis aturan H- di halaman Kedaluwarsa dan startup aplikasi.
- [x] Kas: hitung pecahan, tutup kas buta, serah terima shift, laporan selisih per operator; struk digital PDF lokal + tautan WhatsApp/email di dialog pembayaran.
- [x] Impor Excel member/pemasok/satuan produk dan ekspor 5 CSV akuntansi di halaman Data & Ekspor.
- [x] Skema 18 (backup pra-migrasi otomatis), build Release 0 warning, 344 tes xUnit, 661 pemeriksaan smoke, dan 144 pemeriksaan matriks restore skema 2-18 lulus; dokumen/panduan versi 1.7.0 diperbarui.
- [ ] Uji lapangan multi-PC LAN dengan firewall dan perangkat toko nyata; batasan sinkronisasi (hanya penjualan + katalog master) tercatat di panduan 15.
- [ ] E2E sumber GitHub terhadap rilis publik nyata menunggu repositori dijadikan publik.

## Rilis 1.6.3 (sumber update GitHub Releases)

- [x] `UpdateService` mendukung sumber GitHub Releases (`releases/latest/download/update.json` + `.sig`, RSA-PSS dengan public key tertanam, unduh installer dengan progress/cancel/batas ukuran, verifikasi SHA256, cleanup folder sementara).
- [x] Mode folder lokal/USB/network tetap didukung; pengaturan `update.mode` (default GitHub untuk instalasi baru, folder dipertahankan untuk instalasi lama yang sudah punya folder) dan `update.github_repo` (default `herayafpm/heepos`).
- [x] UI **Pengaturan → Tentang** menambahkan opsi GitHub, field repositori, dan pesan pemeriksaan/unduh; auto-check aplikasi mendukung kedua sumber.
- [x] Tes: 9 tes xUnit GitHub (handler HTTP stub) dan 3 pemeriksaan smoke persistensi pengaturan; build Release 0 warning, 331 xUnit, 640 smoke lulus.
- [x] Installer 1.6.3 final: 22 pemeriksaan verifikasi lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`), CI PR #25 lulus; ukuran 76.547.725 byte, SHA256 `9e4f8ff8361a6c055d8473c980e3afb617e16f0e3184e6d9266ac6a56e4fcee4`, `ProductVersion` `1.6.3+b19e734...`.
- [ ] E2E sumber GitHub terhadap rilis publik nyata menunggu repositori dijadikan publik.
- [ ] Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dilakukan.

## Rilis 1.6.2 (update otomatis UI)

- [x] README menambahkan informasi upgrade manual sekali dari HeePOS 1.6.0 ke versi baru (kunci pembaruan berubah).
- [x] Bump versi ke 1.6.2; build installer final dengan `update.json`/`update.json.sig` bertanda tangan; verifikasi rilis 22 pemeriksaan (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).
- [x] Uji E2E UI update otomatis Windows Sandbox dengan paket final 1.6.1 → 1.6.2: 21/21 pemeriksaan lulus (login → Pengaturan → Tentang → Periksa Pembaruan → dialog Pembaruan Tersedia → Pasang Pembaruan → konfirmasi → installer senyap → restart 1.6.2 → data/pengaturan utuh).
- [x] Installer 1.6.2 final: ukuran 76.541.614 byte, SHA256 `9b3b9be94888a53f852fcc0194c461e619279e3c0d56336f1211d20a4e288afe`, `ProductVersion` `1.6.2+5d3f365...`; CI PR #24 lulus.
- [ ] Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dilakukan.

## Rilis 1.6.1 (update otomatis)

- [x] Rotasi kunci pembaruan ke RSA-PSS 3072-bit: public key baru tertanam di `src/HeePOS/Resources/update-public.pem`; private key hanya lokal di `tools/UpdateKey/update-key.private.pem` (gitignored).
- [x] `build-installer.ps1` menandatangani `update.json`/`update.json.sig` dengan kunci lokal; verifikasi rilis default 22 pemeriksaan lulus (`Manifest: bertanda tangan`).
- [x] `-UpdateNotes` opsional di `build-installer.ps1` untuk catatan manifest rilis.
- [x] Uji E2E update otomatis Windows Sandbox 1.6.1 → build uji 1.6.2 lulus 11/11 langkah; data toko utuh dan aplikasi 1.6.2 dijalankan ulang.
- [x] Upgrade 1.6.0 → 1.6.1 manual sekali karena 1.6.0 memakai public key lama; setelah 1.6.1 update otomatis berikutnya dapat diverifikasi.
- [x] Installer 1.6.1 final: ukuran 76.545.281 byte, SHA256 `0acb1e4a04e7640224fd9470c5805094405d06d08e10912b22b5ff6b4f2479d0`, `ProductVersion` `1.6.1+f2fde67...`; CI PR #23 lulus.
- [ ] Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dilakukan.

## Rilis 1.6.0 (skema 17)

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
- [x] Katalog produk asinkron: `ProductsViewModel` memuat halaman di latar dengan `CancellationToken`, membatalkan permintaan lama, mengabaikan hasil basi, menonaktifkan tombol halaman selama memuat, dan menunggu refresh sebelum memilih produk tersimpan; diuji lewat 2 tes xUnit dan smoke.
- [x] Bagian historis `plan.md` dipindahkan ke `docs/PLAN-ARCHIVE.md`; `docs/PENGEMBANGAN.md` dan `installer/README.md` diperbarui untuk alur bump/verifikasi baru.
- [x] Uji installer dan wizard/UI upgrade 1.5.4 -> 1.6.0 di Windows Sandbox (akun standar non-admin `qa`, tanpa .NET di PATH): `InstallerTest.ps1` 63/63 lulus; wizard/UI Advanced 118 PASS/1 NOTE, OpenApp 113 PASS/3 NOTE, Clean 94 PASS/1 NOTE, semuanya 0 gagal. `Select-Nav` diuji ulang memakai `SelectionItemPattern`/`ScrollIntoView` agar tahan layar 1280x720.
- [x] Perbaikan installer + uji restore lintas mesin interaktif: validasi backup dan konfirmasi dipindah ke halaman Backup Key setelah kunci dipilih; dua sesi Windows Sandbox terpisah (backup asli UI 1.5.4 via tombol Backup Sekarang + backup.key -> wizard Pulihkan Data 1.6.0 di Sandbox target bersih) lulus 52 PASS/1 NOTE/0 gagal, data produk/member/kas/riwayat terverifikasi lewat UI.
- [x] Keputusan pemilik (22 Desember 2026): rilis 1.6.0 diterbitkan unsigned tanpa Authenticode produksi dan tanpa `update.json`/`update.json.sig`; peringatan SmartScreen/SAC didokumentasikan dan upgrade 1.5.4 -> 1.6.0 dilakukan manual dengan installer.
- [ ] Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dijalankan.
- [x] Tag `v1.6.0` dan rilis GitHub diterbitkan 22 Desember 2026 beserta `HeePOS-Setup-1.6.0.exe` serta `SHA256SUMS.txt`.

## Verifikasi lokal terakhir

- Build Release `-warnaserror`: 0 warning, 0 error.
- 322 tes xUnit lulus (termasuk uji ACL `backup.key` dengan ACE eksplisit `SYSTEM`/`Administrators` dan 2 tes katalog asinkron), 638 pemeriksaan smoke lulus, dan 137 pemeriksaan matriks restore skema 2–17 lulus.
- Uji beban `--perf 10000 50000` lulus seluruh ambang (muat semua produk 90 ms, halaman katalog tengah 8 ms, produk terlaris 365 hari 939 ms, snapshot laporan 1.363 ms, backup database besar 3.370 ms).
- `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1` (20 skrip, PowerShell 5.1 dan 7.7.1), dan `tests/VersioningSelfTest.ps1` lulus.
- Build installer 1.6.0 tanpa kunci privat dengan Inno Setup 6.7.4 lulus 19 pemeriksaan `tools/VerifyRelease.ps1 -AllowUnsignedManifest`; `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif pada salinan sementara dan tidak mengubah `installer/output`.
- Job CI `verify` dan `package` di GitHub Actions lulus untuk PR #22 (merge commit `09f8ba5`) dan rilis 1.6.0; branch `main`. Installer final dibangun dari commit bersih `09f8ba5` (ukuran 76.533.877 byte, SHA256 `31e562b6806b14e5750f73756bad15bf1edda5e4fecbd935eac0c89b5424eca4`, `ProductVersion` `1.6.0+09f8ba5...`), unsigned.
- Windows Sandbox (Windows 11 NT 10.0.26100, akun standar non-admin `qa`, PowerShell 5.1, tanpa .NET di PATH): `InstallerTest.ps1` 63/63 lulus; wizard/UI upgrade 1.5.4 -> 1.6.0 Advanced 118 PASS/1 NOTE, OpenApp 113 PASS/3 NOTE, Clean 94 PASS/1 NOTE; restore lintas mesin + wizard Pulihkan Data interaktif 52 PASS/1 NOTE; semuanya 0 gagal. Setelah perubahan katalog asinkron, UI `Advanced` diulang dengan installer final `48dbe28`: 118 PASS/1 NOTE/0 gagal.
