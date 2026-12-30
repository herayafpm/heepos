# HeePOS untuk pengembang

[README utama](../README.md) · [Panduan pengguna](panduan/README.md) · [Kontribusi](../CONTRIBUTING.md) · [Keamanan](../SECURITY.md)

Aplikasi WPF (.NET 10) dengan database SQLite terenkripsi SQLCipher 4. Versi **1.20.0**, skema data **22**.

## Menyiapkan

.NET SDK dipatok **10.0.403** lewat `global.json`. NuGet memakai `packages.lock.json`; perubahan dependency memerlukan regenerasi lock file yang disengaja.

Versi rilis bersumber tunggal dari `HeePosVersion` di `Directory.Build.props`; `AppInfo.Version` dihasilkan saat build dan skrip rilis membaca sumber yang sama. Untuk menaikkan versi, isi bagian `## Belum dirilis` di `CHANGELOG.md`, lalu jalankan:

```powershell
pwsh -NoProfile -File tools/BumpRelease.ps1 -Version 1.6.1
pwsh -NoProfile -File tools/CheckVersionConsistency.ps1
```

`BumpRelease.ps1` memperbarui `Directory.Build.props`, `installer/HeePOS.iss`, README, dokumen pengembang/instalasi/panduan, `update.example.json`, default uji UI, dan mempromosikan heading `Belum dirilis` secara transaksional; bila pemeriksaan konsistensi gagal, semua berkas dikembalikan. Opsi `-Root <folder>` dipakai untuk menguji salinan sementara dan `-ReleaseDate` untuk menetapkan tanggal rilis.

```powershell
dotnet restore HeePOS.slnx --locked-mode
dotnet build HeePOS.slnx -c Release --no-restore -warnaserror
dotnet run --project src/HeePOS/HeePOS.csproj
```

Untuk mengisolasi data saat pengembangan, set environment variable `HEEPOS_DATA` ke folder lain.

## Struktur

```
src/HeePOS
  Data            SQLite, repository, migrasi
  Models          Model data
  Infrastructure  Perilaku input, konverter
  Services        QRIS, TOTP, backup, struk, Excel
  ViewModels      Logika tampilan
  Views           Halaman dan dialog
  Themes          Gaya kontrol
tests/HeePOS.Tests   Unit test xUnit + coverage
tests/SmokeTest      Uji integrasi dan uji beban
tools/               Alat penandatanganan dan bantuan reset PIN
installer/           Skrip Inno Setup 6
```

## Tes

```powershell
pwsh tests/RunUnitTests.ps1 -Configuration Release
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -Configuration Release

# Uji beban (opsional): default 10.000 produk dan 50.000 transaksi
dotnet run --project tests/SmokeTest/SmokeTest.csproj -- --perf 20000 100000

# Simulasi proses mati mendadak
pwsh -File tests/PowerLossTest.ps1

# Pemeriksaan versi, skrip, dan otomatisasi bump
pwsh -NoProfile -File tools/CheckVersionConsistency.ps1
pwsh -NoProfile -File tools/CheckPowerShellScripts.ps1
pwsh -NoProfile -File tests/VersioningSelfTest.ps1
pwsh -NoProfile -File tests/CoverageCheckSelfTest.ps1
pwsh -NoProfile -File tools/CheckSecrets.ps1
pwsh -NoProfile -File tests/SecretScanSelfTest.ps1

# Uji negatif verifikasi paket (memerlukan installer/output hasil build-installer)
pwsh -NoProfile -File tests/PackagingVerificationSelfTest.ps1
```

Bila Smart App Control memblokir hasil build, tambahkan `-FromMemory` pada `RunSmokeTest.ps1`.

QA instalasi/upgrade nyata dapat dijalankan lokal memakai Windows Sandbox (membuat user lokal standar `qa`, bukan akun pengguna host):

```powershell
# Fixture sintetis skema 2..terkini (folder hasil harus baru)
pwsh -NoProfile -STA -Command '& ./tests/RunSmokeTest.ps1 -Configuration Release -TestArguments @("--release-restore", (Join-Path $env:TEMP "heepos-fixtures-qa"))'

# Uji installer/restore/uninstall/upgrade sebagai user non-admin
pwsh -NoProfile -File tests/ui/Start-InstallerSandbox.ps1 `
  -Installer installer/output/HeePOS-Setup-1.20.0.exe `
  -FixtureDirectory (Join-Path $env:TEMP "heepos-fixtures-qa/fixtures") `
  -PreviousInstaller <path-HeePOS-Setup-sebelumnya.exe>

# Uji upgrade UI interaktif (Advanced/OpenApp/Clean)
pwsh -NoProfile -File tests/ui/Start-UiSandbox.ps1 -Mode Advanced `
  -OldInstaller <path-HeePOS-Setup-lama.exe> -NewInstaller installer/output/HeePOS-Setup-1.20.0.exe

# Uji update dalam aplikasi dari GitHub Releases (butuh koneksi internet di guest)
pwsh -NoProfile -File tests/ui/Start-AppUpdateSandbox.ps1 `
  -OldInstaller <path-HeePOS-Setup-lama.exe>

# Uji UI ekspor laporan terjadwal (Excel + PDF) di Windows Sandbox
pwsh -NoProfile -File tests/ui/Start-ReportExportSandbox.ps1 `
  -Installer installer/output/HeePOS-Setup-1.20.0.exe

# Uji UI backup + kunci + backup lama + restore di Windows Sandbox
pwsh -NoProfile -File tests/ui/Start-BackupRestoreSandbox.ps1 `
  -Installer installer/output/HeePOS-Setup-1.20.0.exe `
  -FixtureDirectory (Join-Path $env:TEMP "heepos-fixtures-qa/fixtures")

# Uji UI wizard restore installer (backup terenkripsi + backup.key lintas komputer)
pwsh -NoProfile -File tests/ui/Start-InstallerRestoreSandbox.ps1 `
  -Installer installer/output/HeePOS-Setup-1.20.0.exe `
  -FixtureDirectory (Join-Path $env:TEMP "heepos-fixtures-qa/fixtures")

# Uji UI LAN end-to-end (host + terminal + TLS + rotasi sertifikat)
pwsh -NoProfile -File tests/ui/Start-LanSyncSandbox.ps1 `
  -Installer installer/output/HeePOS-Setup-1.20.0.exe

# Uji UI PIN step-up + kunci otomatis idle saat dialog modal terbuka
pwsh -NoProfile -File tests/ui/Start-AuditUxSandbox.ps1 `
  -Installer installer/output/HeePOS-Setup-1.20.0.exe

# Uji UI dasbor web pemilik LAN (HTTP/HTTPS, kode salah, rate limit)
pwsh -NoProfile -File tests/ui/Start-DashboardSandbox.ps1 `
  -Installer installer/output/HeePOS-Setup-1.20.0.exe

# Uji mandiri penandatanganan transisi rotasi kunci manifest
pwsh -NoProfile -File tests/UpdateKeyRotationSelfTest.ps1
```

Workflow `installer-qa.yml` menjalankan `tests/InstallerTest.ps1` yang sama di VM GitHub-hosted `windows-2025` yang sekali pakai (tanpa self-hosted runner): `tests/ui/RunInstallerQaHost.ps1` membuat user lokal standar sementara, menjalankan installer test sebagai user tersebut (bukan admin), lalu menghapus user dan folder kerja. Workflow berjalan otomatis pada push tag `v*` dan dapat dijalankan manual lewat **Run workflow**.

CI (`.github/workflows/ci.yml`) menjalankan restore terkunci, build `-warnaserror`, xUnit + coverage (dengan ambang minimal 50% baris dan 38% cabang), smoke test, simulasi listrik mati SQLite (`tests/PowerLossTest.ps1`), pemindaian rahasia lokal (`tools/CheckSecrets.ps1`), dan matriks restore skema 2 sampai terkini untuk push dan pull request. Job `package` memeriksa sintaks skrip PowerShell, menjalankan uji versi/bump dan pemeriksa coverage, memasang Inno Setup 6.7.4 dengan verifikasi SHA256, membangun installer tanpa kunci privat pembaruan, memverifikasi paket dengan `tools/VerifyRelease.ps1 -AllowUnsignedManifest`, lalu menjalankan `tests/PackagingVerificationSelfTest.ps1` pada salinan installer sementara. Pada push ke `main`/manual, artefak installer diunggah dan provenance-nya diattestasi. Workflow terpisah: `codeql.yml` (CodeQL C# `security-extended`), `dependency-review.yml` (menolak perubahan dependency berisiko high), `scorecard.yml` (OpenSSF Scorecard mingguan/push dengan SARIF dan badge README), dan `installer-qa.yml` (otomatis pada tag `v*` / manual di runner GitHub-hosted sekali pakai; job `published-release-qa` memverifikasi aset rilis publik dan mengattestasi installer rilis; installer-qa membuat user lokal standar sementara untuk menjalankan `tests/InstallerTest.ps1` instalasi/restore/uninstall/upgrade lalu menghapusnya). Uji beban tersedia lewat **Run workflow** dengan opsi `run_load_test`.

## Otomasi rilis

`tools/Release.ps1` mengotomatiskan alur rilis dari branch `main` yang bersih dan sama dengan `origin/main`: preflight (versi, changelog `## Belum dirilis`, kunci privat manifest, `gh`, Windows Sandbox), bump versi, pemeriksaan statis/rahasia/versi + self-test rotasi kunci, restore terkunci + build `-warnaserror` + self-test keamanan kunci SupportTool, xUnit + ambang coverage, smoke, PowerLoss, matriks restore, build installer bertanda tangan manifest, QA Windows Sandbox (installer/upgrade, wizard restore, backup/restore + kunci, LAN host/terminal, PIN/idle, dasbor web, ekspor laporan), validasi + arsip ringkasan QA `qa-summary-<versi>.json/.md`, commit metadata `SHA256SUMS.txt`, push branch + PR + tunggu checks + merge, tag, GitHub Release, unggah aset + ringkasan QA, lalu unduh ulang dan verifikasi checksum + `VerifyRelease.ps1`.

```powershell
# Preflight saja tanpa mengubah apa pun
pwsh -NoProfile -File tools/Release.ps1 -Version 1.15.0 -DryRun

# Rilis penuh (tambahkan -RequireSigned bila sertifikat code signing tersedia)
pwsh -NoProfile -File tools/Release.ps1 -Version 1.15.0 -UpdateNotes "Ringkasan rilis."
```

Gunakan `-SkipSandboxQa` hanya di mesin tanpa Windows Sandbox; langkah QA tetap dijalankan manual sebelum rilis. Paragraf status `README.md` tetap perlu diperiksa manual sebelum menjalankan skrip.

## Membuat installer

```powershell
powershell -ExecutionPolicy Bypass -File publish.ps1
pwsh -NoProfile -File build-installer.ps1
```

Hasil: `installer\output\HeePOS-Setup-1.20.0.exe`. Folder `publish\` hanya bahan installer, bukan versi portable. Detail di [installer/README.md](../installer/README.md).

Kunci privat pembaruan dapat berada di luar repo lewat `HEEPOS_UPDATE_KEY` (menggantikan path default `tools/UpdateKey/update-key.private.pem`); `HEEPOS_UPDATE_KEY_NEXT` menandatangani manifest transisi `update.json.sig2` dengan kunci berikutnya. Bila kunci utama tidak ada, manifest `update.json`/`update.json.sig` tidak dibuat dan verifikasi otomatis berjalan dalam mode `-AllowUnsignedManifest` (hanya untuk paket uji, bukan pembaruan otomatis). Bila kunci tersedia, PowerShell 7 menandatangani manifest lalu verifikasi default mewajibkan manifest bertanda tangan.

Rilis 1.6.1 memakai pasangan kunci RSA-PSS 3072-bit; public key tertanam di `src/HeePOS/Resources/update-public.pem` (dapat berisi beberapa blok `PUBLIC KEY` untuk masa transisi), sedangkan private key hanya disimpan di luar Git/secret store dan wajib dicadangkan. Upgrade 1.6.0 → 1.6.1 dilakukan manual sekali karena binary 1.6.0 memakai public key lama; prosedur rotasi bertahap ada di [CODE-SIGNING.md](CODE-SIGNING.md). Rotasi diselesaikan pada 1.18.0: blok public key lama sudah dihapus dan rilis ditandatangani hanya dengan kunci baru melalui `HEEPOS_UPDATE_KEY` (tanpa `HEEPOS_UPDATE_KEY_NEXT`/`.sig2`); pengguna versi lama yang belum memasang 1.17.0 perlu memasang installer secara manual sekali. `build-installer.ps1` menerima `-UpdateNotes` untuk catatan manifest.

Mulai rilis 1.6.3 sumber update dapat berupa **GitHub Releases** (bawaan instalasi baru, repositori dapat diubah di Pengaturan → Tentang, default `herayafpm/heepos`) atau folder lokal/USB/network. Untuk GitHub, aplikasi membaca `https://github.com/<pemilik>/<repo>/releases/latest/download/update.json`, `.sig`, dan opsional `.sig2`, memverifikasi RSA-PSS dengan kunci publik tertanam, lalu mengunduh aset `file` dari URL `releases/latest/download/<file>` ke folder sementara dengan progress/cancellation sebelum verifikasi SHA256. Repositori harus publik dan rilis harus stable (bukan draft/prerelease) dengan aset installer, `update.json`, `update.json.sig` (dan opsional `update.json.sig2` selama transisi rotasi). Instalasi lama yang sudah memiliki folder sumber tetap memakai mode folder; pengaturan disimpan di `update.mode`, `update.github_repo`, `update.source`, dan `update.auto_check`.

Restore senyap:

```powershell
.\HeePOS-Setup-1.20.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART `
  /RESTOREFILE="D:\Backup\pos-20261106-120000.db"
```

## Fitur lokal & sinkronisasi LAN (1.7.0 / skema 18)

- Migrasi 18 (`src/HeePOS/Data/Db.Local.cs`) menambah `sync_devices`, `sync_change_log`, `sync_tombstones`, `sync_outbox`, `sync_inbox`, `sync_paired_devices`; kolom `sync_uuid` pada produk/member/pemasok/PO/penjualan/shift; tabel voucher, voucher_redemptions, member_tiers, gift_cards, gift_card_transactions; stock_locations, product_stock, stock_transfers; supplier_products; markdown_rules; cash_denominations, cash_counts; kolom tambahan penjualan (voucher, gift card, tier) dan shift (closed_by, handover); serta trigger sinkronisasi stok lokasi utama dan outbox penjualan terminal.
- `VoucherRepository`, `GiftCardRepository`, `MemberTierRepository` dipakai di checkout kasir (`CashierViewModel`) dan divalidasi ulang di `SaleRepository`; void/retur mengembalikan saldo gift card.
- `StockLocationRepository` menangani transfer stok atomik; `SupplierProductRepository` menyimpan pemetaan pemasok dan menerima update harga terakhir dari penerimaan PO.
- `ExpiryMarkdownService` membuat aturan harga sementara per batch (`price_rules.source_key = expiry:<batchId>`) berdasarkan `markdown_rules`; dijalankan manual dan otomatis saat aplikasi dibuka.
- `CashCountService` menangani hitung pecahan, tutup kas buta, serah terima shift, dan laporan selisih per operator.
- `DigitalReceiptService` menyimpan PDF lokal dan membuat tautan `wa.me`/`mailto`; `LocalDataExchangeService` menyediakan impor Excel member/pemasok/satuan dan ekspor 5 CSV akuntansi.
- `BackupDestinationsService` menyalin backup terenkripsi ke beberapa folder USB/network dengan verifikasi SHA-256; `SyncPackageService` mengekspor/mengimpor paket `.heeposync` terenkripsi.
- Sinkronisasi LAN: `LanHostServer` (TCP + bingkai AES-256-GCM, token perangkat) dan `LanSyncService` (outbox penjualan, pull katalog, penerapan penjualan idempoten berdasarkan `sync_uuid`). `SyncRuntime` menjalankan host atau polling terminal tiap 3 detik dari `MainViewModel`. Pengaturan: `sync.mode`, `sync.device_name`, `sync.host_port`, `sync.pair_code`, `sync.host_address`, `sync.auto_sync`. Detail batasan di [panduan 15](panduan/15-fitur-lokal-lan.md).

## Sinkronisasi lanjutan & fitur lokal 1.8.0 (skema 19)

- Migrasi 19 menambah `cash_shifts.origin_device_id` (indeks shift terbuka unik per perangkat), `stock_locations.kind` (outlet/gudang), kolom penjualan `promo_discount`/`promo_label`, tabel `bundle_promos`, trigger outbox `shift` (buka/tutup/serah terima/mutasi) dan indeks unik `sync_uuid` transfer.
- `LanSyncService` kini mengirim shift kas lengkap (mutasi + hitung pecahan), produk (metadata, stok host tetap otoritatif, konflik last-write-wins), transfer stok, dan penjualan; host menerapkannya idempoten dan menautkan penjualan ke shift asal. Shift lokal host difilter dengan `origin_device_id=''`.
- `BundlePromoRepository` menghitung promo buy X get Y/bundle pada satuan dasar; checkout dan `SaleRepository` memvalidasi diskon promo.
- `LanDashboardServer` menyajikan dasbor HTML/JSON read-only di host LAN dengan autentikasi kode pasangan; `SyncRuntime` menjalankan/menghentikan host, dasbor, dan polling terminal.
- `SyncPackageService.Export(..., since)` mendukung paket delta berdasarkan `updated_at`.
- `StockLocationRepository.GetValuationReport` melaporkan nilai stok, transfer bersih, dan selisih per lokasi/gudang.
- `LocalDataExchangeService` menambah impor katalog multi-sheet Produk+Satuan dan ekspor riwayat penjualan Excel (Penjualan, Item, Pembayaran).

## Sinkronisasi master, TLS, multi-outlet 1.9.0 (skema 20)

- Migrasi 20 menambah tabel `outlets` (seed outlet pusat dari identitas toko) dan kolom `outlet_id` pada `sales`, `cash_shifts`, `operating_expenses`, `purchase_orders`.
- `LanSyncService`/`LanHostServer` menambah sinkronisasi member, voucher, gift card, dan purchase order terminal → host (outbox dari repository terkait; penerapan idempoten/LWW sesuai jenis data), plus `MemberCreditRepository.Charge` untuk kasbon penjualan sinkronisasi.
- `LanCertificate` membuat/membaca sertifikat self-signed di certificate store `CurrentUser\My`; `LanHostServer`/`LanSyncService` mendukung TLS opsional (`sync.tls`) dengan pin fingerprint (`sync.host_cert`), dan `LanDashboardServer` mendukung HTTPS (`dashboard.tls`).
- `OutletRepository` mengatur outlet aktif, atribusi transaksi/PO/kas/biaya, dan laporan konsolidasi per outlet; katalog LAN membawa daftar outlet ke terminal.
- `LocalDataExchangeService.ExportGeneralLedgerCsv` menghasilkan `jurnal_umum.csv` yang seimbang (debit = kredit) dari penjualan, retur, biaya, faktur, dan pembayaran pemasok.

## Faktur pemasok, log konflik, format akuntansi 1.10.0 (skema 21)

- Migrasi 21 menambah `sync_uuid` pada `supplier_invoices` dan `supplier_payments` (backfill + unique index) serta tabel `sync_conflicts`.
- `SupplierFinanceRepository` memasukkan faktur/pembayaran ke outbox terminal; `LanSyncService`/`LanHostServer` menerapkan faktur/pembayaran secara idempoten. Pembayaran tunai terminal tidak mengubah laci host.
- Penolakan perubahan master karena versi host lebih baru kini dicatat di `sync_conflicts` dan dapat dilihat lewat **Sinkronisasi → Riwayat Konflik Sinkronisasi**.
- `LocalDataExchangeService.ExportCodedJournalCsv` menulis `jurnal_import_akuntansi.csv` dengan kolom KodeAkun untuk impor ke software pembukuan lain.
- Batasan yang masih tersisa: multi-outlet tetap berbagi satu database lokal (belum database fisik terpisah per toko).

## Host multi-outlet, retur pemasok, resolusi konflik 1.11.0 (skema 22)

- Migrasi 22 menambah `outlets.db_path`, `sync_conflicts.payload`/`resolved_at`, dan `sync_uuid` pada `supplier_returns`/`supplier_refund_receipts`.
- `OutletDatabaseService` membuat database SQLCipher outlet terpisah di `outlets/<KODE>/pos.db` (salin master produk/satuan/batch/member/pemasok/voucher/gift card/aturan harga + pengaturan operasional, identitas toko dari outlet), dan `Db.UseOutletDatabase` mengarahkan `Db.Open()` per thread/async ke database tersebut. `LanHostServer` merutekan request `sync` berdasarkan `request.OutletCode`; pairing/token tersimpan per database outlet. `LanDashboardServer` menerima query `?outlet=<KODE>`.
- `OutletReportService` (tindak lanjut 1.12.0) menggabungkan laporan outlet pusat dari database utama dan outlet tambahan dari database terpisah yang dibuka read-only via `Db.OpenFile`; kegagalan file hilang/rusak dicatat per baris. `BackupDestinationsService` dan `BackupService` menyalin backup yang berhasil ke semua tujuan tambahan secara otomatis (dapat dinonaktifkan lewat `backup.auto_copy`), menyimpan status per tujuan di `backup.destination_status`, dan tidak menggagalkan backup lokal bila satu tujuan offline.
- `SupplierFinanceRepository` memasukkan retur dan refund pemasok ke outbox terminal; host menerapkannya idempoten.
- Konflik master menyimpan payload kiriman terminal. Halaman Sinkronisasi → **Riwayat Konflik Sinkronisasi** dapat **Terapkan Data Terminal** (paksa diterapkan dengan timestamp baru) atau **Pertahankan Data Host**, lalu menandai konflik selesai.

## Penyempurnaan UI 1.11.1 (skema 22)

- Sidebar utama memakai `MainViewModel.NavRoots`/`NavGroups`: menu utama (Beranda, Kasir, Riwayat, Laporan, Kas, Pengaturan) dan tiga grup dropdown (Inventaris, Penjualan, Operasional) dengan perilaku accordion yang terbuka otomatis saat halaman di dalamnya dipilih; akses per peran tetap difilter. `MainWindow.Sidebar_PreviewMouseWheel` menangani wheel-scroll di seluruh area sidebar.
- Mode Kasir layar penuh: `MainViewModel.IsCashierActive`/`IsSidebarVisible` memicu `MainWindow.UpdateCashierLayout` (jendela tanpa bingkai `WindowStyle.None`, `ResizeMode.NoResize`, maximized, kolom sidebar 0). Tombol **Menu** di header Kasir membuka sidebar sementara; memilih halaman lain memulihkan bingkai dan sidebar.
- Layar pelanggan (`CustomerDisplayWindow`) dirombak: kartu header toko dengan jam dan tanggal real-time, daftar belanja responsif dengan kolom proporsional dan scroll otomatis, ringkasan subtotal/diskon/pajak/pembulatan, jumlah item dan pcs, banner member, QRIS 240 px, tampilan kosong, serta `Viewbox` agar total panjang tetap muat.
- Tidak ada perubahan skema database (tetap 22); tes smoke mencakup mode Kasir layar penuh dan elemen layar pelanggan.

## Tindak lanjut pascarilis 1.13.0 (1.14.0)

- `ScheduledReportExportService`, `ReportExportSchedule`, dan `ReportExportScheduler` mengekspor laporan penjualan secara berkala ke folder lokal/USB/network share tanpa internet: workbook Excel (Ringkasan, Harian, Produk Terlaris, Pembayaran) dan opsional PDF ringkasan A4 (`report.export_pdf`, bawaan aktif). Periode adalah `report.export_days` hari lengkap yang berakhir kemarin (bawaan 1 hari), interval 15-10080 menit (bawaan 1440), retensi `report.export_keep_days` 0-3650 hari (bawaan 30; 0 = simpan semua) hanya menghapus file berpola `Laporan-YYYYMMDD-YYYYMMDD.xlsx/.pdf` yang melewati batas. File ditulis atomik dengan nama `Laporan-YYYYMMDD-YYYYMMDD.xlsx`/`.pdf`. Status disimpan di `report.export_last_utc`/`report.export_last_folder`/`report.export_last_file`; kegagalan folder dilaporkan dan diaudit tanpa menghapus laporan lama maupun memajukan timestamp sukses. UI ada di **Pengaturan -> Backup** (aktifkan, folder, interval, periode, retensi, PDF, simpan, ekspor manual). `ReportRepository.LoadSnapshotCore` dipakai agar ekspor latar tidak bergantung pada sesi operator.
- `tests/ui/Start-AppUpdateSandbox.ps1` + `UiAppUpdateTest.ps1` menguji update dalam aplikasi dari GitHub Releases di Windows Sandbox; `installer-qa.yml` kini memakai runner GitHub-hosted sekali pakai dengan `tests/ui/RunInstallerQaHost.ps1`.
- Checklist uji lapangan manual: [UJI-LAPANGAN.md](UJI-LAPANGAN.md), templat log: [TEMPLATE-LOG-UJI-LAPANGAN.md](TEMPLATE-LOG-UJI-LAPANGAN.md).

## Paket pembaruan

Updater hanya menerima `update.json` dengan `update.json.sig` valid (atau `update.json.sig2` yang cocok dengan kunci publik tertanam saat rotasi bertahap) dan SHA256. Uji mandiri penandatanganan dua kunci: `pwsh -NoProfile -File tests/UpdateKeyRotationSelfTest.ps1`.

```json
{
  "version": "1.20.0",
  "file": "HeePOS-Setup-1.20.0.exe",
  "sha256": "hash-sha256-file-installer",
  "notes": "Ringkasan perubahan."
}
```

```powershell
pwsh -File tools/SignUpdate.ps1 -Installer <path-installer.exe> -Version <versi>
```

Jangan mengubah manifest setelah ditandatangani.

## Code signing

`tools/SignArtifact.ps1` menandatangani aplikasi, mesin restore, dan installer. Isi `HEEPOS_SIGN_PFX` + `HEEPOS_SIGN_PFX_PASSWORD`, atau `HEEPOS_SIGN_CERT_SHA1`. Opsional: `HEEPOS_SIGNTOOL`, `HEEPOS_SIGN_STORE`, `HEEPOS_SIGN_MACHINE`, `HEEPOS_SIGN_TIMESTAMP`, `HEEPOS_SIGN_VERIFY`. Tanpa sertifikat, signing dilewati dengan peringatan.

Untuk rilis produksi gunakan `pwsh -NoProfile -File build-installer.ps1 -RequireSigned`. Mode ini mewajibkan identitas code signing dan kunci privat pembaruan, lalu menjalankan `tools/VerifyRelease.ps1 -RequireSigned` yang menolak paket bila Authenticode installer, aplikasi, atau mesin restore belum `Valid`. Laporan verifikasi mencatat `authenticode`, `authenticodeApp`, `authenticodeHelper`, dan `codeSigningRequired`. Prosedur lengkap ada di [CODE-SIGNING.md](CODE-SIGNING.md). Sertifikat produksi belum tersedia; paket rilis saat ini masih unsigned dan pipeline CI sengaja tidak menyimpan sertifikat.

## Bantuan reset PIN (khusus pembuat aplikasi)

```powershell
# Buat kunci baru hanya sekali; folder kunci wajib di luar repo dan tidak menimpa kunci lama.
pwsh -File tools/SupportTool.ps1 -Command init -KeyDir "$env:APPDATA\HeePOS\SupportKey"

# Terbitkan token dari kunci yang tersimpan di luar repo.
pwsh -File tools/SupportTool.ps1 -Command issue -KeyDir "$env:APPDATA\HeePOS\SupportKey" -Request "<kode permintaan>"
```

`tools/SupportTool.ps1` dan `PosSupportTool.exe init --out <folder>` menolak folder di dalam repo Git, menolak menimpa kunci lama, dan membatasi ACL kunci privat hanya untuk pengguna saat ini (peringatan jika `icacls` gagal). **Kunci privat reset PIN dan pembaruan (`tools/UpdateKey/update-key.private.pem`) tidak boleh disimpan di folder repo, di-commit, atau dibagikan.** Aplikasi hanya membawa kunci publik (`tools/SupportKey/support-public.pem` dan `src/HeePOS/Resources/update-public.pem`).

## Catatan desain

- Satu instance per folder data (named mutex).
- Otorisasi pemilik divalidasi di repository, bukan hanya disembunyikan di UI.
- Total transaksi dihitung ulang di lapisan data.
- Backup memakai kontainer bertahap `HEEPOS-BACKUP-2` (AES-256-GCM per blok 1 MiB) dan divalidasi sebelum diterbitkan; backup `HEEPOS-BACKUP-1` serta plaintext lama tetap dapat dipulihkan.
- Keluar sesi operator dan kunci otomatis karena idle dicatat di audit; kegagalan audit tidak membiarkan sesi tetap terbuka.
- Migrasi skema otomatis dengan backup pra-migrasi; skema yang lebih baru dari aplikasi ditolak.

## Dokumen terkait

- [CHANGELOG](../CHANGELOG.md)
- [CODE-SIGNING.md](CODE-SIGNING.md)
- [CHECKLIST-RILIS.md](CHECKLIST-RILIS.md)
- [UJI-LAPANGAN.md](UJI-LAPANGAN.md)
- [TEMPLATE-LOG-UJI-LAPANGAN.md](TEMPLATE-LOG-UJI-LAPANGAN.md)
- [PROVENANCE.md](PROVENANCE.md)
- [MIGRASI-ROLLBACK.md](MIGRASI-ROLLBACK.md)
- [Panduan pengguna](panduan/README.md)

## Status

Belum dikerjakan: sertifikat code signing produksi (pipeline `-RequireSigned` sudah siap; lihat [CODE-SIGNING.md](CODE-SIGNING.md)), cloud/multi-outlet pusat, payment gateway otomatis, dan TLS bersertifikat CA untuk LAN. Batasan keamanan yang masih terdokumentasi: tanpa rahasia outlet bingkai LAN memakai kunci pasangan bersama, kunci backup ekspor mentah harus disimpan di media aman, dan kode pasangan bersama seluruh subnet LAN tepercaya; lihat [SECURITY.md](../SECURITY.md). Runbook migrasi dan rollback ada di [MIGRASI-ROLLBACK.md](MIGRASI-ROLLBACK.md).

Sinkronisasi LAN 1.11.1 mencakup penjualan, shift kas, master produk (metadata; stok host otoritatif), transfer stok, katalog host→terminal, member, voucher, gift card, pembelian/PO (termasuk penerimaan stok idempoten), serta faktur, pembayaran, retur, dan refund pemasok. Host multi-outlet 1.11.0 melayani database SQLCipher terpisah per outlet (`outlets/<KODE>/pos.db`). Konflik perubahan master dicatat di `sync_conflicts` dan dapat diselesaikan manual dari halaman Sinkronisasi. Uji lapangan multi-PC dengan firewall dan perangkat nyata tetap diperlukan.

### Model ancaman LAN

- Protokol sinkronisasi ditujukan untuk **jaringan lokal toko yang tepercaya**. Setiap bingkai JSON dienkripsi AES-256-GCM dengan kunci turunan PBKDF2-SHA256 (100.000 iterasi) dari kode pasangan host dan nonce acak per bingkai. Bila rahasia outlet diatur, kunci sesi diturunkan dari kode pasangan + kode outlet + rahasia outlet (`HeePOS-LAN-v2`) sehingga bingkai antar-outlet terpisah; tanpa rahasia outlet bingkai memakai kunci kode pasangan bersama. Kode pasangan baru dibuat acak 12 karakter (sekitar 60 bit); kode pasangan wajib 8-20 karakter, kode lama 4-7 karakter sudah tidak didukung, dan host memigrasikan kode lama ke kode acak 12 karakter saat dijalankan. Otorisasi per outlet memakai `sync.outlet_secrets` di host (`KODE=RAHASIA; ...`) dan `sync.outlet_secret` di terminal.
- Host membatasi percobaan kode pasangan salah dan token perangkat salah per alamat IP/perangkat: setelah 5 kegagalan dalam 5 menit, koneksi ditahan dengan backoff eksponensial 30 detik hingga 15 menit. Dasbor web memakai token acak 20 karakter yang terpisah dari kode pasangan sinkronisasi dan membatasi percobaan token salah dengan mekanisme serupa. Koneksi aktif dibatasi 32 per server, frame LAN maksimal 16 MB, dan handshake TLS mengikuti timeout.
- Permintaan `sync` dengan `RequestId` dan payload identik dalam jendela 10 menit dikembalikan dari cache jawaban (dibatasi jumlah entri dan byte) tanpa menjalankan ulang efek samping (proteksi replay); cache diperiksa setelah autentikasi. Klien mengisi `IssuedAtUtc`; host mewajibkan timestamp valid dan menolak permintaan lebih tua dari 5 menit (atau >1 menit di masa depan). Respons host menggemakan `RequestId` dan klien menolak respons yang tidak cocok. Pin TLS hanya dipelajari setelah balasan host valid. Idempotensi berbasis `sync_uuid` serta inbox/outbox tetap menjadi lapisan kedua. Klien lama yang memakai ulang `RequestId` untuk payload berbeda tetap dilayani sebagai permintaan baru.
- Panggilan jaringan sinkron dari UI memakai timeout yang benar-benar menutup socket dan `ConfigureAwait(false)` di `LanCrypto`, sehingga kode pasangan salah / server tidak membalas tidak membekukan UI. Kunci otomatis idle menutup dialog modal yang terbuka lalu mengunci sesi. Aksi tulis sensitif di halaman fitur lokal, stok masuk, tombol Backup Sekarang sidebar, aksi Data/Aktivitas, dan pengaturan pembaruan meminta PIN Pemilik (step-up) bila PIN aktif.
- Aktifkan `sync.tls` (TLS 1.2/1.3, sertifikat self-signed yang dipin terminal setelah koneksi terautentikasi) dan batasi port host lewat firewall. Sertifikat dapat dirotasi dari halaman Sinkronisasi; setelah rotasi, tekan **Hapus Pin Sertifikat Host** di setiap terminal agar fingerprint baru dipelajari ulang. Untuk jaringan yang tidak tepercaya atau lintas lokasi, gunakan VPN/tunnel dan jangan membuka port LAN ke internet. Pengaturan `sync.outlet_secrets`/`sync.outlet_secret` kini juga dipakai untuk enkripsi bingkai per outlet, bukan hanya otorisasi. Mutasi master/refund gift card dan retur/void penjualan dari terminal memakai operasi delta idempoten; di mode Terminal pembayaran gift card secara bawaan memerlukan host terhubung dan reservasi saldo (`sync.gift_card_require_online`, `gift_card_reserve`, kedaluwarsa 15 menit) agar saldo tidak terpakai ganda; penjualan tersinkron mengonsumsi reservasi lalu host memvalidasi ulang saldo.

QA otomatis 28-30 Desember 2026 di Windows Sandbox (user lokal standar `qa`, tanpa .NET SDK di guest): `tests/InstallerTest.ps1` lulus **79 pemeriksaan** untuk rilis 1.20.0 (instalasi, restore v2-v22, fixture invalid, uninstall, upgrade 1.19.0 -> 1.20.0); `tests/ui/UiUpgradeTest.ps1` lulus untuk mode **Advanced** (118 pemeriksaan), **OpenApp** (113), dan **Clean** (94) pada upgrade UI 1.19.0 -> 1.20.0 (kini dijalankan otomatis oleh `Release.ps1`); `tests/ui/UiAppUpdateTest.ps1` lulus **32 pemeriksaan** untuk update dalam aplikasi 1.19.0 -> 1.20.0 dari GitHub Releases (pasca-rilis otomatis) dan **35 pemeriksaan** untuk mode folder lokal/USB (manifest/checksum, pasang senyap, buka ulang, login, data akun utuh; versi target dibaca dinamis dari `Directory.Build.props`); `tests/ui/UiReportExportTest.ps1` lulus **34 pemeriksaan** untuk UI ekspor laporan terjadwal; `tests/ui/UiBackupRestoreTest.ps1` lulus **62 pemeriksaan** untuk ekspor `backup.key` mentah dan kunci lokal DPAPI, backup lama, tujuan valid/tidak valid, retensi, dan restore; `tests/ui/UiInstallerRestoreTest.ps1` lulus **47 pemeriksaan** untuk wizard restore installer termasuk penolakan backup rusak dan migrasi kunci impor ke DPAPI; `tests/ui/UiLanSyncTest.ps1` lulus **68 pemeriksaan** untuk dua instance host/terminal dengan data terpisah; `tests/ui/UiAuditUxTest.ps1` lulus **48 pemeriksaan** untuk PIN step-up dan kunci otomatis idle; `tests/ui/UiDashboardTest.ps1` lulus **51 pemeriksaan**, termasuk token dasbor 20 karakter terpisah dan penolakan kode pasangan sinkronisasi. Uji beban `SmokeTest --perf 10000 50000` lulus dalam 22,6 detik; `tests/UpdateKeyRotationSelfTest.ps1`, `tests/SupportKeySafetySelfTest.ps1`, dan `tests/SbomSelfTest.ps1` lulus. Audit dan hardening 1.18.0-1.20.0 menambah unit/integrasi untuk perlindungan DPAPI dan migrasi `backup.key`, penolakan kunci DPAPI rusak, pembersihan berkas sementara startup, mode ketat kode pasangan default + migrasi kode host legacy, rahasia otorisasi per outlet, operasi delta gift card idempoten/konflik/refund, serta pemeliharaan saldo lokal dengan outbox pending; total xUnit **419 lulus** (cakupan baris 55,05%, cabang 41,27%); hardening 1.20.0 menambah tes kunci sesi per outlet, guard gift card offline, ekspor kunci backup terenkripsi kata sandi + dekripsi, dan sinkronisasi retur/void penjualan idempoten.

Daftar periksa uji perangkat fisik dan lapangan yang tetap wajib manual ada di [UJI-LAPANGAN.md](UJI-LAPANGAN.md). Belum diuji pada perangkat nyata: printer thermal dan A4 fisik, scanner dan timbangan fisik, laci kas, QRIS lintas bank, restore lintas mesin, Smart App Control aktif, dan pemutusan listrik fisik.

Sebelum dipakai produksi: uji instalasi di PC toko, uji printer dan scanner, uji QRIS nominal kecil, uji backup/restore, dan uji impor dengan data nyata.
