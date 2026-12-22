# Arsip rencana kerja HeePOS

Arsip bagian historis dari [plan.md](../plan.md) sampai rilis 1.5.4 / skema 16 (22 Desember 2026). Catatan status lama dipertahankan apa adanya sebagai jejak keputusan; rencana aktif ada di plan.md.

## Penguatan otorisasi, instance tunggal, enkripsi backup, tes dan signing

- [x] Validasi sesi pemilik di repository untuk produk/stok/kategori, pemasok/PO, opname, member, keuangan pemasok, kas masuk/keluar, dan pengaturan yang diaudit.
- [x] Verifikasi ulang subtotal, diskon, pajak dan total penjualan di repository.
- [x] Named mutex satu instance per sesi Windows.
- [x] Snapshot backup AES-256-GCM (`backup.key`) dengan fallback backup lama; restore aplikasi/helper mendukung kontainer terenkripsi.
- [x] Pipeline Authenticode `tools/SignArtifact.ps1` untuk aplikasi, mesin restore dan installer.
- [x] Proyek unit test xUnit + coverlet (`tests/HeePOS.Tests`, `tests/RunUnitTests.ps1`) dan langkah CI coverage.
- [x] Restore aplikasi/installer menerima `backup.key` eksplisit; aplikasi dapat mengekspor kunci dan menyimpan kunci sumber bila belum ada.
- [x] Build Release 0 warning/error; 67 unit test, 578 smoke, dan 102 matriks restore lulus.
- [x] Backup pra-migrasi terenkripsi; aksi Enkripsi Backup Lama untuk backup plaintext lama.
- [x] Guard baca pemilik untuk laporan/riwayat harga/keuangan pemasok dan mutex per folder data.
- [x] Installer 1.2.8 dibangun (76.471.458 byte, SHA256 `c2fc5c95…`); app/helper/installer 1.2.8.0, skema 12. Detail: `docs/RELEASE-1.2.8.md`.
- [x] Database utama SQLCipher 4 (raw 256-bit key), migrasi plaintext otomatis, rekey restore lintas kunci, backup berlapis AES-256-GCM.
- [x] Barcode timbangan EAN-13 dengan PLU unik, mode harga/berat, prefix dan digit nilai 4–6; PDF laporan teks dapat dipilih, struk berbasis gambar, plus ekspor plaintext rollback skema 11.
- [x] 67 unit test, 578 smoke (termasuk STA FromMemory), 6 simulasi listrik mati, dan 102 matriks restore skema 2–12 lulus.
- [x] VM Windows 10 Pro 19045 bersih: install 1.2.7, upgrade 1.2.8, SQLCipher, snapshot pra-migrasi, `backup.key`, dan uninstall lulus. Install/uninstall per-user non-elevated di host juga lulus tanpa UAC. Detail: `docs/VM-TEST-1.2.8.md`.
- [x] `PosRestoreTool.exe` self-contained: validate/restore dengan kunci benar, salah, hilang, rekey ke kunci lokal target, dan restore di atas database lama dengan cadangan `sebelum-restore-*` lulus. Integrasi installer `/RESTOREFILE`/`/RESTOREKEY` juga lulus. Detail: `docs/RESTORE-TEST-1.2.8.md`.
- [x] Pipeline signing diuji end-to-end dengan sertifikat uji self-signed pada app/helper/installer; sertifikat dan artefak uji tidak disertakan.
- [ ] Sertifikat code signing produksi, SmartScreen/SAC, restore lintas mesin, dan perangkat toko fisik tetap terbuka.

## Performa, saran belanja dan dokumentasi

- [x] Dialog PO memakai pencarian produk SQL; tidak lagi memuat seluruh katalog.
- [x] Opname memuat 250 baris awal dan mencari produk lain lewat SQL; daftar keranjang dibatasi 100.
- [x] Laporan biaya/per kasir berjalan di worker dan dapat dibatalkan.
- [x] Saran belanja melewati baris yang sudah tidak memenuhi kriteria; validasi draf tetap ketat.
- [x] Tes navigasi per peran, shell host, opname bertahap, batas keranjang, dan pencarian PO.
- [x] Dokumentasi drift diperbaiki (README skema 11, refund tertunda, label CI) dan catatan rilis/checklist 1.2.6 ditambahkan.
- [x] Structured log penjualan/retur/void/biaya/kerugian/PO/pemasok/saran belanja; kegagalan audit keamanan/backup dicatat ke `AppLog`.
- [x] Build Release 0 warning/error; 578 smoke + 95 matriks restore + 6 layout + 6 simulasi proses mati lulus.
- [x] Installer 1.2.6 dibangun ulang dari commit `6b04685`; verifikasi paket 20 pemeriksaan lulus. Authenticode tetap NotSigned.

## Observabilitas, otorisasi, navigasi dan setting

- [x] Aksi dialog dan error UI menulis ke `AppLog`; error dari `TradingDialog`, Supplier Finance, cetak laporan, aturan poin dan `DialogService.Error` tercatat.
- [x] Instalasi tanpa akun meminta pembuatan Pemilik pertama. Host tes/layout tidak membuka shell aplikasi. PBKDF2 PIN 210.000 iterasi; hash lama tetap terbaca.
- [x] Menu difilter per peran dan pilihan terlarang diberi pesan; label operator diperbaiki.
- [x] Folder sumber dan pemeriksaan pembaruan otomatis disimpan saat diubah.
- [x] Build Release 0 warning/error; 564 smoke + 95 matriks restore lulus.
- [x] Structured log penjualan/retur/void dan audit auth sudah tersedia; log laci kas, ekspor kunci, dan salinan eksternal ditambahkan di 1.3.0.

## Penguatan uji skema 8–11 dan kebijakan shift

- [x] Smoke suite mencakup perilaku keranjang tersimpan, satuan tambahan, aturan harga, utang/retur/refund pemasok, biaya operasional dan pembatalan, kerugian stok per batch, saran belanja, serta akun operator/kunci login/persetujuan. Total 562 pemeriksaan lulus.
- [x] Penjualan yang memuat tunai wajib shift terbuka dan mencatat kas ke shift tersebut; transaksi tunai tanpa shift ditolak tanpa mutasi stok/batch. QRIS/transfer tetap dapat tanpa shift.
- [ ] Uji interaksi operator, perangkat fisik, VM bersih dan Authenticode tetap terbuka.

## Pembatalan biaya, kerugian stok dan saran belanja - skema 11

- [x] Riwayat biaya per periode/halaman, rincian dan pembatalan sekali dengan alasan; koreksi kas shift aktif untuk tunai serta referensi transfer, audit atomik.
- [x] Laporan biaya berdasarkan kejadian: pembalik pada tanggal pembatalan, tanpa mengubah periode pengeluaran asli.
- [x] Kerugian Rusak/Hilang/Kedaluwarsa per batch dalam satuan dasar, snapshot nilai harga beli rata-rata, stok/batch/pergerakan/audit atomik dan validasi snapshot saat commit.
- [x] Riwayat kerugian per periode/halaman serta laporan semua catatan/cetak/PDF; hasil setelah biaya turut mengurangi kerugian stok tercatat.
- [x] Saran stok minimum dengan target 1-10 kali minimum, sisa PO semua pemasok termasuk draf, pilihan/qty/pemasok dan pembuatan draf PO dengan validasi ulang atomik.
- [x] Migrasi skema 11 pada sumber bersama aplikasi/helper restore; panduan docs/OPERATIONS-FEATURES.md.
- [x] Build Release aplikasi/helper restore: 0 warning, 0 error.
- [x] Uji otomatis dan matriks restore lulus: 487 smoke + 95 restore skema 2–11. Interaksi/perangkat/VM bersih tetap terbuka; database toko aktif tidak dipakai.
- [x] Installer 1.2.6 (skema 11) dibangun dan diverifikasi (20 pemeriksaan, manifest bertanda tangan). Authenticode tetap NotSigned.

## Refund tertunda, persetujuan dan biaya operasional - skema 10

- [x] Refund pemasok tertunda, penerimaan parsial tunai/transfer, saldo terbuka, rincian dan ringkasan.
- [x] Otorisasi pemilik per tindakan diskon/checkout/retur/void tanpa mengganti kasir; audit pemberi persetujuan.
- [x] Laporan kasir bersih serta pencatatan/kategori/laporan biaya operasional dengan integrasi drawer.
- [x] Migrasi skema 10 pada aplikasi dan helper restore; panduan docs/BUSINESS-FEATURES.md.
- [x] Build Release aplikasi/helper restore: 0 warning, 0 error.
- [ ] Tes otomatis, runtime/migrasi, interaksi dan perangkat ditunda sesuai arahan pengguna.
- [ ] Installer baru belum dibuat; installer 1.2.5 tetap skema 7.

## Akun kasir, label dan harga — skema 9

- [x] Akun Pemilik/Kasir, sandi PBKDF2, penguncian percobaan login, pengelolaan/reset/nonaktif akun dan pembatasan akses.
- [x] Identitas operator pada penjualan/struk/audit serta pembuka shift; laporan penjualan aktif bruto per kasir.
- [x] Antrean label harga/barcode Code 128 per satuan, jumlah cetak, pratinjau A4 dan cetak/PDF.
- [x] Aturan harga per produk/satuan, jumlah minimum, periode dan khusus member; harga termurah, validasi ulang saat checkout.
- [ ] Pengujian runtime, migrasi, printer dan regresi ditunda sesuai arahan pengguna.
- [ ] Installer baru belum dibuat; paket 1.2.5 tetap skema 7.

## Pengembangan fitur perdagangan — skema 8

- [x] Simpan/lanjutkan/hapus keranjang bernama, persisten, pemeriksaan revisi dan konsumsi atomik bersama penjualan.
- [x] Satuan tambahan/barcode/harga per produk; kasir dan PO memakai konversi stok dasar, transaksi menyimpan snapshot, retur/void menyesuaikan batch.
- [x] Tagihan otomatis dari penerimaan baru, jatuh tempo, saldo awal, cicilan/pelunasan, rincian serta ringkasan semua utang dan cetak/PDF.
- [x] Retur pembelian ke batch asal dalam satuan dasar, kredit utang/refund, integrasi kas shift dan audit atomik.
- [x] Migrasi skema 8 dan tautan migrasi pada helper restore; panduan docs/TRADING-FEATURES.md.
- [x] Kompilasi Release aplikasi dan helper restore dengan warning sebagai error: 0 warning/error. Tidak menjalankan tes.
- [ ] Uji otomatis, runtime migrasi/restore, interaksi operator dan perangkat: ditunda sesuai arahan pengguna. Tidak memakai database toko aktif.
- [ ] Paket installer berikutnya belum dibuat; kandidat 1.2.5/skema 7 tetap paket sebelumnya.

## Kandidat 1.2.5 — layar kecil dan skema 7

- [x] Header judul/jam tidak bertumpuk; toolbar periode dan ekspor laporan dipisah dan tombol dapat membungkus.
- [x] Workspace minimum 960×560 dengan scroll horizontal/vertikal pada jendela kecil; teks tetap ukuran normal, grid tetap dibatasi agar daftar tidak tumbuh tanpa batas. Sidebar dipadatkan saat lebar jendela di bawah 1100.
- [x] Render kasir/laporan pada 760×420, 1024×768 dan 1366×768; enam pemeriksaan jangkauan scroll lulus. Preview sintetis tanpa data transaksi lengkap di installer/output/qa-small-screen.
- [x] Locked restore, build Release 0 warning/error; 487 smoke, 67 matriks restore skema 2–7, 20 verifier paket dan 6 simulasi proses mati lulus.
- [x] Installer 1.2.5 self-contained x64, manifest update bertanda tangan dan checksum dibuat. Fitur poin/rekening/laporan serta kas X/Z termasuk paket.
- [ ] Uji interaksi operator, VM bersih, perangkat fisik, trial, CI remote dan Authenticode tetap terbuka.
- Catatan: docs/RELEASE-1.2.5.md. Bagian di bawah menyimpan status historis kandidat sebelumnya.

Paket 1.2.2 dari source 4d6ad95 tetap tersimpan sebagai kandidat sebelumnya.
Paket kandidat telah dibangun dan lolos pemeriksaan lokal; bukan rilis produksi. Paket lama 1.2.1 memakai
skema 4. Status ini merangkum pekerjaan terkini; riwayat perubahan tersedia di Git
serta CHANGELOG.md.

## Pengembangan single-store — skema 7

- [x] Aturan poin dapat disimpan pemilik; kasir menghitung preview/penukaran dan memvalidasi versi aturan saat commit.
- [x] Ledger saldo awal/perolehan/penukaran/retur/void dengan invoice, atomik; riwayat per 100 catatan dan perlindungan saldo saat edit profil lama.
- [x] Rekening tujuan transfer tunggal/campuran tersimpan pada tiap pembayaran dan tercantum pada struk.
- [x] Laporan pembelian/member/stok/transfer dengan pratinjau dan cetak/PDF; definisi periode serta snapshot dijelaskan pada laporan.
- [x] Build Release tanpa warning/error, smoke 489 pemeriksaan dan matriks restore sintetis skema 2–7 sebanyak 67 pemeriksaan lulus; render dialog diperiksa.
- [ ] Pengujian interaksi operator/printer fisik serta paket kandidat baru. Installer 1.2.4 tetap skema 6.
- Panduan: docs/SINGLE-STORE-FEATURES.md.

## Pengembangan berikutnya — laporan kas X/Z

- [x] Snapshot X tanpa menutup shift; Z dari riwayat shift tertutup dengan saldo penutupan tersimpan, ringkasan dan rincian gerakan tunai, cetak ulang/PDF.
- [ ] Uji interaksi operator dan printer fisik untuk X/Z; paket installer kandidat belum diperbarui.
- Aturan/riwayat poin member, rekening transfer dan laporan selesai pada source skema 7. Penyempurnaan layar kecil masih terbuka.

## Kandidat 1.2.4 — cetak PO, harga dan draf opname

- [x] Cetak PO dengan status, pemasok, harga, total, qty diterima/sisa dan dukungan beberapa halaman A4/PDF melalui dialog printer Windows.
- [x] Riwayat harga beli rata-rata/jual per produk dari editor/impor/stok masuk/PO, atomik dengan perubahan; halaman 100 catatan. Migrasi menambah saldo awal yang diberi label.
- [x] Draf opname/resume, input kosong vs nol, hasil tanpa selisih, validasi revisi dan stok snapshot; stok/batch/pergerakan/audit atomik saat selesai. Filter/halaman sesi dan cetak opname.
- [x] Skema 6, backup pra-migrasi, validator restore memverifikasi definisi trigger resmi dan menolak tambahan/modifikasi.
- [x] Locked restore, build Release tanpa warning/error; 463 pemeriksaan smoke dan 55 pemeriksaan matriks restore skema sintetis 2–6 lulus.
- [x] Render WPF dialog opname/riwayat harga dan PO A4 diperiksa; data QA sintetis.
- [x] Installer 1.2.4 dibangun; 20 verifikasi paket dan 6 simulasi proses mati lulus. Uji beban 10.000 produk/50.000 transaksi lulus. Hasil lengkap: docs/RELEASE-1.2.4.md.
- [ ] QA manual perangkat/VM/trial dan Authenticode tetap terbuka; lihat docs/RELEASE-CHECKLIST-1.2.4.md.

## Riwayat pengembangan setelah kandidat 1.2.3

- [x] Penerimaan PO parsial dengan qty per barang dan tanggal kedaluwarsa opsional.
- [x] Status/filter Diterima sebagian; qty sisa divalidasi ulang saat commit,
  stok/harga/batch/qty/status/audit atomik, PO parsial tidak dapat diedit.
- [x] Build Release 0 warning/error; 429 pemeriksaan smoke lulus, termasuk
  expiry batch, rollback baris invalid, kelebihan qty dan penyelesaian sisa PO.
- [ ] QA manual dialog penerimaan pada perangkat toko.
- [x] Cetak PO, riwayat harga, dan opname draf/resume masuk kandidat 1.2.4.

## Pembaruan 10 November 2026 — kandidat 1.2.3

- [x] Versi aplikasi/helper/installer/AppInfo dan contoh manifest dinaikkan ke 1.2.3; skema tetap 5.
- [x] Locked restore dan build Release: 0 warning/error; 421 pemeriksaan smoke lulus.
- [x] Uji beban 10.000 produk / 50.000 transaksi lulus, termasuk backup dan validasi restore.
- [x] Installer 1.2.3 dibangun; 20 pemeriksaan paket dan 6 simulasi proses mati lulus. Hasil: docs/RELEASE-1.2.3.md.
- [x] CI terbaru diperiksa: run 42645865431 tetap ditolak sebelum job mulai karena Actions budget.
- [ ] Pengujian VM bersih, perangkat toko, trial, dan Authenticode tetap terbuka; checklist baru di docs/RELEASE-CHECKLIST-1.2.3.md.

## Pengujian installer/restore lanjutan — 10 November 2026

- [x] Matriks mesin restore bersama: 43 pemeriksaan lulus pada fixture skema 2–5;
  transaksi/stok/member/poin/kas/settings dan cadangan data lama tetap utuh.
- [x] Fixture sintetis dan runner installer VM tersedia; petunjuk di docs/INSTALLER-QA.md.
  Runner belum dijalankan pada VM. Matriks source ditambahkan ke workflow CI.
- [x] Smoke utama 421, verifier paket 20, dan simulasi proses mati 6 pemeriksaan
  dijalankan ulang dan lulus. Kit QA berisi installer 1.2.1–1.2.3 siap disalin ke VM.
- [x] Dokumentasi jadwal backup diselaraskan dengan interval 15–1440 menit.
- [ ] Peluncuran helper self-contained paket diblokir Application Control host.
  Tidak ada VM/Windows Sandbox yang siap; install/upgrade/restore/uninstall penuh
  tetap memerlukan lingkungan uji terpisah. Kebijakan Windows tidak diubah.

Catatan di bawah merupakan riwayat kandidat 1.2.2 dan pengembangan sebelumnya.
## Perbaikan yang selesai

- [x] Validasi qty/diskon/nominal bulat; input invalid dan overflow ditolak.
- [x] Checkout memvalidasi status, harga, biaya produk, saldo poin dan shift saat commit.
- [x] Split payment/kembalian, refund kumulatif, pajak/diskon dan pembalikan poin member.
- [x] Total transaksi harus lebih dari nol; invoice/PO/opname memakai urutan numerik
  yang tetap benar setelah 9999 dan menolak overflow tanpa wrap.
- [x] Tombol Tambah dan Enter konsisten; hasil pilihan dihormati, pencarian memakai
  debounce dan katalog/riwayat memakai pagination serta filter SQL.
- [x] Ledger batch FEFO untuk stok awal/impor/masuk/PO/koreksi/opname/jual/retur/void;
  retur/void mengembalikan batch asal, data lama tanpa tanggal diberi label jelas.
- [x] Form opname dapat diedit; edit grid opname/PO divalidasi sebelum simpan.
- [x] Draf PO menyegarkan harga/qty saat pilihan produk berubah dan menolak konflik harga.
- [x] Skema 5 membatasi satu shift Open; kas dan perubahan saldo divalidasi atomik.
- [x] Settings berkelompok dan audit disimpan atomik; cache sesudah commit dan tersinkron.
- [x] Audit bisnis utama berada dalam transaksi data, termasuk penjualan/void/retur,
  stok, PO, opname, kas, profil/status produk/member/pemasok dan impor.
- [x] TOTP dibatasi lima kegagalan/dua menit, persisten lintas instance/restart;
  konsumsi kode/reset PIN atomik dan penggunaan kode bersamaan hanya diterima sekali.
- [x] Setup melalui token bantuan dapat dilanjutkan sampai kedaluwarsa; PIN lama
  tetap berlaku sampai pengganti tersimpan. Izin terenkripsi DPAPI dan sekali pakai.
- [x] Restore aplikasi/installer berbagi validator/migrasi salinan, file lease,
  staging dan penggantian atomik dengan cadangan database lama.
- [x] Updater memakai RSA-PSS + SHA256, public key embedded, verifikasi staging,
  penolakan traversal/link, PIN pemasangan dan menunggu proses aplikasi keluar.
- [x] Retensi backup dijalankan sebelum kuota dengan perlindungan recovery point;
  snapshot divalidasi sebelum publikasi dan tidak menimpa file lama.
- [x] Impor Excel, backup manual/otomatis, pemuatan/ekspor laporan berjalan di worker.
  Pembatalan impor sebelum commit rollback seluruh batch; pembatalan ekspor menjaga
  file tujuan lama. Backup saat keluar tetap ditunggu sampai selesai.
- [x] Semua bagian laporan memakai read snapshot konsisten dan periode data terlihat.
- [x] SDK 10.0.403, feed NuGet, action SHA dan empat dependency lock dipatok, termasuk
  target publish Windows x64. Workflow CI melakukan locked restore/build Release/tes STA.

## Kandidat 1.2.2 dan verifikasi lokal

- [x] Versi aplikasi, AppInfo, helper restore, changelog, installer dan contoh manifest
  diselaraskan ke 1.2.2. Tes updater menggunakan versi berikutnya secara dinamis.
- [x] Locked restore dan build Release dengan warning sebagai error lulus.
- [x] Smoke test 1.2.2: 375 pemeriksaan lulus pada runner PowerShell STA FromMemory.
- [x] Checklist VM/perangkat tersedia di docs/RELEASE-CHECKLIST.md; kasus eksternal
  ditandai belum dijalankan dan dilengkapi hasil yang harus dibuktikan.
- [x] Installer 1.2.2 self-contained dibangun dari folder staging baru, beserta helper.
- [x] Verifier paket (20 pemeriksaan lulus): versi app/helper/installer, skema, runtime x64, public key embedded,
  signature manifest dan SHA256/checksum semuanya cocok.
- [x] Enam pemeriksaan simulasi proses mati mendadak pada publish final 1.2.2 lulus.

Verifier membaca metadata tanpa menjalankan aplikasi. Folder build aktual tercatat
pada installer/output/build-info.json dan laporan verifikasi di output installer.
Folder publish manual lama bukan otomatis bahan paket kandidat terakhir.

## Pengembangan setelah kandidat 1.2.2

- [x] Audit tambah/rename/hapus kategori dan kategori dari produk/impor atomik.
- [x] Audit otomatis settings konfigurasi individual hanya mencatat nama key;
  metadata operasional/secret dikecualikan. Kegagalan audit menjaga database dan cache lama.
- [x] UI menyediakan interval 15-1440 menit dan Simpan Pengaturan Backup tanpa memaksa
  backup manual. Default 24 jam; heartbeat scheduler satu menit, serta cek saat mulai/keluar.
- [x] Waktu snapshot UTC persisten, dibaca ulang dari database untuk keputusan jadwal.
  Backup manual menetapkan baseline baru; kegagalan tidak menunda retry; folder baru
  mereset penanda lama; timestamp rusak/jam mundur memicu baseline aman yang baru.
- [x] 421 pemeriksaan Release lulus dengan fake clock, kegagalan audit, rollback cache,
  jadwal lintas instance/restart dan kegagalan snapshot. Build tanpa warning/error.
- [ ] Naikkan versi dan bangun kandidat berikutnya sebelum mendistribusikan perubahan
  pengembangan ini. Installer 1.2.2 serta laporan verifikasinya tidak berubah.

## Penghambat dan validasi eksternal

- [ ] CI remote: run 42636528980 ditolak sebelum job mulai karena anggaran Actions.
  Setelah batas akun diselesaikan, jalankan ulang CI. Lokal lulus bukan pengganti CI.
- [ ] Install/upgrade/restore/uninstall pada PC atau VM bersih tanpa runtime tambahan.
- [ ] Silent restore, backup invalid, file terkunci, disk penuh dan drive terputus.
- [ ] Update bertanda tangan dari 1.2.1 ke 1.2.2 secara end-to-end.
- [ ] Printer 58/80/A4, scanner USB, dialog PIN dan QRIS pada dua bank/e-wallet nyata.
- [ ] Pemutusan listrik/VM saat commit dan penggantian database. Tes proses SQL sederhana
  yang tersedia tidak membuktikan ketahanan hardware atau seluruh jalur aplikasi.
- [ ] Authenticode app/installer/helper dan pengujian Smart App Control/SmartScreen.
  Signature manifest update terpisah dari code signing Windows.
- [ ] Screenshot baru dan trial satu hari, dengan rekonsiliasi kas/stok/poin serta restore
  backup pada salinan. Data toko aktif belum digunakan untuk pengujian ini.

## Aturan data dan batasan

- Migrasi membuat backup lebih dulu. Binary skema 4 tidak dapat membuka skema 5.
  Lebih dari satu shift Open pada data lama ditolak; rekonsiliasi dilakukan pada salinan.
- Penjualan bersih termasuk pajak setelah retur pada tanggal retur; periode khusus
  retur dapat negatif. Biaya barang dibalik hanya jika barang kembali ke stok.
- Void masih dikecualikan berdasarkan status, sehingga mengubah laporan periode asal;
  jurnal void berdasarkan tanggal pembatalan belum tersedia.
- Refund dialokasikan Tunai, QRIS, lalu Transfer. Refund nontunai dikembalikan manual;
  pencatatan refund ke drawer memerlukan shift terbuka.
- Poin yang terlanjur dipakai dapat menjadi negatif saat sumber diretur/void; poin
  berikutnya menutup kekurangan dan saldo negatif tidak dapat ditukar.
- Koreksi historis finansial tidak dilakukan massal. Transaksi lama yang sudah diretur
  penuh memerlukan audit terpisah. Tanggal batch historis yang hilang perlu cek fisik.
- Kandidat 1.2.3 menerima PO penuh tanpa input expiry. Source pengembangan mendukung
  penerimaan parsial dan expiry opsional; tanggal kosong tetap Belum diketahui.
- Lease berlaku untuk aplikasi/helper baru; binary lama dan tool SQLite eksternal
  tidak ikut protokol. Pemulihan menolak file yang sedang digunakan.
- Secret authenticator dan izin setup dilindungi DPAPI akun Windows saat ini;
  perpindahan akun/PC memerlukan prosedur yang dijelaskan di README.
- Manifest update tidak boleh diubah setelah signing. Kunci privat operasional tidak
  dilacak Git dan tidak ikut paket; cadangkan melalui prosedur pemilik kunci.

## Pekerjaan kode berikutnya

- [x] Observabilitas lanjutan: structured log penjualan/retur/void dan audit auth
  best-effort; funnel error dialog/UI sudah tercatat di `AppLog`.
- [x] Model perlindungan database/backup lokal dan akses file: ACL ketat `backup.key` (dibuat ulang tiap startup), SQLCipher + AES-256-GCM, backup pra-migrasi, kunci eksplisit restore.
- [ ] Pilih interval operasional menurut toleransi kehilangan data toko. Source sudah
  menyediakan 15-1440 menit, default 24 jam. Kegagalan dan durasi backup memperpanjang jeda.
- [ ] Profil offset katalog/data sangat besar dan pencarian substring. Pembatalan
  query SQL/workbook aktif masih menunggu tahap tersebut selesai.
- [ ] Pemisahan domain dari ViewModel/repository besar dan reproduksibilitas installer
  bertanda tangan sampai identik byte per byte.

## Penyempurnaan single-store

Cetak PO/riwayat harga serta opname draf/resume/filter/cetak selesai di kandidat 1.2.4.
Berikutnya: aturan dan riwayat poin member; rekening transfer per pembayaran; laporan shift X/Z, pembelian/member/
stok; pagination tambahan serta tata letak layar kecil.

## LAN dan cloud

Belum diimplementasikan. LAN sebagai edisi terpisah 2-5 terminal memerlukan server
ASP.NET Core, role/audit, shift per terminal, nomor unik, backup server serta keputusan
SQLite server/PostgreSQL dan perilaku saat koneksi putus. Cloud memerlukan API/
PostgreSQL multi-tenant, outbox/sinkronisasi, konflik stok/harga, role, billing,
monitoring, enkripsi dan rotasi kunci. Keduanya memerlukan desain terpisah.

Laporan kandidat final: docs/RELEASE-1.2.2.md. Paket sekitar 72,4 MiB dan checksum
tersedia di SHA256SUMS.txt. Manifest bertanda tangan valid; Authenticode masih NotSigned.
Guard publish/helper lama dan manifest yang berubah telah diuji menolak input tersebut.

Verifikasi pengembangan kategori/jadwal: 421 tes Release, locked restore dan build
ContinuousIntegrationBuild=true lulus tanpa warning/error. Uji beban 10.000 produk /
50.000 transaksi juga lulus (impor baru sekitar 2,84 detik, impor ulang 1,05 detik
pada mesin ini). Installer 1.2.2 beserta checksum tetap tidak berubah.
