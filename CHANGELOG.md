# Riwayat Perubahan

## [1.22.0] - 31 Desember 2026

- **Pelepasan reservasi gift card eksplisit:** terminal dapat mengirim `gift_card_release` idempoten; checkout yang gagal setelah reservasi berhasil melepaskan saldo di host secara otomatis (fallback kedaluwarsa 15 menit tetap ada).
- **Fuzzing/property tests:** FsCheck ditambahkan untuk parser QRIS TLV, nominal uang, token bantuan, dan kunci backup terenkripsi; fuzz test menemukan dan memperbaiki bug panjang TLV negatif di `QrisService`.
- **Provenance untuk Scorecard:** workflow tag menerbitkan bundle `provenance-<versi>.intoto.jsonl` dari attestation GitHub, diverifikasi offline dengan `gh attestation verify --bundle`, dan aset provenance v1.21.0 di-backfill dari attestation yang sudah ada.
- **QA UI tambahan:** aplikasi diuji restore dari kunci terenkripsi lintas data folder (prompt kata sandi salah ditolak, benar berhasil); LAN UI diuji penjualan terminal tersinkron, void, dan retur parsial tampil di host.
- **Tindak lanjut Scorecard:** migrasi ruleset tidak dilakukan karena Scorecard v5.7.0 belum membaca ruleset dan branch protection klasik `main` tetap aktif/diverifikasi; temuan serta bukti diperbarui di `docs/PROVENANCE.md`.
- **Bukti QA rilis 1.22.0:** 11 blok QA sandbox lulus (`qa-summary-1.22.0.json/.md`: installer-upgrade 82, installer-restore 55, backup-restore-key 101, lan-sync 133, audit-ux 48, dashboard 51, report-export 34, app-update-folder 35, upgrade-advanced 118, upgrade-openapp 113, upgrade-clean 94), termasuk restore kunci terenkripsi lintas data folder dan sinkronisasi penjualan/void/retur via UI LAN; xUnit 433 lulus (baris 55,83%, cabang 41,96%); SBOM 37 komponen; installer SHA256 `798e43ede19a944fd7304a06620b1a0bf15e0d48652fee2adb7aacc92d2629b4`, Authenticode `NotSigned`, manifest bertanda tangan kunci rotasi baru tanpa `.sig2`; `provenance-1.22.0.intoto.jsonl` diterbitkan otomatis oleh job tag `published-release-qa` dan terverifikasi offline; `tests/VerifyPublishedRelease.ps1` lulus; OpenSSF Scorecard publik naik ke 7,8 dengan Fuzzing 10. QA pasca-rilis update GitHub 1.21.0 -> 1.22.0 belum dapat dijalankan ulang pada host ini karena proses Windows Sandbox macet setelah rilis.

## [1.21.0] - 30 Desember 2026

- **Reservasi saldo gift card online:** di mode Terminal pembayaran gift card meminta host menahan saldo (`gift_card_reserve`, idempoten per ReservationId, kedaluwarsa otomatis 15 menit); penjualan tersinkron mengonsumsi reservasi tanpa memotong saldo dua kali. Guard `sync.gift_card_require_online` tetap aktif default; mode offline dapat diizinkan secara sadar dengan risiko terdokumentasi.
- **Paritas finansial retur/void di host:** retur penjualan terminal kini membalik poin/member spend dan kasbon di host mengikuti aturan lokal (void sudah membalik poin/kasbon/stok); stok/batch/retur tetap diterapkan idempoten.
- **Kunci backup terenkripsi langsung di installer:** halaman **Kata Sandi Kunci Backup** muncul otomatis untuk file `*.key` terenkripsi (PBKDF2-SHA256 + AES-256-GCM), didukung parameter `/RESTOREKEYPASSWORD` untuk instalasi senyap; `PosRestoreTool` mendekripsi ke file sementara terlindungi DPAPI lalu menghapusnya.
- **Kode pasangan legacy dihapus:** opsi `sync.require_strong_pair_code` dan penerimaan kode 4–7 karakter dihapus; kode pasangan wajib 8–20 karakter dan host selalu memigrasikan kode lama ke kode acak 12 karakter.
- **QA UI & pasokan:** `UiLanSyncTest` mengisi field rahasia outlet, menolak rahasia outlet salah, dan memastikan mode ketat lama sudah hilang; `UiBackupRestoreTest` menjalankan ekspor kunci terenkripsi lengkap (dialog kata sandi, simpan, verifikasi header/103 byte); `UiInstallerRestoreTest` menguji halaman **Kata Sandi Kunci Backup** (salah ditolak, benar melanjutkan restore); `InstallerTest` menguji `/RESTOREKEYPASSWORD` untuk restore senyap; job workflow tag mengattest installer rilis; badge OpenSSF Scorecard ditambahkan dan temuan/faktor eksternal dicatat di `docs/PROVENANCE.md`.
- **Tes tambahan:** pengujian reservasi gift card (klien token, pemakaian ganda, ID/nominal bentrok, kedaluwarsa dan fallback redeem), dekripsi kunci terenkripsi via `RestoreCommand` (kunci benar, kata sandi salah/kosong, file rusak/terpotong), antrean outbox retur/void terminal, paritas host kumulatif poin/spend/kasbon retur, dan penolakan penyesuaian sebelum penjualan atau setelah void.
- **Bukti QA rilis 1.21.0:** 11 blok QA sandbox lulus (`qa-summary-1.21.0.json/.md`: installer-upgrade 82, installer-restore 55, backup-restore-key 72, lan-sync 74, audit-ux 48, dashboard 51, report-export 34, app-update-folder 35, upgrade-advanced 118, upgrade-openapp 113, upgrade-clean 94), termasuk ekspor/impor kunci terenkripsi dan `/RESTOREKEYPASSWORD`; QA pasca-rilis update GitHub 1.20.0 -> 1.21.0 32/32 lulus; verifikasi rilis publik `tests/VerifyPublishedRelease.ps1` dan job `published-release-qa` workflow tag lulus termasuk attestation provenance installer; OpenSSF Scorecard sukses; xUnit 426 lulus (baris 55,53%, cabang 41,73%); SBOM 34 komponen; installer SHA256 `55fce76dff7ddf76beedda1b0d2289c9060806af0b217ea7d32a2efcd66f75b3`, Authenticode `NotSigned`, manifest bertanda tangan kunci rotasi baru tanpa `.sig2`.

## [1.20.0] - 30 Desember 2026

- **Dokumentasi repo arsip:** catatan repo arsip privat lama dihapus dari README/SECURITY setelah pemilik menghapus repo tersebut.
- **Bukti QA rilis 1.20.0:** 11 blok QA sandbox lulus (termasuk retry otomatis saat Sandbox timeout), QA pasca-rilis update GitHub 32/32 lulus, verifikasi rilis publik `tests/VerifyPublishedRelease.ps1` lulus di job workflow tag, OpenSSF Scorecard sukses, xUnit 419 lulus (baris 55,05%, cabang 41,27%), manifest ditandatangani kunci rotasi baru tanpa `.sig2`.
- **Bukti QA rilis 1.19.0:** 11 blok QA sandbox lulus (`qa-summary-1.19.0.json/.md`: installer-upgrade 79, installer-restore 47, backup-restore-key 62, lan-sync 68, audit-ux 48, dashboard 51, report-export 34, app-update-folder 35, upgrade-advanced 118, upgrade-openapp 113, upgrade-clean 94), QA pasca-rilis update GitHub 32/32 lulus otomatis di `tools/Release.ps1`, manifest ditandatangani kunci rotasi baru tanpa `.sig2`; xUnit 416 lulus, cakupan baris 54,75%, cabang 41,1%.

## [1.19.0] - 30 Desember 2026

- **Isolasi enkripsi penuh per outlet:** bila `sync.outlet_secrets`/`sync.outlet_secret` diatur, bingkai LAN memakai kunci sesi terpisah per outlet (`HeePOS-LAN-v2` dari kode pasangan + kode outlet + rahasia outlet); tanpa rahasia outlet tetap memakai kunci kode pasangan bersama. `tests/LanSecurityTests` memverifikasi turunan kunci berbeda per outlet/rahasia, dan host mencoba kandidat kunci hanya untuk mendekripsi bingkai pertama lalu memakai kunci sesi yang cocok untuk seluruh koneksi. Terminal dengan rahasia salah ditolak di lapisan enkripsi (koneksi ditutup).
- **Perlindungan gift card offline:** di mode Terminal, `sync.gift_card_require_online` (default aktif, checkbox di halaman Sinkronisasi) memeriksa koneksi host sebelum `SaleRepository.CreateSale` menerima pembayaran Gift Card sehingga saldo bersama tidak dipakai ganda saat offline; dapat dinonaktifkan secara sadar (risiko terdokumentasi).
- **Ekspor kunci backup terenkripsi kata sandi:** `BackupKeyExport.ExportEncrypted` menulis format `HEEPOS-BACKUP-KEY-AESGCM-1` (PBKDF2-SHA256 200.000 iterasi + AES-256-GCM, salt/nonce acak, verifikasi balik sebelum simpan); aplikasi meminta kata sandi saat restore kunci terenkripsi (file sementara terlindungi DPAPI dihapus setelah restore), dan `tools/Decrypt-BackupKey.ps1` menyediakan dekripsi untuk restore installer.
- **Sinkronisasi retur/void penjualan:** terminal mengantrekan operasi `sale_adjustment` (void/return) dengan OperationId outbox; host menerapkan secara idempoten ke penjualan tersinkron (status void, `returned_qty`, `sale_returns`/`sale_return_items`, pengembalian stok/batch, pergerakan stok, poin/kasbon void), dan host memproses penyesuaian setelah penjualan dalam permintaan yang sama.
- **Mode ketat kode pasangan menjadi default:** `sync.require_strong_pair_code` kini aktif secara bawaan; host memigrasikan kode pasangan lama 4-7 karakter ke kode acak 12 karakter saat dijalankan, terminal perlu memasukkan kode baru, dan mode ketat tetap dapat dinonaktifkan sementara untuk kompatibilitas.
- **Rahasia otorisasi per outlet:** pengaturan host `sync.outlet_secrets` (`KODE=RAHASIA; ...` di halaman Sinkronisasi) dan `sync.outlet_secret` di terminal memungkinkan host menolak permintaan sinkronisasi untuk outlet tertentu bila rahasia kosong/salah; rahasia memakai pembanding waktu-konstan, percobaan salah dibatasi, dan nilai rahasia disembunyikan di audit. Bingkai LAN tetap dienkripsi dengan kunci turunan kode pasangan bersama (gunakan TLS untuk jaringan tidak tepercaya).
- **Delta refund gift card:** void/retur yang mengembalikan saldo gift card kini mengirim operasi delta `refund` idempoten ke host, sehingga saldo host mengikuti pengembalian dari terminal tanpa menimpa mutasi lain; delta refund negatif ditolak dan dicatat konflik.
- **Otomasi QA rilis diperluas:** `tools/Release.ps1` kini menjalankan QA wizard upgrade UI mode Advanced/OpenApp/Clean sebelum rilis (bila installer rilis sebelumnya tersedia), memasukkan ketiga hasilnya ke `qa-summary`, menjalankan QA pasca-rilis update dalam aplikasi dari GitHub Releases setelah rilis diterbitkan, dan mengulang otomatis sekali bila Windows Sandbox timeout (exit 2) setelah reset host.
- **Workflow rilis & pasokan:** `installer-qa.yml` kini memiliki job `published-release-qa` yang menjalankan `tests/VerifyPublishedRelease.ps1` untuk memverifikasi aset rilis publik (`update.json`, `update.json.sig`, checksum installer, QA/SBOM) dan endpoint `releases/latest/download/update.json`/`.sig`; ditambah workflow OpenSSF Scorecard mingguan/push (`scorecard.yml`) dengan upload SARIF. Aturan branch `main` (wajib PR, checks `verify` + `package`, larangan force-push/hapus) tetap aktif.
- **Kustodian kunci pembaruan:** ditambah `tools/Check-UpdateKeyCustody.ps1` untuk memeriksa kunci privat berada di luar repo, fingerprint cocok dengan public key tertanam, ACL, dan peringatan kunci lama yang sudah dipensiunkan; `tools/UpdateKey/README.txt` dan `docs/CODE-SIGNING.md` diperbarui.
- **Ajakan kolaborasi publik:** README/CONTRIBUTING/SECURITY menjelaskan keterbatasan code signing produksi dan uji perangkat fisik, serta membuka undangan kontribusi melalui templat issue Kolaborasi / uji perangkat.
- **Bukti QA pasca-rilis 1.17.0 -> 1.18.0:** update dalam aplikasi via GitHub Releases lulus 32 pemeriksaan, mode folder lokal/USB lulus 35 pemeriksaan, dan wizard upgrade UI lulus mode Advanced (118), OpenApp (113), Clean (94); bukti diperbarui di `docs/UJI-LAPANGAN.md` dan `docs/PENGEMBANGAN.md`. Rilis 1.18.0 lulus 8 blok QA sandbox (`qa-summary-1.18.0.json/.md`: installer-restore 47/47 termasuk migrasi DPAPI) dengan manifest ditandatangani hanya oleh kunci rotasi baru.

## [1.18.0] - 30 Desember 2026

- **Hardening backup key dengan DPAPI:** salinan lokal `backup.key` di folder data kini dibungkus Windows DPAPI (`CurrentUser`) dengan entropi aplikasi dan ACL ketat; file mentah 32 byte dari versi lama tetap diterima lalu otomatis dimigrasikan saat aplikasi dibuka. **Ekspor Kunci Backup** tetap menulis kunci mentah portabel untuk restore di komputer lain dan cadangan, dengan verifikasi salinan serta sidik jari kunci mentah yang kompatibel dengan ekspor lama. Restore, fixture QA, dan tes backup/restore diperbarui; `backup.key` lokal yang disalin ke akun/komputer lain ditolak dengan pesan jelas.
- **Pembersihan berkas sementara sensitif saat startup:** `TemporaryFileCleanup` menghapus sisa `heepos-validate-*.db` (+ WAL/SHM), `heepos-plaintext-*.db`, direktori `heepos-catalog-*`, staging restore/enkripsi `restore-*.tmp`, `backup.key.tmp-*`, `*.enc-*`, serta folder unduhan update yang lebih dari sehari, tanpa menyentuh database aktif atau file lain.
- **Mode ketat kode pasangan LAN:** pengaturan `sync.require_strong_pair_code` (checkbox di halaman Sinkronisasi) menolak kode pasangan legacy 4-7 karakter di host, terminal, dan validasi UI; kode baru 8-20 karakter tetap diwajibkan, sedangkan mode bawaan tetap menerima kode lama dengan peringatan.
- **Sinkronisasi gift card delta:** mutasi create/top up/adjust/set_active dari terminal dikirim sebagai operasi delta idempoten dengan UUID outbox; host menjumlahkan delta secara aditif, menolak saldo negatif/overflow dan mencatat konflik, serta tidak menerapkan operasi ganda. Katalog host tidak menimpa saldo lokal yang masih memiliki outbox gift card pending. Snapshot lama tanpa payload delta tetap didukung untuk kompatibilitas.
- **Penyelesaian rotasi kunci manifest pembaruan:** karena rilis transisi 1.17.0 belum dipakai luas, public key lama dihapus dari `src/HeePOS/Resources/update-public.pem` dan kunci rotasi fingerprint `bddfc82ac1ad7a234bf70dcb7b284baf6c7ebeb90fa04e765a06ed67251db577` menjadi satu-satunya kunci tepercaya. Rilis berikutnya ditandatangani hanya dengan kunci baru melalui `HEEPOS_UPDATE_KEY` (tanpa `HEEPOS_UPDATE_KEY_NEXT`); `update.json.sig2` tidak lagi diproduksi. Pengguna versi lama yang belum pernah memasang 1.17.0 perlu memasang installer 1.17.0/1.18.0 secara manual sekali. Prosedur dan status ada di `docs/CODE-SIGNING.md`.
- **Bukti QA pasca-rilis 1.16.0 -> 1.17.0:** update dalam aplikasi via GitHub Releases lulus 32 pemeriksaan, mode folder lokal/USB lulus 35 pemeriksaan, dan wizard upgrade UI lulus mode Advanced (118), OpenApp (113), Clean (94); bukti diperbarui di `docs/UJI-LAPANGAN.md` dan `docs/PENGEMBANGAN.md`.

## [1.17.0] - 30 Desember 2026

- **QA update lanjutan 1.15.0 -> 1.16.0:** update dalam aplikasi via GitHub Releases lulus 32 pemeriksaan; wizard upgrade UI lulus mode Advanced (118), OpenApp (113), dan Clean (94). `Start-AppUpdateSandbox.ps1`/`UiAppUpdateTest.ps1` kini juga mendukung mode folder lokal/USB (`-SourceMode Folder -LocalPackageDirectory`) agar update dapat diuji sebelum rilis; `tools/Release.ps1` menjalankan QA update aplikasi mode folder dengan paket bertanda tangan lokal dan memasukkannya ke ringkasan QA. `Start-UiSandbox.ps1` kini mengembalikan exit code gagal bila runner guest gagal. QA dasbor UI diperluas menjadi 51 pemeriksaan (token dasbor terpisah + penolakan kode pasangan sinkronisasi di dasbor).
- **Audit keamanan lanjutan (backup, LAN/dasbor, autentikasi):**
  - Backup: penulisan/impor `backup.key` dibuat atomik (tulis sementara + flush + verifikasi + rename), file parsial/staging lama dibersihkan dan tidak dihitung kuota, `Flush(true)` untuk kontainer terenkripsi, validasi ukuran arsip legacy, `ReplaceFile` tidak lagi menghapus backup lama secara non-atomik, ekspor `backup.key` atomik, restore menolak database aktif sebagai sumber, path laporan `PosRestoreTool` tidak boleh menimpa data/kunci, dan installer menghormati `HEEPOS_DATA` untuk restore/clean data.
  - LAN/dasbor: token dasbor acak dipisahkan dari kode pasangan sinkronisasi (kode pasangan ditolak di dasbor), batas koneksi aktif 32 per server, `MaxFrame` LAN diturunkan ke 16 MB, handshake TLS mengikuti timeout, header CSP/X-Frame-Options/Referrer-Policy/HSTS ditambahkan, 429 mengirim `Retry-After`, outlet non-pusat tanpa database terpisah ditolak 404 tanpa membuat/memigrasi file pada GET, cache replay dibatasi byte, pin TLS hanya dipelajari setelah balasan host valid, `IssuedAtUtc` wajib untuk `sync`, dan penjualan terminal divalidasi ulang (total, pajak, diskon, poin, pembayaran, kembalian, gift card) di host.
  - Sinkronisasi: `ReceivedQty` PO tidak dapat turun (mencegah penerimaan stok ganda); impor paket `.heeposync` memvalidasi nilai produk/member/voucher/gift card, mempertahankan/memperbarui `IsStockless`, `ScalePlu`, telepon/kode member, saldo/status/kedaluwarsa gift card beserta jurnal transaksi, memakai `ValidateManager` dalam transaksi, dan tidak lagi menulis JSON plaintext ke folder temp.
  - Autentikasi/UI: tombol Backup Sekarang di sidebar memerlukan Pemilik + PIN; aksi Data/Aktivitas (buka folder data/log, periksa database, muat ulang audit) memerlukan owner/PIN; ekspor database plaintext dicatat di audit; kegagalan TOTP, token bantuan, login username tidak dikenal/terkunci, dan pemasangan update diaudit; perbandingan kode TOTP constant-time; umur nonce bantuan dibatasi 1 hari; audit perubahan pengaturan menyimpan nilai lama -> baru yang disanitasi tanpa membocorkan rahasia.
- **Persiapan rotasi kunci manifest pembaruan:** public key RSA-PSS 3072-bit baru (fingerprint SHA-256 `bddfc82ac1ad7a234bf70dcb7b284baf6c7ebeb90fa04e765a06ed67251db577`) ditambahkan ke `src/HeePOS/Resources/update-public.pem` sambil mempertahankan public key lama. Kunci privat baru berada di luar repo; rilis transisi berikutnya wajib ditandatangani dengan kunci lama (`HEEPOS_UPDATE_KEY`) dan kunci baru (`HEEPOS_UPDATE_KEY_NEXT`), lalu blok kunci lama baru dihapus setelah rilis transisi terpasang luas. Prosedur ada di `docs/CODE-SIGNING.md`.
- **SBOM dan dokumentasi rilis:** `tools/New-ReleaseSbom.ps1` + `tests/SbomSelfTest.ps1` membuat SBOM CycloneDX 1.5 dari seluruh `packages.lock.json`; `tools/Release.ps1` dan CI membuat/verifikasi/mengunggah `sbom-<versi>.cdx.json`. Ditambah [CHECKLIST-RILIS.md](docs/CHECKLIST-RILIS.md), [PROVENANCE.md](docs/PROVENANCE.md), dan [TEMPLATE-LOG-UJI-LAPANGAN.md](docs/TEMPLATE-LOG-UJI-LAPANGAN.md), serta pembaruan [UJI-LAPANGAN.md](docs/UJI-LAPANGAN.md) dan [PENGEMBANGAN.md](docs/PENGEMBANGAN.md).

## [1.16.0] - 29 Desember 2026

- **Rotasi kunci manifest pembaruan (bertahap):**
  - `UpdateService` membaca satu atau beberapa blok public key dari `update-public.pem`; manifest sah bila tanda tangan `update.json.sig` atau tanda tangan transisi opsional `update.json.sig2` cocok dengan salah satu kunci tertanam.
  - `tools/SignUpdate.ps1`, `build-installer.ps1`, `tools/VerifyRelease.ps1`, dan `tools/Release.ps1` mendukung `.sig2`, variabel `HEEPOS_UPDATE_KEY` (path kunci utama di luar repo) dan `HEEPOS_UPDATE_KEY_NEXT` (kunci berikutnya untuk transisi). Aset rilis `.sig2` ikut diunggah/diverifikasi bila ada; CI memeriksa `.sig2` tidak dibuat tanpa kunci privat.
  - `tests/UpdateKeyRotationSelfTest.ps1` (dijalankan di job `package`) dan unit test `UpdateServiceTests`/`GitHubUpdateServiceTests` memverifikasi penandatanganan dua kunci, pembersihan `.sig2` basi, override env, penolakan kunci tidak valid, dan staging dengan signature tambahan; `tools/NewUpdateKey.ps1` membuat kunci baru hanya di luar folder repo dan dapat menambahkan public key ke resource tanpa menghapus kunci lama. Prosedur rotasi ada di `docs/CODE-SIGNING.md`.
- **QA UI PIN step-up & kunci otomatis idle:** `tests/ui/Start-AuditUxSandbox.ps1` + `UiAuditUxTest.ps1` + `RunAuditUxTest.ps1` menguji aktivasi PIN + authenticator lewat UI, penolakan PIN salah, pembatalan aksi tanpa menyimpan, lanjut setelah PIN benar, pengaturan kunci otomatis 1 menit, penutupan dialog modal saat idle, dan login ulang di Windows Sandbox 1.15.0 (48 pemeriksaan lulus).
- **QA UI dasbor web LAN + multi-outlet:** `tests/ui/Start-DashboardSandbox.ps1` + `UiDashboardTest.ps1` + `RunDashboardTest.ps1` menguji aktif/nonaktif dasbor, HTTP dan HTTPS, `/api/summary`, kode pasangan benar/salah/rate limit 429, ringkasan penjualan dan stok menipis, outlet `CBG` dengan database terpisah, dan outlet tidak dikenal 404 di Windows Sandbox 1.15.0 (49 pemeriksaan lulus).
- **QA jalur gagal & retensi:**
  - `UiBackupRestoreTest.ps1` (62 pemeriksaan) menambah tujuan backup tidak valid -> backup lokal tetap sukses, status `GAGAL` tampil, dan retensi backup menghapus file lama tetapi mempertahankan backup terbaru.
  - `UiReportExportTest.ps1` (34 pemeriksaan) menambah retensi laporan lama dan folder tujuan berupa berkas -> error jelas tanpa mengubah laporan terbaru.
  - `UiInstallerRestoreTest.ps1` (46 pemeriksaan) menambah backup rusak (`not-sqlite.db`) ditolak di wizard tanpa keluar dari halaman Backup Key.
- **Otomasi rilis:** `tools/Release.ps1` kini ikut menjalankan QA PIN/idle dan dasbor web, menolak arsip QA yang hilang/gagal, serta menulis + mengunggah `qa-summary-<versi>.json` dan `qa-summary-<versi>.md` berisi seluruh hasil QA sandbox sebagai bukti rilis yang persisten. Self-test rotasi kunci dan keamanan kunci SupportTool ikut dijalankan di rilis lokal dan CI.
- **Perbaikan audit lanjutan:**
  - Ekspor jurnal umum dan jurnal import akuntansi kini membangun baris dari struktur data yang sama (tidak membaca ulang CSV), menetralkan semua sel termasuk Debit/Kredit, dan tidak memecah field multi-baris menjadi record palsu; ditambah unit test regresi.
  - Impor Excel produk/member/pemasok/satuan tidak lagi menghapus atau mereset field opsional yang kolomnya tidak ada/kosong: stok minimum, pelacakan kedaluwarsa, email/alamat/catatan/batas kasbon member, telepon/alamat/catatan pemasok, barcode satuan, dan status aktif satuan dipertahankan. Nilai eksplisit (mis. batas kasbon `0`) tetap diterapkan.
  - `SupportTool.ps1` dan `PosSupportTool` kini menolak folder kunci privat di dalam repo Git, menolak menimpa kunci lama, dan membatasi ACL kunci privat ke pengguna saat ini (peringatan bila `icacls` gagal); default folder kunci berada di `%APPDATA%\HeePOS\SupportKey`. Ditambah `tests/SupportKeySafetySelfTest.ps1` yang memverifikasi penolakan, ACL, dan token hasil tanda tangan.
  - Ekspor/cetak laporan dari halaman Laporan kini melewati gerbang PIN Pemilik (`RequireManager`), dan judul laporan teks ke Excel dinetralkan dengan `SpreadsheetText.Safe`.
- **QA update & upgrade 1.14.0 -> 1.15.0:** update dalam aplikasi dari GitHub Releases lulus 32 pemeriksaan; wizard upgrade interaktif lulus mode Advanced (118), OpenApp (113), dan Clean (94).
- **Uji beban ulang:** `SmokeTest --perf 10000 50000` lulus (22,6 detik; buat 50.000 transaksi 3.243 ms, ringkasan 365 hari 69 ms, snapshot laporan 809 ms, ekspor Excel 266 ms, backup 7.838 ms, validasi backup 3.546 ms).
- **Dokumentasi keamanan:** `docs/CODE-SIGNING.md` diperbarui dengan prosedur rotasi kunci bertahap dan `SECURITY.md` menjelaskan dukungan multi-key/`.sig2`.

## [1.15.0] - 28 Desember 2026

- **QA update dalam aplikasi:** `Start-AppUpdateSandbox.ps1` membaca versi target dari `Directory.Build.props` dan meneruskannya ke `UiAppUpdateTest.ps1`; pemeriksaan catatan rilis tidak lagi bergantung pada teks rilis tertentu. Diuji 1.13.0 -> 1.14.0 di Windows Sandbox (32 pemeriksaan lulus).
- **Pemindai rahasia lokal:** `tools/CheckSecrets.ps1` + `tests/SecretScanSelfTest.ps1` memindai file ter-track untuk pola kunci/token umum dan nama berkas kunci/sertifikat; dijalankan di job `verify` dan self-test di job `package` sebagai pelengkap secret scanning GitHub (validity/non-provider patterns tetap butuh paket berbayar).
- **Uji UI ekspor laporan:** `tests/ui/Start-ReportExportSandbox.ps1` + `UiReportExportTest.ps1` + `RunReportExportTest.ps1` menguji Pengaturan -> Backup -> ekspor laporan terjadwal di Windows Sandbox 1.14.0 (26 pemeriksaan lulus; Excel + PDF valid terbentuk).
- **Uji UI backup + kunci + backup lama + restore:** `tests/ui/Start-BackupRestoreSandbox.ps1` + `UiBackupRestoreTest.ps1` + `RunBackupRestoreTest.ps1` menguji ekspor `backup.key` terverifikasi, deteksi + enkripsi backup lama plaintext, konfigurasi backup, salin otomatis ke folder tujuan dengan verifikasi hash, perubahan data, restore lewat dialog berkas, penutupan aplikasi, dan login ulang dengan data kembali di Windows Sandbox 1.14.0 (49 pemeriksaan lulus).
- **Uji UI wizard restore installer:** `tests/ui/Start-InstallerRestoreSandbox.ps1` + `UiInstallerRestoreTest.ps1` + `RunInstallerRestoreUiTest.ps1` menguji fresh install interaktif: pilih backup `.db` terenkripsi + `backup.key` lintas komputer, tolak kunci salah tanpa keluar halaman, konfirmasi restore, impor kunci, lalu verifikasi nama toko + produk dari backup setelah aplikasi dibuka (39 pemeriksaan lulus).
- **Uji UI LAN host + terminal:** `tests/ui/Start-LanSyncSandbox.ps1` + `UiLanSyncTest.ps1` + `RunLanSyncTest.ps1` menjalankan dua instance dengan data terpisah di Windows Sandbox: konfigurasi Host/Terminal + TLS, kode pasangan salah ditolak, pairing/pin, sinkron katalog dua arah (host ke terminal dan terminal ke host), rotasi sertifikat + penolakan pin lama + hapus pin, dan sinkronisasi otomatis (68 pemeriksaan lulus).
- **Pengerasan keamanan (audit):**
  - PIN Pemilik kini menjadi gerbang step-up untuk aksi tulis di halaman Promo & Member, Lokasi Stok/Outlet, Kedaluwarsa/Markdown, Data & Ekspor, dan Sinkronisasi (konfigurasi/rotasi/pin/konflik), stok masuk, serta pengaturan pembaruan (tombol **Simpan Pengaturan Pembaruan** baru; perubahan tidak lagi tersimpan otomatis tanpa PIN).
  - LAN: respons host menggemakan `RequestId` yang diverifikasi klien (menolak respons basi/replay), permintaan membawa `IssuedAtUtc` dan host menolak permintaan kedaluwarsa >5 menit, cache replay diperiksa setelah autentikasi, dan klien menutup socket saat timeout sehingga UI tidak macet saat server tidak membalas; panggilan async `LanCrypto` memakai `ConfigureAwait(false)` agar tidak deadlock pada synchronization context UI.
  - Kunci otomatis idle kini menutup dialog modal yang masih terbuka lalu mengunci sesi pada tick berikutnya (aktivitas dialog tetap dihitung).
  - Ekspor CSV/XLSX (`ReportExcelExporter`, `ExportSalesHistory`, CSV akuntansi/jurnal) menetralkan awalan formula (`= + - @ tab CR`) dari data impor/sinkronisasi melalui `SpreadsheetText.Safe`; angka negatif valid dipertahankan. Ditambah unit test regresi.
- **Otomasi rilis:** `tools/Release.ps1` mengotomatiskan preflight (termasuk `main` lokal sama dengan `origin/main`), bump, verifikasi lokal, build installer, QA Windows Sandbox (installer/upgrade, wizard restore, backup/restore + kunci, LAN host/terminal, ekspor laporan), PR + merge, tag, GitHub Release, unggah aset, dan verifikasi aset unduhan; mendukung `-DryRun`, `-SkipSandboxQa`, dan `-RequireSigned`.

## [1.14.0] - 28 Desember 2026

- **Ekspor laporan otomatis:** `ScheduledReportExportService` + `ReportExportScheduler` mengekspor laporan penjualan terjadwal (interval 15-10080 menit, periode 1-365 hari berakhir kemarin, folder lokal/USB/network) ke workbook Excel dan opsional PDF ringkasan A4, dengan retensi otomatis file `Laporan-YYYYMMDD-YYYYMMDD.xlsx/.pdf` (0 = simpan semua), status, audit, ekspor manual, dan pengujian. UI di **Pengaturan -> Backup**.
- **QA update dalam aplikasi:** `tests/ui/Start-AppUpdateSandbox.ps1` + `UiAppUpdateTest.ps1` memverifikasi update 1.12.0 -> 1.13.0 dari GitHub Releases di Windows Sandbox (32 pemeriksaan lulus: manifest/checksum, unduh, pasang senyap, buka ulang, login, data akun utuh).
- **CI QA installer:** `installer-qa.yml` kini berjalan di runner GitHub-hosted `windows-2025` sekali pakai dengan `tests/ui/RunInstallerQaHost.ps1` yang membuat dan menghapus user lokal standar sementara; dipicu otomatis pada tag `v*` dan manual.
- **Dokumentasi:** daftar periksa uji fisik/lapangan [UJI-LAPANGAN.md](docs/UJI-LAPANGAN.md), checklist penyiapan sertifikat code signing produksi, dan catatan batasan secret scanning GitHub.
- **QA rilis 1.14.0:** QA installer Windows Sandbox 79 pemeriksaan lulus (termasuk upgrade 1.13.0 -> 1.14.0); uji upgrade UI 1.13.0 -> 1.14.0 lulus mode Advanced (118), OpenApp (113), Clean (94).
- Tidak ada perubahan skema database (tetap skema 22).

## [1.13.0] - 28 Desember 2026

- **CI & keamanan rantai pasok:** ambang coverage ditegakkan (`tools/CheckCoverage.ps1`, minimal 50% baris / 38% cabang), simulasi listrik mati SQLite (`tests/PowerLossTest.ps1`) dijalankan di CI, ditambah CodeQL (security-extended), Dependency Review, provenance attestation + unggah artefak installer, serta workflow manual QA installer di VM sekali pakai (`installer-qa.yml`, runner self-hosted `heepos-installer-qa`).
- **Hardening LAN:** kode pasangan baru dibuat 12 karakter (sekitar 60 bit) dengan kode lama 4-7 karakter tetap didukung dan diberi peringatan; percobaan kode pasangan salah dan token salah dibatasi dengan backoff eksponensial (batas 5 percobaan, jeda 30 detik-15 menit); permintaan `RequestId` yang sama dan payload identik dikembalikan dari cache replay (tanpa efek samping ganda); rotasi sertifikat TLS host dan hapus pin fingerprint tersedia di halaman Sinkronisasi.
- **Laporan konsolidasi outlet:** `OutletReportService` menggabungkan laporan outlet pusat (database utama) dan outlet dengan database SQLCipher terpisah secara read-only, menampilkan total omzet/laba/biaya/kas shift terbuka, dan melaporkan database outlet yang hilang/rusak per baris tanpa membatalkan outlet lain.
- **Backup otomatis ke tujuan tambahan:** backup terjadwal/manual yang berhasil otomatis disalin ke semua folder USB/network share tujuan dengan verifikasi SHA-256; kegagalan satu tujuan (folder offline/tidak valid) tidak membatalkan backup lokal, status terakhir per tujuan disimpan dan ditampilkan di Pengaturan → Backup serta Data & Ekspor. Opsi salin otomatis dapat dinonaktifkan.
- **QA instalasi & upgrade:** skrip Windows Sandbox `tests/ui/Start-InstallerSandbox.ps1` menjalankan `tests/InstallerTest.ps1` sebagai user lokal standar untuk instalasi, restore v2..22, uninstall, dan upgrade; skrip `tests/ui/Start-UiSandbox.ps1` menjalankan uji upgrade UI 1.12.0 -> versi baru.
- Tidak ada perubahan skema database (tetap skema 22).

## [1.12.0] - 28 Desember 2026

- Kode sumber HeePOS dibuka untuk umum di bawah lisensi MIT, dilengkapi panduan kontribusi, kode etik, kebijakan keamanan, template issue/pull request, dan ringkasan bahasa Inggris di README.
- Dokumentasi pengembangan internal yang usang dan tangkapan layar lama dibersihkan; panduan pengguna serta seluruh pengujian otomatis dipertahankan.
- Modul sinkronisasi LAN dan halaman fitur lokal dipecah menjadi berkas yang lebih fokus, cakupan pengujian ditambah, dan tes otorisasi dibuat tidak bergantung pada urutan eksekusi.
- Pembaruan dependensi: `Microsoft.Data.Sqlite.Core` 10.0.16, `QRCoder` 1.10.0, `Microsoft.NET.Test.Sdk` 18.13.0, `xunit.runner.visualstudio` 4.0.2, serta GitHub Actions `actions/checkout` 7.0.1 dan `actions/setup-dotnet` 6.1.0. `PDFsharp` tetap 6.1.1 (MIT) karena versi 6.5+ beralih ke AGPL-3.0-only.
- Tidak ada perubahan skema database (tetap skema 22) dan tidak ada perubahan perilaku aplikasi.

## [1.11.1] - 23 Desember 2026

- Sidebar lebih ringkas: menu utama langsung terlihat, menu lain dikelompokkan dalam tiga grup dropdown (**Inventaris**, **Penjualan**, **Operasional**) dengan perilaku accordion yang otomatis terbuka saat halaman di dalamnya dipilih. Item menu dibuat satu baris, dan wheel-scroll kini bekerja di seluruh area sidebar (termasuk saat kursor berada di atas header/footer/grup).
- Mode **Kasir layar penuh tanpa sidebar** dan tanpa bingkai jendela; tombol **Menu** di header Kasir dapat membuka sidebar sementara untuk berpindah halaman, dan tampilan jendela normal dipulihkan otomatis saat keluar dari Kasir.
- Tampilan **layar pelanggan (monitor 2)** dirombak: header toko dengan jam dan tanggal real-time, daftar belanja responsif dengan scroll otomatis, ringkasan subtotal/diskon/pajak/pembulatan, jumlah item dan pcs, banner member, QRIS yang lebih rapi, serta tampilan kosong yang jelas. Kartu ringkasan menyesuaikan lebar layar 1280×720 maupun 1024×768.
- Tidak ada perubahan skema database (tetap skema 22).

## [1.11.0] - 23 Desember 2026

- Host multi-outlet satu PC: outlet tambahan dapat memiliki database SQLCipher terpisah (`outlets.db_path`, folder `outlets/<KODE>/pos.db`) berisi salinan master awal; host merutekan permintaan terminal berdasarkan `OutletCode` ke database outlet masing-masing (termasuk pairing/token per outlet), dan dasbor web mendukung `?outlet=<KODE>`. Terminal dapat mengatur kode outlet host di halaman Sinkronisasi.
- Sinkronisasi retur pemasok (`supplier_returns`) dan refund pemasok (`supplier_refund_receipts`) dari terminal → host secara idempoten, melengkapi faktur dan pembayaran pemasok.
- Antrean resolusi konflik manual: `sync_conflicts` menyimpan payload kiriman terminal; halaman Sinkronisasi dapat menerapkan paksa data terminal atau mempertahankan data host, lalu menandai konflik selesai.
- Skema database 22, tes xUnit/smoke baru, dokumentasi diperbarui.

## [1.10.0] - 23 Desember 2026

- Sinkronisasi faktur dan pembayaran utang pemasok dari terminal → host (outbox otomatis dari `SupplierFinanceRepository`, penerapan idempoten berdasarkan `sync_uuid`; pembayaran tercatat pada faktur host tanpa mengubah laci host).
- Log konflik sinkronisasi: ketika perubahan master terminal kalah karena versi host lebih baru, host mencatat entitas, perangkat, resolusi, dan detail ke tabel `sync_conflicts`; riwayatnya dapat dilihat di halaman Sinkronisasi.
- Format ekspor akuntansi tambahan: `jurnal_import_akuntansi.csv` berkode akun (Kas 1-1100, Bank, Piutang, Persediaan, Utang Pemasok, Penjualan, Diskon, Retur, HPP, Biaya) untuk diimpor ke software pembukuan lain.
- Skema database 21 (kolom `sync_uuid` faktur/pembayaran pemasok, tabel `sync_conflicts`), tes xUnit dan smoke baru, dokumentasi diperbarui.

## [1.9.0] - 23 Desember 2026

- Sinkronisasi master lanjutan dari terminal → host: member (profil & batas kasbon, LWW), voucher (metadata/kuota; `used_count` host tetap otoritatif), gift card (saldo/status, dengan pembuatan kartu placeholder saat penjualan offline memakai kartu baru), dan purchase order/pembelian (pemasok, item, status, penerimaan bertahap menambah stok/biaya rata-rata host secara idempoten). Pembayaran kasbon pada penjualan sinkronisasi kini mencatat utang member di host.
- TLS bersertifikat self-signed (certificate store CurrentUser, dipin terminal pada pairing pertama) opsional untuk LAN (`sync.tls`) dan HTTPS opsional untuk dasbor web (`dashboard.tls`), dengan fingerprint sertifikat host tampil di halaman Sinkronisasi.
- Multi-outlet sesungguhnya: tabel outlet, outlet aktif, atribusi penjualan/shift kas/biaya/pembelian per outlet, sinkronisasi daftar outlet di katalog LAN, serta laporan konsolidasi per outlet.
- Ekspor jurnal umum CSV (debit = kredit) untuk penjualan, retur, biaya, faktur pemasok, dan pembayaran pemasok.
- Skema database 20, tes xUnit dan smoke baru, serta dokumentasi diperbarui.

## [1.8.0] - 22 Desember 2026

- Sinkronisasi lanjutan: shift kas (buka/tutup/serah terima, mutasi, hitung pecahan) dari terminal kini dikirim ke host dan muncul di laporan kas; penjualan terminal terhubung ke shift asalnya. Perubahan master produk (nama/harga/atribut) dan transfer stok dari terminal ikut disinkronkan; konflik produk diselesaikan last-write-wins dengan host tetap otoritatif untuk stok. Shift lokal host tidak terblokir oleh shift terminal terbuka.
- Paket sinkronisasi delta berdasarkan `updated_at` untuk produk/member/pemasok/voucher/gift card, serta indikator status sinkronisasi di sidebar.
- Promo otomatis bundle / buy X get Y di halaman Promo & Member dan checkout Kasir (promo dihitung sebelum voucher/pajak, tervalidasi di repository).
- Dasbor web pemilik read-only di host LAN (port bawaan 47778, dilindungi kode pasangan) untuk ringkasan penjualan hari ini, stok menipis, shift terbuka, dan transaksi terbaru dari ponsel di jaringan yang sama.
- Stok multi-lokasi: jenis lokasi outlet/gudang, laporan nilai stok dan rekonsiliasi selisih per lokasi/gudang.
- Impor katalog Excel multi-sheet (Produk + Satuan sekaligus), ekspor riwayat penjualan Excel (sheet Penjualan, Item, Pembayaran).
- Skema database 19, tes xUnit dan smoke baru untuk seluruh alur di atas.

## [1.7.0] - 22 Desember 2026

- Sinkronisasi lokal/LAN (local-first): fondasi `sync_uuid`, device ID, change log, tombstone, outbox penjualan, dan inbox idempoten; mode Host LAN (TCP + AES-256-GCM dengan kode pasangan) dan mode Terminal yang tetap menjual saat offline lalu mengirim penjualan serta menarik katalog produk/member/voucher/gift card saat terhubung (sinkron otomatis tiap 3 detik).
- Promo & member: voucher kode (nominal/persen, minimal belanja, batas diskon, kuota, khusus member), gift card prabayar (top up, penyesuaian, saldo, refund saat void/retur), dan tier member otomatis (diskon serta pengali poin).
- Multi-lokasi dan pemasok: lokasi/gudang stok, transfer stok atomik antar lokasi, pemetaan produk ke pemasok dengan SKU/lead time/pemasok utama, harga beli terakhir otomatis dari penerimaan PO, dan perbandingan harga.
- Kedaluwarsa: peringatan batch 60 hari dan markdown otomatis berbasis aturan H- (dibuat sebagai aturan harga sementara per batch, diterapkan saat startup dan manual).
- Kas: hitung uang fisik per pecahan, tutup kas buta, serah terima shift antar operator, dan laporan selisih kas per operator.
- Struk digital tanpa server: simpan PDF lokal lalu siapkan tautan WhatsApp (`wa.me`) atau email (`mailto`) berisi ringkasan struk dan lokasi PDF; pengiriman tetap dilakukan pengguna di aplikasi masing-masing.
- Data lokal: backup terenkripsi ke beberapa folder USB/network share dengan verifikasi SHA-256, paket sinkronisasi master data `.heeposync` terenkripsi, impor Excel member/pemasok/satuan produk, dan ekspor CSV akuntansi (penjualan, pembayaran, pembelian, biaya, kas).
- Skema database 18 (migrasi otomatis dengan backup pra-migrasi), halaman baru Promo & Member, Lokasi Stok, Kedaluwarsa, Data & Ekspor, dan Sinkronisasi, serta pengujian xUnit/smoke untuk seluruh alur baru.

## [1.6.3] - 22 Desember 2026

- Pembaruan otomatis: sumber update **GitHub Releases** ditambahkan di Pengaturan → Tentang. Aplikasi memeriksa `releases/latest/download/update.json` dan `update.json.sig` dari repositori publik (bawaan `herayafpm/heepos`), memverifikasi tanda tangan RSA-PSS dengan public key tertanam, lalu mengunduh installer ke folder sementara dengan progress dan pembatalan sebelum verifikasi SHA256 dan pemasangan. Mode folder lokal/USB/network share tetap didukung; instalasi lama yang sudah memakai folder tetap memakai folder, instalasi baru default ke GitHub.
- Pengujian: 9 tes xUnit sumber GitHub dengan handler HTTP stub (manifest bertanda tangan, unduh & verifikasi SHA256, kunci salah, error HTTP/404, batas ukuran, checksum salah, pembatalan, repositori dari pengaturan) dan 3 pemeriksaan smoke persistensi pengaturan; pengujian terhadap rilis publik GitHub nyata menunggu repositori dijadikan publik.
- Dokumentasi: panduan pembaruan menjelaskan sumber GitHub Releases dan upgrade manual 1.6.0; README dan panduan pengembang diperbarui.

## [1.6.2] - 22 Desember 2026

- Perawatan: rilis 1.6.2 menyediakan paket installer dengan `update.json`/`update.json.sig` bertanda tangan sebagai target pembaruan otomatis dari 1.6.1, serta menambahkan informasi upgrade manual 1.6.0 ke versi baru di README. Tidak ada perubahan skema database atau data.
- Pengujian: jalur UI **Pengaturan → Tentang → Periksa Pembaruan → Pasang Pembaruan** dari 1.6.1 ke 1.6.2 di Windows Sandbox lulus 21/21 pemeriksaan, termasuk installer senyap, restart aplikasi 1.6.2, dan keutuhan data/pengaturan.

## [1.6.1] - 22 Desember 2026

- Pembaruan otomatis: pasangan kunci RSA-PSS baru (3072-bit) dibuat untuk menandatangani manifest `update.json`; public key baru tertanam di `src/HeePOS/Resources/update-public.pem` dan private key disimpan lokal di `tools/UpdateKey/update-key.private.pem` (tidak di-commit). Build dengan kunci tersebut menghasilkan `update.json`/`update.json.sig` dan verifikasi rilis default mewajibkan manifest bertanda tangan.
- Upgrade dari 1.6.0 ke 1.6.1 dilakukan manual sekali dengan installer karena 1.6.0 memakai public key lama; setelah 1.6.1, pembaruan otomatis bertanda tangan ke versi berikutnya dapat diverifikasi dengan kunci baru.

## [1.6.0] - 22 Desember 2026

- Keamanan: izin `backup.key` kini diperketat secara deterministik (ACL hanya pengguna Windows aktif, pewarisan serta ACE eksplisit lain termasuk `SYSTEM` dan `Administrators` dihapus) saat kunci dibuat, dan diperiksa ulang saat aplikasi dibuka sehingga instalasi lama juga terlindungi.
- Keamanan: kunci otomatis sesi operator kini tersedia sebagai opsi di **Pengaturan → Keamanan** (bawaan nonaktif, batas 0–480 menit). Aktivitas di dialog ikut dihitung dan keranjang tersimpan tidak dihapus saat sesi terkunci.
- Keamanan: backup baru memakai kontainer bertahap `HEEPOS-BACKUP-2` (blok 1 MiB, AES-256-GCM per blok dengan nonce turunan dan AAD yang mengikat header, indeks, panjang, serta penanda blok akhir). Backup besar diproses dengan memori tetap; blok yang tertukar, terpotong, atau diikuti data berlebih ditolak. Backup `HEEPOS-BACKUP-1` dan backup plaintext lama tetap dapat dipulihkan.
- Keamanan/audit: `OperatorSession` dirapikan; keluar sesi (`operator.logout`) dan kunci otomatis karena idle (`operator.idle.lock`) kini tercatat di audit dengan label Indonesia, dan kegagalan menulis audit tidak membuat sesi tetap terbuka. Mode tanpa akun operator (fail-open) dibatasi hanya untuk instalasi yang belum memiliki akun.
- Installer: halaman **Pulihkan Data** kini memvalidasi backup dan meminta konfirmasi setelah pengguna memilih kunci di halaman **Backup Key**, sehingga backup terenkripsi dari komputer lain dapat dipulihkan lewat wizard interaktif (sebelumnya validasi dijalankan sebelum halaman kunci dan gagal dengan "Kunci backup tidak ditemukan").
- Perawatan: versi rilis kini bersumber tunggal dari `Directory.Build.props` (`HeePosVersion`). `AppInfo.Version` dihasilkan saat build dan skrip rilis membaca sumber yang sama, sehingga versi proyek, installer, AppInfo, dan helper restore tidak lagi ditulis manual di banyak tempat.
- Perawatan: `tools/BumpRelease.ps1` menaikkan versi secara transaksional pada semua berkas yang diperiksa CI (termasuk promosi `## Belum dirilis` di `CHANGELOG.md`), lalu menjalankan `tools/CheckVersionConsistency.ps1`; kegagalan pemeriksaan mengembalikan seluruh perubahan.
- Pemeriksaan `tools/CheckVersionConsistency.ps1` dan uji mandiri `tests/VersioningSelfTest.ps1` dijalankan di CI. Job `package` CI kini juga memeriksa sintaks semua skrip PowerShell, memasang Inno Setup 6.7.4 terverifikasi SHA256, membangun installer tanpa kunci privat, memverifikasi paket memakai `tools/VerifyRelease.ps1 -AllowUnsignedManifest` (mode default tetap mewajibkan manifest bertanda tangan), lalu menjalankan uji negatif `tests/PackagingVerificationSelfTest.ps1`.
- Performa: katalog produk berhalaman dan pemuatan seluruh produk kini memakai indeks urutan nama (`ix_products_catalog`, `ix_products_active_catalog` pada skema 17); jalur query produk aktif, termasuk nonaktif, dan berkata kunci dipisah agar urutan tidak memindai seluruh tabel. Pada uji beban 10.000 produk/50.000 transaksi, halaman katalog tengah turun dari 29 ms menjadi 7 ms dan muat semua produk dari 148 ms menjadi 94 ms.
- Pembatalan: `ProductRepository.GetAll`/`Search` dan `TextReportExcel.Write` menerima `CancellationToken`. Ekspor Excel dari jendela laporan teks kini berjalan di latar dengan progres dan tombol Batalkan, menulis ke berkas sementara, dan baru mengganti berkas tujuan setelah selesai sehingga pembatalan tidak merusak laporan lama.
- Katalog: pemuatan halaman produk di `ProductsViewModel` kini berjalan di latar dengan `CancellationToken`; perubahan pencarian/paginasi membatalkan permintaan lama, hasil basi tidak menimpa halaman, tombol halaman dinonaktifkan selama memuat, dan refresh sesudah menyimpan produk menunggu pemuatan selesai.
- Pengujian: `tests/PackagingVerificationSelfTest.ps1` menyalin installer ke folder sementara lalu memastikan mode default menolak paket tanpa manifest serta manifest saja, signature saja, atau signature tidak valid tetap ditolak meski memakai `-AllowUnsignedManifest`; folder `installer/output` tidak diubah.
- Dokumentasi: riwayat rencana lama dipindahkan ke `docs/PLAN-ARCHIVE.md`, status `plan.md` diperbarui untuk rilis 1.6.0/skema 17, dan urutan `CHANGELOG.md` dirapikan.

Catatan rilis: installer 1.6.0 diterbitkan tanpa tanda tangan Authenticode (`NotSigned`) dan tanpa `update.json`/`update.json.sig` karena sertifikat produksi dan kunci privat update tidak tersedia; peringatan SmartScreen/Smart App Control dijelaskan di panduan, dan upgrade 1.5.4 -> 1.6.0 dilakukan manual dengan installer.

Skema database naik menjadi 17; migrasi hanya menambah indeks katalog produk dan tidak mengubah data lama.

## [1.5.4] - 22 Desember 2026

- Installer: halaman **Siap Memperbarui** kini menjelaskan pilihan mode pembaruan — data toko tetap tersimpan (bawaan), data lama dipindahkan ke folder `HeePOS-cadangan-*` (Data Bersih), atau data lama dicadangkan lalu diganti dari file backup (Pulihkan Data).

Skema database tetap 16; tidak ada migrasi data.

## [1.5.3] - 21 Desember 2026

- Perbaikan internal: berkas tampilan dan data yang besar dipecah menjadi beberapa bagian agar lebih mudah dirawat. Tidak ada perubahan fitur maupun perilaku aplikasi.

Skema database tetap 16; tidak ada migrasi data.

## [1.5.2] - 20 Desember 2026

- Perbaikan: kolom nominal kini benar saat diketik angka demi angka (`1000000` menjadi `1.000.000`, sebelumnya `1.000000`). Berlaku untuk semua kolom nominal.
- **Pilih produk lebih cepat**: di Label Harga, Grosir & Promo, dan Purchase Order, kotak cari dan daftar produk menjadi satu. Ketik nama atau barcode, lalu pilih dari daftar atau tekan Enter. Di Purchase Order, barang pertama tidak lagi terpilih otomatis.
- **Keranjang kasir tidak hilang** saat komputer mati mendadak atau aplikasi tertutup: isinya tersimpan otomatis dan muncul lagi setelah masuk.
- Tombol **Kosongkan** menjadi **Kosongkan Semua** dan meminta konfirmasi.

Skema database naik menjadi 16 (tabel keranjang berjalan); data lama tidak diubah.

## [1.5.1] - 20 Desember 2026

- Perbaikan: kolom **Nominal**, **Referensi transfer**, dan **Keterangan** pada Catat Biaya, serta **Username** dan **Kata sandi** pada persetujuan pemilik / admin, kini menampilkan teks bantuan saat kosong.

Skema database tetap 15; tidak ada migrasi data.

## [1.5.0] - 20 Desember 2026

- **Installer: mode pembaruan**: bila HeePOS sudah terpasang, installer menampilkan versi lama → baru beserta catatan perubahan, tanpa mengulang halaman pemasangan baru. Pemulihan cadangan dan data bersih ada di pilihan **Lanjutan**.
- Riwayat perubahan di Pengaturan → Tentang tampil rapi (judul, daftar, tebal), bukan teks Markdown mentah.
- **Peran Admin**: mengurus barang, stok, pembelian, member, laporan, persetujuan kasir, dan akun Kasir. Pemilik kini hanya satu akun; bila sebelumnya ada beberapa pemilik, yang aktif paling awal tetap Pemilik dan sisanya menjadi Admin.
- Menu samping dirapikan: **Label Harga** dan **Grosir & Promo** menjadi halaman di menu atas, dan **Kelola Akun** pindah ke Pengaturan → Keamanan. Kiri bawah tinggal Ganti Operator dan Backup Sekarang.

Skema database naik dari 13 ke 15 (migrasi otomatis saat aplikasi dibuka).

- **Tombol produk cepat**: tandai produk sebagai favorit untuk tombol sekali klik di Kasir.
- **Pembulatan tunai**: pilihan membulatkan total tunai ke bawah ke kelipatan Rp100 atau Rp500; di laporan ikut dihitung sebagai diskon.
- **Jasa / tanpa stok**: produk seperti fotokopi, ongkir, atau pulsa manual dijual tanpa mengurangi stok.
- **Layar pelanggan**: monitor kedua menampilkan belanjaan, total, dan QRIS.
- **Cek harga (F3)**: lihat harga dan stok tanpa memasukkan barang ke keranjang.
- **Shortcut bisa diatur**: tombol kasir (scan, cek harga, daftar belanja, diskon, bayar, hapus barang) dapat diganti di Pengaturan → Shortcut.
- **Terima Barang (Scan)**: di halaman Stok, scan barcode pack/dus dan stok bertambah sesuai isinya, banyak barang sekali simpan.
- **Laporan baru**: Produk Terlaris, Per Kategori, Per Jam, dan Per Hari.
- **Halaman masuk satu layar penuh**: masuk, ganti operator, dan pembuatan akun Pemilik pertama tidak lagi berupa popup; jendela kasir baru tampil setelah masuk.
- **Konfirmasi tutup aplikasi**: aplikasi bertanya sebelum ditutup, dengan peringatan bila keranjang masih berisi.
- Perbaikan: menutup Kelola Akun tidak lagi mengeluarkan sesi; login ulang hanya bila akun yang dipakai dinonaktifkan atau perannya diubah.
- Perbaikan: tombol kotak konfirmasi kini **Ya / Tidak / Batal**, tidak lagi "Yes / No" mengikuti bahasa Windows.
- Semua kolom nominal menampilkan titik pemisah ribuan saat diketik.
- Perbaikan: tombol berbeda ukuran kini sejajar di tengah.
- **Installer: mulai dengan data bersih**: pilihan untuk memulai dari toko kosong, misalnya bila akun Pemilik terlupa. Data lama dipindahkan ke folder cadangan, tidak dihapus.
- **Pilihan bisa dikosongkan**: tombol **×** pada kategori, pemasok, printer laci, dan pencarian produk mengembalikan pilihan ke keadaan kosong.
- Perbaikan: teks bantuan isian Kategori tidak lagi tampil dobel, dan memilih pemasok di Stok Masuk mencatat namanya dengan benar.

## [1.4.0] - 20 Desember 2026

Kandidat uji, skema tetap 13 (tidak ada migrasi). Perubahan tampilan dan alur: detail dan pembayaran dibuka di popup, teks panjang turun baris.

- **Detail di jendela terpisah**: halaman Riwayat, Stok, Pembelian (PO), dan Member kini hanya menampilkan daftar. Pilih baris lalu **Lihat Detail**, **Kelola Stok**, **Lihat Detail PO**, atau **Kelola Member** (bisa juga klik dua kali atau Enter).
- Teks panjang di tabel kini turun baris, tidak terpotong; judul kolom tidak patah di tengah kata.
- Nama toko, keterangan menu, dan tombol di menu samping tidak lagi terpotong.
- Halaman produk di Stok tidak kembali ke halaman 1 setelah stok masuk, koreksi, atau catat kerugian.
- **Pembayaran di popup**: halaman Kasir kini menampilkan keranjang dan ringkasan saja. **BAYAR (F9)** membuka popup metode pembayaran; **F9** sekali lagi menyelesaikan transaksi. Enter tidak mengonfirmasi, supaya pindaian barcode yang nyasar tidak mencatat pembayaran.
- Kotak pesan (informasi, konfirmasi, error) kini muncul di tengah jendela aplikasi, bukan di tengah layar.

## [1.3.0] - 19 Desember 2026

Kandidat uji skema 13 (migrasi dari 12: kasbon pelanggan). Menambah kasbon pelanggan, laci kas otomatis, wizard ekspor kunci backup, pengingat salinan USB, harga per kg untuk barcode timbangan mode Berat, dan perbaikan checkout mode Harga serta keamanan token bantuan.

- **Kasbon pelanggan** (skema 13): pemilik mengatur batas kasbon per member (menu Member → Batas Kasbon); kasir dapat memilih pembayaran **Kasbon** untuk member yang memiliki batas, juga sebagai salah satu baris **bayar terpisah** (satu baris kasbon, kembalian tetap hanya dari tunai; ditolak bila melebihi sisa batas). Pembayaran utang (Tunai/Transfer) lewat **Terima Kasbon**; tunai masuk laci shift terbuka. Setelah menerima pembayaran kasbon, bukti pembayaran dapat dicetak. Struk transaksi kasbon mencantumkan "Sisa utang kasbon" (juga saat dicetak ulang dari Riwayat, dihitung dari buku kasbon). Void membalik porsi kasbon; retur dikembalikan dulu ke tunai, sisanya menurunkan utang. Riwayat kasbon per member, Koreksi Kasbon (pemilik, diaudit), laporan **Piutang Kasbon**.
- Perbaikan: barcode timbangan mode Harga kini dapat dibayar (harga barcode divalidasi terhadap PLU); barang timbangan tidak dapat disimpan di keranjang tersimpan atau diganti satuannya.
- Mode Berat dapat memakai harga jual per kg (Pengaturan → Toko); editor produk menampilkan peringatan pembulatan harga beli per gram.
- Keamanan: kunci publik token bantuan kini tertanam di aplikasi; override lewat variabel lingkungan/file dihapus.
- Wizard ekspor `backup.key` (pengingat saat masuk, salinan diverifikasi) dan pengingat menyalin backup ke USB.
- Laci kas otomatis lewat printer struk (ESC/POS) dan tombol Buka Laci manual yang diaudit.
- Impor Excel: satuan dasar produk lama tidak diubah dari file dan PLU yang sudah dipakai produk lain dilewati per baris; sebelumnya keduanya menggagalkan seluruh impor dengan pesan database.
- Installer tersedia dalam Bahasa Indonesia dan English (otomatis mengikuti bahasa Windows; `/LANG=id|en` untuk instalasi senyap).
- Label timbangan mode Harga pada produk berstok gram kini mengurangi stok sebesar gram yang setara dengan harga label (sebelumnya hanya 1 satuan); harga/berat divalidasi ulang saat checkout.
- Tampilan: tombol menu samping dan baris tombol laporan/stok/paginasi kini berjarak; kolom isian memakai padding lebih lega, placeholder sejajar dengan teks ketikan, redup saat fokus, serta efek hover/fokus; placeholder PIN diseragamkan.
- Formulir yang dibuat lewat kode (pemasok, kas, akun, aturan harga, satuan, penerimaan PO, kerugian stok, dll.) kini memiliki placeholder dan label bergaya; tombol konfirmasi dialog memakai gaya utama.
- Beranda (khusus pemilik): penjualan dan laba kotor hari ini dengan perbandingan kemarin, grafik 7 hari, jumlah stok menipis/habis, batch kedaluwarsa/segera kedaluwarsa (≤ 30 hari), utang pemasok dan yang lewat tempo, kas shift terbuka, serta daftar produk/batch yang perlu ditindaklanjuti.
- Laporan baru **Laba per Produk**: pendapatan, modal, laba dan persen margin per produk dalam periode (bersih dari retur, void dikecualikan), urut laba terbesar.
- Jendela laporan operasional (Pembelian, Member, Stok, Transfer, Stok Lambat, Laba per Produk, Piutang Kasbon) kini punya tombol **Simpan Excel**.
- Tombol **Ingatkan via WA** (Member) membuka WhatsApp dengan pesan pengingat utang kasbon yang sudah terisi; nomor 08xx dinormalisasi ke 62xx, pengiriman tetap manual oleh pengguna.
- Beranda memberi peringatan "Kasbon lama" untuk member berutang tanpa aktivitas lebih dari 30 hari (maks. 5 teratas).
- Beranda juga menampilkan total piutang kasbon dan jumlah member berutang.
- Laporan baru **Stok Lambat / Mati** (Laporan): produk aktif berstok yang tidak terjual dalam periode terpilih, diurut dari modal tertahan terbesar, dengan tanggal penjualan terakhir.
- Log aplikasi kini mencatat pembukaan laci kas, ekspor kunci backup, dan salinan backup eksternal (berhasil/gagal).
- Tes unit baru: 258 tes xUnit (lulus di Windows) dan 578 pemeriksaan smoke; mencakup retur, poin, nomor dokumen, stok, pembaruan, Excel, PO, pemasok, kas, member, biaya, kerugian, belanja ulang, opname, dan pengaturan.

## [1.2.8] - 11 November 2026

Kandidat uji skema 12. Database utama kini dienkripsi SQLCipher dengan kunci `backup.key`; backup tetap memakai lapisan AES-256-GCM. Menambahkan barcode timbangan EAN-13 dan ekspor PDF langsung.

- Database utama dienkripsi SQLCipher 4 (AES-256). Database plaintext lama dimigrasikan otomatis dengan backup `pos-sebelum-enkripsi-*.db`; restore lintas komputer melakukan rekey ke kunci lokal. Tanpa `backup.key`, database tidak dapat dibuka.
- Skema 12 menambah PLU timbangan unik per produk. Barcode EAN-13 prefix + PLU + 5 digit nilai + check digit dapat berisi harga atau berat gram; mode, prefix, dan aktif/nonaktif diatur di Pengaturan → Toko.
- Ekspor PDF langsung untuk laporan penjualan, dokumen laporan, PO, opname, X/Z kas, dan struk tanpa dialog printer Windows, memakai PDFsharp 6.1.1. Laporan teks kini memakai PDF teks yang dapat dipilih/dicari; struk tetap PDF gambar.
- Impor Excel menerima kolom `PLU` untuk barcode timbangan; PLU ganda dalam file dilewati dengan pesan.
- Digit nilai barcode timbangan dapat diatur 4–6 di Pengaturan → Toko.
- Izin `backup.key` diperketat saat dibuat/disalin: pewarisan ACL dimatikan dan hanya pengguna aktif yang diberi akses baca/tulis.
- Aksi **Ekspor Plaintext (rollback)** menghasilkan database skema 11 tanpa enkripsi untuk kembali ke HeePOS 1.2.7; file harus dijaga dan dihapus setelah dipakai.
- Backup lama otomatis dienkripsi saat backup berikutnya (dapat dimatikan di Pengaturan → Backup); backup yang tidak valid tidak diubah.
- Uji VM Windows 10 Pro 19045 bersih: install 1.2.7, upgrade 1.2.8, enkripsi SQLCipher, snapshot pra-migrasi, `backup.key`, dan uninstall lulus; install/uninstall per-user non-elevated di host juga lulus tanpa UAC.
- Uji `PosRestoreTool.exe` self-contained: validasi kunci benar/salah/hilang, restore ke target kosong, rekey ke kunci lokal target, restore di atas database lama dengan cadangan `sebelum-restore-*`, dan integrasi installer `/RESTOREFILE`/`/RESTOREKEY` lulus.
- 67 unit test xUnit (coverage line 24,42% / branch 16,56%), 578 smoke, dan 102 matriks restore skema 2–12 lulus; build Release 0 warning/error.
- Paket installer 1.2.8 dibangun dan diverifikasi; Authenticode mengikuti konfigurasi sertifikat.

## [1.2.7] - 11 November 2026

Kandidat uji skema 11. Perubahan keamanan: validasi otorisasi repository, verifikasi total penjualan, instance tunggal, enkripsi backup, dan pipeline code signing. Belum dinyatakan siap produksi; uji perangkat/VM bersih dan sertifikat signing produksi tetap diperlukan.

- Backup terenkripsi kini dapat dipulihkan dengan file `backup.key` dari komputer asal melalui aplikasi, halaman restore installer, atau argumen kelima `PosRestoreTool` (`validate`/`restore`). Jika folder data belum memiliki kunci, kunci yang dipilih disimpan untuk pemulihan berikutnya.
- Pengaturan → Backup menyediakan **Ekspor Kunci Backup** dan restore meminta kunci bila backup terenkripsi berasal dari PC lain.
- Pipeline signing memakai `signtool.exe` bila tersedia dan fallback `Set-AuthenticodeSignature`; status kepercayaan sertifikat dilaporkan tanpa menggagalkan build.
- Backup pra-migrasi `pos-sebelum-update-*.db` kini dienkripsi. Tersedia aksi **Enkripsi Backup Lama** untuk mengenkripsi backup plaintext lama dan backup pra-migrasi; setiap file divalidasi sebelum/sesudah penggantian dan file tidak valid tidak diubah.
- Guard pemilik ditambahkan pada pembacaan laporan penjualan, laporan operasional, riwayat harga, dan keuangan pemasok, sehingga kasir tidak dapat memanggil data tersebut langsung dari repository.
- Tab Backup menampilkan peringatan bila masih ada backup lama yang belum terenkripsi; unit test mencakup kas, retur, opname, PIN, key backup, restore CLI, dan otorisasi baca/tulis.
- Named mutex satu instance kini diturunkan dari folder data, sehingga instance QA/dev dengan `HEEPOS_DATA` berbeda tidak saling memblokir.
- Repository kini menjadi batas otorisasi: perubahan produk, stok, kategori, pemasok, PO, opname, member, keuangan pemasok, kas masuk/keluar, dan pengaturan yang diaudit memvalidasi sesi pemilik aktif di dalam transaksi database. Kasir atau sesi yang tidak berlaku ditolak sebelum data berubah.
- Total penjualan diverifikasi ulang di repository dari rincian barang, diskon, member, dan pajak; subtotal/total/pajak yang tidak konsisten ditolak.
- Aplikasi memakai named mutex satu instance per sesi Windows; instance kedua menampilkan pesan dan berhenti.
- Snapshot backup baru dienkripsi AES-256-GCM dengan kunci lokal `backup.key`; backup `.db` lama tetap dapat dipulihkan. Restore aplikasi dan mesin restore installer mendukung kontainer terenkripsi.
- Pipeline code signing Authenticode untuk aplikasi, mesin restore, dan installer melalui `tools/SignArtifact.ps1`; signing dilewati dengan peringatan bila sertifikat belum dikonfigurasi.
- Tes dipecah: unit test xUnit + coverage coverlet di `tests/HeePOS.Tests`, dijalankan CI bersama smoke suite.
- Penjualan yang memuat pembayaran tunai kini wajib memiliki shift kas terbuka. Repository memakai shift yang sedang terbuka, menolak transaksi tunai tanpa shift tanpa mengubah stok/batch, dan mencatat kas bersih ke drawer. QRIS/transfer tetap dapat dibayar tanpa shift. Pesan kegagalan tampil pada dialog transaksi.
- Error pada aksi dialog dan pesan kegagalan UI kini dicatat ke `AppLog`, sehingga kegagalan di layar fitur baru dapat didiagnosis dari log aplikasi.
- Instalasi tanpa akun operator meminta pembuatan akun Pemilik saat pertama dibuka; halaman dan tindakan pemilik tidak lagi berjalan tanpa batas pada instalasi baru. Biaya PBKDF2 PIN disamakan dengan akun operator (210.000 iterasi); hash PIN lama tetap diverifikasi memakai iterasi tersimpan.
- Navigasi menyembunyikan halaman yang tidak boleh diakses kasir dan menampilkan pesan bila pilihan ditolak. Label operator memakai pemisah yang benar.
- Folder sumber dan pemeriksaan pembaruan otomatis langsung disimpan saat diubah, tidak hanya saat "Periksa Pembaruan".
- Laporan biaya operasional dan penjualan per kasir dimuat di worker dengan dukungan pembatalan. Dialog purchase order memakai pencarian produk via SQL; opname memuat 250 baris awal dan mencari produk lain lewat SQL; daftar keranjang tersimpan dibatasi 100.
- Saran belanja melewati baris yang sudah tidak memenuhi kriteria stok minimum, bukan menggagalkan seluruh daftar. Validasi snapshot saat membuat draf PO tetap ketat.
- Kegagalan pada dialog editor produk/stok, PO/penerimaan, kategori, member, pemasok, dan PIN/authenticator kini dicatat ke `AppLog`.
- Aksi sidebar Ganti Operator, Kelola Akun, Label Harga, dan Harga Grosir memakai command; label operator mengikuti sesi.
- Log aplikasi mencatat event terstruktur penjualan, retur, void, biaya, kerugian stok, penerimaan PO, pembayaran/retur/refund pemasok, dan draf saran belanja. Kegagalan audit keamanan/backup juga dicatat tanpa menggagalkan operasi.
- Smoke suite mendapat 91 pemeriksaan tambahan: perilaku skema 8–11 (keranjang, satuan, harga, utang/retur/refund pemasok, biaya, kerugian stok, saran belanja, akun operator), persistensi pengaturan pembaruan, batas daftar keranjang, opname bertahap, navigasi per peran, pencarian PO via SQL, command sidebar, serta structured log. Total 578 pemeriksaan lulus.

## [1.2.6] - 10 November 2026

Kandidat paket dengan source skema 11 (sebelumnya installer 1.2.5 masih skema 7). Belum dinyatakan siap produksi; uji perangkat/VM tetap diperlukan.

- Riwayat dan pembatalan biaya operasional sekali dengan alasan, konfirmasi serta referensi transfer. Tunai dikembalikan ke shift aktif; catatan biaya dan penutupan shift lama tetap utuh. Pembalik laporan diakui pada tanggal pembatalan.
- Pencatatan barang rusak/hilang/kedaluwarsa per batch, jumlah satuan dasar dan snapshot nilai harga beli rata-rata. Pengurangan stok/batch, pergerakan, dokumen kerugian dan audit atomik; riwayat berhalaman serta laporan periode/cetak/PDF.
- Laporan biaya menampilkan biaya bersih, kerugian stok tercatat dan hasil setelah keduanya.
- Saran belanja produk stok minimum dengan target yang dapat diatur, sisa PO termasuk draf dalam satuan dasar, pilihan qty/pemasok dan pembuatan draf PO. Data diperiksa ulang di transaksi penyimpanan untuk menolak snapshot lama.
- Migrasi skema 11 disertakan pada aplikasi dan helper restore. Uji otomatis/runtime/migrasi/perangkat ditunda sesuai arahan pengguna; installer 1.2.5/skema 7 belum dibuat ulang. Panduan: docs/OPERATIONS-FEATURES.md.

## [Tidak dirilis] - skema 8 (dasar rilis 1.2.6)

- Simpan/lanjutkan keranjang bernama dengan barang, satuan, diskon dan member; persisten setelah restart, validasi revisi dan penghapusan atomik saat checkout.
- Satuan tambahan per produk dengan konversi stok dasar, barcode dan harga jual sendiri; pemilihan di kasir/PO, snapshot satuan, serta pengembalian stok/batch yang sesuai pada retur/void.
- Penerimaan PO membuat tagihan dari barang yang datang; nomor faktur, jatuh tempo, saldo awal, pembayaran/cicilan tunai atau transfer, rincian dan ringkasan semua utang dengan cetak/PDF.
- Retur pemasok dari batch penerimaan asal, termasuk eceran dari pembelian dus; potong utang dan refund kelebihan dengan pencatatan kas serta audit atomik.
- Source pengembangan skema 8; installer 1.2.5/skema 7 belum dibangun ulang. Uji otomatis/interaksi/perangkat ditunda sesuai arahan pengguna. Panduan: docs/TRADING-FEATURES.md.

## [1.2.5] - 10 November 2026

Kandidat uji skema 7. Toolbar laporan disusun terpisah, header tidak bertumpuk, dan workspace layar kecil dapat digulir tanpa mengecilkan teks.

- Skema 7 menambah ledger poin member dengan saldo awal migrasi. Perolehan, penukaran dan pembalikan retur/void menyimpan saldo dan referensi invoice secara atomik. Riwayat dapat dilihat per 100 catatan, termasuk member nonaktif.
- Aturan poin member dapat diubah pemilik: nominal belanja per poin dan nilai rupiah per poin. Kasir memakai aturan untuk transaksi baru dan menolak commit jika aturan berubah selama transaksi. Retur tetap membalik poin asli. Editor profil tidak lagi menimpa saldo poin/belanja dari objek lama.
- Rekening tujuan wajib dipilih pada transfer tunggal/campuran. Detail rekening disalin ke pembayaran dan struk sehingga perubahan daftar rekening tidak mengubah transaksi lama.
- Tambah laporan pembelian berdasarkan tanggal PO, posisi member beserta mutasi poin periode, stok/nilai persediaan saat ini dan transfer bruto dengan ringkasan per rekening. Pratinjau teks serta cetak/PDF memakai snapshot yang sama; pemuatan berjalan di worker dan dapat dibatalkan.
- Database skema 7 tidak dapat dibuka binary skema 6. Backup pra-migrasi dibuat otomatis. Installer 1.2.4/skema 6 tetap paket sebelumnya.

- Halaman Kas menyediakan Cetak X untuk snapshot kas berjalan dan Cetak Z untuk shift tertutup yang dipilih dari riwayat (maksimal 100 shift dalam 30 hari terakhir).
- Laporan memuat kas awal, ringkasan per jenis gerakan, rincian gerakan, serta kas seharusnya. Z menampilkan kas fisik dan selisih penutupan tersimpan; dapat dicetak ulang melalui dialog printer/PDF Windows. X tidak menutup shift.
- Snapshot dibaca dalam satu transaksi database. Laporan berfokus pada kas tunai; QRIS/transfer tetap tersedia pada laporan penjualan. Tidak memerlukan migrasi skema. Installer 1.2.4 belum dibangun ulang untuk perubahan ini.

## [1.2.4] - 10 November 2026

Kandidat uji skema 6. Migrasi mencadangkan database lama; binary skema 5 tidak dapat membuka skema 6.

- Penerimaan PO bertahap dengan qty per barang, kedaluwarsa opsional dan status Diterima sebagian kini masuk kandidat baru.
- Cetak PO A4/PDF melalui dialog printer Windows, termasuk pemasok, status, harga, total, qty diterima dan sisa.
- Riwayat harga per produk dengan halaman 100 catatan. Harga beli rata-rata dan harga jual dicatat atomik dari editor, impor, stok masuk dan penerimaan PO. Data lama mendapat saldo awal migrasi; riwayat sebelum migrasi tidak direkonstruksi.
- Opname dapat disimpan sebagai draf dan dilanjutkan setelah aplikasi dibuka ulang. Input kosong berarti belum dihitung; nol dan hasil tanpa selisih tetap dicatat. Simpan draf tidak mengubah stok.
- Penyelesaian draf memvalidasi revisi serta stok snapshot; konflik mengharuskan hitung ulang. Stok, batch, pergerakan dan audit disimpan atomik. Filter, halaman sesi dan cetak opname tersedia.
- Validator restore hanya menerima definisi trigger resmi sesuai skema; trigger tambahan atau isi trigger yang diubah tetap ditolak.

## [1.2.3] - 10 November 2026

- Tambah/rename/hapus kategori dan kategori yang dibuat dari produk/impor diaudit dalam transaksi yang sama; kegagalan audit membatalkan seluruh perubahan terkait.
- Settings konfigurasi individual mendapat audit otomatis berisi nama key, tanpa menyertakan nilai. Logo struk disimpan bersama audit; metadata operasional dan secret dikecualikan dari audit konfigurasi otomatis.
- Interval backup dapat disimpan tanpa membuat snapshot manual: 15-1440 menit, default 24 jam. Jadwal memakai UTC snapshot sukses, diperiksa setiap menit serta saat mulai/keluar.
- Perubahan folder menghapus penanda jadwal lama secara atomik agar lokasi baru segera dibackup. Kegagalan tidak memajukan jadwal; jam mundur atau timestamp rusak membuat baseline baru.
- Kandidat uji skema 5. Memuat perubahan setelah 1.2.2; pengujian VM bersih dan perangkat toko masih diperlukan.

## [1.2.2] - 09 November 2026

Kandidat uji skema 5; validasi installer di VM bersih dan perangkat toko belum selesai.

- Parser rupiah ketat dan formatter yang tidak mengubah input invalid/negatif atau memotong digit.
- Impor/editor menolak angka opsional yang invalid; aritmetika C# dan saldo member/kas diperiksa overflow.
- Checkout memvalidasi ulang status, harga jual, biaya produk, dan status shift dalam transaksi.
- Skema 5 melarang dua shift terbuka; buka/tutup dan mutasi kas divalidasi atomik. Data lama dengan shift ganda memerlukan rekonsiliasi sebelum migrasi.
- Pengaturan berkelompok dan audit disimpan dalam satu transaksi; cache diperbarui setelah commit dan aksesnya disinkronkan.
- Retensi backup dapat membebaskan kuota sebelum backup sambil melindungi recovery point valid terakhir. Snapshot divalidasi sebelum diterbitkan; backup berulang tidak menimpa file sebelumnya.
- TOTP membatasi lima percobaan gagal dengan jeda dua menit yang bertahan setelah aplikasi dibuka ulang; konsumsi kode bersamaan hanya berhasil sekali. Reset PIN dan konsumsi kode disimpan atomik.
- Riwayat stok difilter per produk sebelum pembatasan baris; stok dan transaksi memiliki navigasi halaman. Katalog produk memakai filter SQL dan pagination.
- Pencarian diberi debounce; Enter scanner tetap langsung memproses query terbaru. Filter tanggal transaksi mencakup pecahan detik terakhir hari.
- Setup PIN melalui token bantuan dapat dilanjutkan setelah batal/restart hingga token kedaluwarsa, tanpa menonaktifkan PIN lama sebelum pengganti tersimpan.
- Harga PO disegarkan saat produk berubah; draf memvalidasi edit grid, duplikat harga, produk nonaktif dan overflow. Kegagalan simpan tidak meninggalkan ID/nomor PO palsu di memori.
- Impor Excel berjalan di latar dengan progres dan pembatalan sebelum commit; rollback mencakup stok/batch/kategori, dan batch aman dicoba ulang.
- Penomoran invoice/PO/opname memakai urutan numerik, termasuk setelah 9999; overflow ditolak tanpa mengulang nomor.
- Transaksi total nol ditolak secara konsisten di kasir, repository dan settlement.
- Backup manual/otomatis serta pemuatan/ekspor laporan berjalan di worker. Snapshot laporan konsisten antarbagian; pembatalan ekspor mempertahankan file lama.
- Tombol Tambah kasir memproses barcode atau hasil pilihan secara konsisten dengan Enter, termasuk sebelum debounce selesai.
- Audit perubahan bisnis utama disimpan dalam transaksi yang sama; kegagalan audit membatalkan stok/batch, kas/poin, maupun perubahan profil terkait.
- CI Windows memeriksa locked restore, build Release dan smoke test STA; SDK dan graph dependency dipatok, termasuk target publish Windows x64.
- Database skema 5 tidak dapat dibuka dengan binary skema 4. Migrasi data dengan beberapa shift terbuka ditolak sampai rekonsiliasi dilakukan pada salinan.

## [1.2.1] - 09 November 2026

Kandidat rilis; pengujian hardware dan pemasangan pada PC/VM bersih masih terbuka.

### Diperbaiki
- Validasi diskon/qty dan pembayaran, kembalian split, refund kumulatif, pembalikan poin member, serta laporan setelah retur.
- Form opname, proteksi PIN pada operasi sensitif, dan pencatatan batch FEFO dengan pemulihan batch asal saat retur/void.
- Restore aplikasi dan installer memakai validator/migrasi salinan yang sama, penguncian akses dan penggantian atomik dengan cadangan data lama.
- Updater mewajibkan manifest RSA-PSS dan SHA256, memverifikasi staging, membatasi nama paket, dan menunggu proses aplikasi keluar.

### Kompatibilitas
- Skema database 4; backup otomatis sebelum migrasi. Database baru tidak dapat dibuka dengan binary lama skema 2/3.
- Tanggal batch historis yang hilang tetap ditandai belum diketahui. Koreksi finansial historis tidak dilakukan massal otomatis.
- Pembaruan perlu installer, update.json dan update.json.sig; signature manifest tidak menggantikan code signing Windows.


## [1.2.0] - 09 November 2026

### Ditambahkan
- Modul pemasok dan purchase order, termasuk penerimaan barang, penambahan stok, dan pembaruan harga rata-rata.
- Stok opname dengan input stok fisik, selisih otomatis, penyesuaian stok, dan riwayat sesi.
- Member pelanggan dengan kode otomatis, pencarian, poin belanja, penukaran poin, dan total belanja.
- Pembayaran terpisah (split payment) untuk tunai, QRIS, dan transfer dalam satu transaksi.
- Kas/drawer dengan shift buka-tutup, kas masuk/keluar, kas seharusnya, dan selisih kas.
- Navigasi baru: Pembelian, Opname, Member, dan Kas.
- Migrasi database otomatis ke skema versi 2.

### Diperbaiki
- Laporan metode pembayaran membaca seluruh baris pembayaran, termasuk transaksi campuran.
- Struk menampilkan member, poin, dan rincian pembayaran terpisah.
- Void dan retur mencatat pengembalian tunai ke kas jika shift sedang terbuka.

## [1.1.1] - 08 November 2026

### Diubah
- Nama aplikasi, proyek, assembly, dan installer menjadi **HeePOS**.
- Ikon aplikasi baru dan logo **H** pada sidebar.
- Data lama dari `%LOCALAPPDATA%\MinimarketPos` disalin otomatis ke `%LOCALAPPDATA%\HeePOS` saat pertama kali dibuka.

### Ditambahkan
- Ekspor laporan ke Excel (.xlsx) dengan ringkasan, rincian harian, produk terlaris, dan metode pembayaran.
- Retensi backup otomatis: backup lebih lama dari batas hari dapat dihapus setelah backup baru berhasil.
- Tab Aktivitas berisi riwayat perubahan produk/harga, stok, retur, pembatalan, backup, pemulihan, dan keamanan.
- Batas percobaan PIN: setelah 5 kali salah, PIN dikunci sementara dan percobaan dicatat.
- Pemeriksaan integritas database dari Pengaturan → Data.
- Log aplikasi harian di folder data, termasuk kesalahan tak terduga dan kegagalan backup/pemulihan.
- Logo toko pada struk dan tanda SALINAN pada cetak ulang dari Riwayat.
- Pemeriksa pembaruan dari folder lokal/USB/network share dengan verifikasi checksum, pemasangan senyap, dan pembukaan ulang aplikasi otomatis.
- Halaman Tentang berisi versi aplikasi dan riwayat perubahan.
- Skrip `tests/PowerLossTest.ps1` untuk simulasi listrik mati dan pemeriksaan rollback/durability.
- Upgrade installer membersihkan folder dan shortcut `MinimarketPos` lama secara otomatis.

### Diperbaiki
- Tampilan diseragamkan: ukuran teks, input, tombol, label, dan tinggi baris data grid; DatePicker, kalender, ComboBox, checkbox, radio button, dan scrollbar kini mengikuti tema ungu.
- Input scan barcode dan tombol di sebelahnya memakai tinggi yang sama; padding kiri input dirapatkan; sel tabel diberi padding dan isinya rata tengah.
- Tanggal di kanan atas kini disertai jam yang diperbarui setiap detik.
- Baris periode pada halaman Laporan tidak lagi bertumpuk dengan tombol ekspor/cetak.
- Impor Excel kini memakai satu koneksi dan satu transaksi: 10.000 produk turun dari ±140 detik menjadi ±2,5 detik.
- Validasi file backup tidak lagi membuat atau mengunci file `-wal`/`-shm` pada backup asli.
- Koneksi SQLite memakai `synchronous=FULL` agar transaksi yang sudah commit tetap aman saat listrik mati.

## [1.0.0] - 07 November 2026

### Fitur awal
- Kasir offline dengan barcode, diskon, pajak, tunai, transfer, dan QRIS.
- Produk, kategori, stok masuk, koreksi stok, batch kedaluwarsa, dan impor Excel.
- Riwayat transaksi, retur sebagian, dan pembatalan transaksi.
- Laporan penjualan, laba, produk terlaris, dan metode pembayaran.
- Struk 58 mm, 80 mm, kustom, dan A4.
- Backup harian, pemulihan dari installer dan dari dalam aplikasi, serta migrasi skema berversi.
- PIN + authenticator (TOTP) dan token bantuan reset sekali pakai.
