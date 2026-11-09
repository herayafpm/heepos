# Rencana kerja HeePOS

Status: 09 November 2026. Paket kandidat terakhir **1.2.1 / skema 4**.
Source pengembangan setelah kandidat kini memakai **skema 5**; belum dipaketkan ulang.
Baseline sebelum audit: 1.2.0 / skema 2. Perbaikan audit sudah di-commit dan di-push
sebagai `58cabc3` di main; persiapan kandidat rilis dilanjutkan setelah commit itu.
Dokumen ini merupakan status terkini, bukan catatan verifikasi binary lama.

## Yang sudah dikerjakan

- [x] Invariant diskon/qty dan validasi item pada repository.
- [x] Form opname dapat diedit, input di-commit sebelum simpan, PIN pada tindakan sensitif.
- [x] Penukaran poin memvalidasi saldo/member aktif saat commit; rollback atomik.
- [x] Pembayaran campuran, kembalian, tunai bersih, serta batas refund kumulatif.
- [x] Refund mengalokasikan diskon/pajak/potongan poin dan sisa pembulatan.
- [x] Retur membalik poin/total belanja secara kumulatif tanpa pengembalian ganda.
- [x] Laporan ringkasan/harian/produk/pembayaran memperhitungkan retur, konsisten dengan Excel/cetak.
- [x] Restore aplikasi dan installer berbagi validator skema, migrasi salinan, file lease,
  staging yang di-flush dan penggantian atomik dengan backup database lama.
- [x] Helper restore self-contained disertakan dalam installer; kegagalan helper membatalkan restore.
- [x] Updater mewajibkan manifest RSA-PSS dan SHA256, key publik embedded, verifikasi staging,
  nama installer tanpa traversal/link, PIN pemasangan, dan menunggu PID aplikasi keluar.
- [x] Ledger batch untuk stok awal/impor/masuk/PO/koreksi/opname/penjualan/retur/void;
  alokasi asal batch pada penjualan dan migrasi rekonsiliasi ke skema 4.
- [x] Tes token memakai kunci sementara; kunci privat operasional tidak dilacak Git.
- [x] Versi source, changelog, petunjuk installer, dan contoh manifest diperbarui ke kandidat 1.2.1.

## Verifikasi kandidat rilis

- [x] Build solusi tanpa warning/error.
- [x] Smoke test versi 1.2.1: 231 pemeriksaan lulus melalui tests/RunSmokeTest.ps1 -FromMemory.
- [x] Installer 1.2.1 self-contained berhasil dibangun beserta helper, manifest/signature/checksum (72,4 MB).
- [x] SHA256 paket cocok dengan manifest dan SHA256SUMS.txt; signature RSA-PSS valid dengan public key.
- [x] Enam pemeriksaan simulasi proses mati mendadak lulus pada hasil publish terbaru.
- [ ] Uji install/upgrade/restore/uninstall di PC atau VM bersih.
- [ ] Uji silent restore, backup invalid, file terkunci, disk penuh, dan drive terputus.
- [ ] Uji update bertanda tangan ke versi lebih tinggi end-to-end.
- [ ] Uji printer 58/80/A4, scanner USB, dan dialog PIN manual.
- [ ] Uji QRIS pada minimal dua aplikasi bank/e-wallet beserta settlement.
- [ ] Uji listrik mati fisik/VM saat commit transaksi dan saat penggantian database.
- [ ] Putuskan/terapkan Authenticode untuk aplikasi, installer, dan helper; uji SAC/SmartScreen.
- [ ] Perbarui screenshot dan lakukan trial satu hari dengan data toko nyata.

Paket yang berhasil dibangun tetap kandidat uji, belum dinyatakan siap produksi.
Signature manifest bukan pengganti code signing Windows. Jangan memasang paket uji
ke data toko aktif untuk menggantikan pengujian PC/VM bersih.

## Aturan data dan batasan yang perlu diketahui

- Backup otomatis dibuat sebelum migrasi. Binary lama skema 2/3 tidak dapat membuka skema 4.
- Penjualan bersih pada laporan termasuk pajak dan setelah refund pada tanggal retur;
  periode yang hanya berisi retur dapat bernilai negatif. Biaya dibalik hanya untuk restock.
- Void dikecualikan menurut status saat laporan dibuka, sehingga mengubah periode asal;
  jurnal void berdasarkan tanggal pembatalan belum tersedia.
- Refund dialokasikan Tunai lebih dahulu, lalu QRIS, lalu Transfer; nontunai dikembalikan manual.
  Pencatatan refund ke drawer memerlukan shift terbuka.
- Poin yang sudah dipakai dapat menjadi negatif saat pembelian asal diretur/void. Poin belanja
  berikutnya menutup kekurangan; saldo negatif tidak dapat ditukar.
- Koreksi finansial historis tidak dilakukan massal. Pada retur lanjutan penjualan lama,
  pembalikan manfaat member mengejar target kumulatif; transaksi lama yang sudah diretur penuh
  perlu audit terpisah.
- Migrasi batch mempertahankan stok produk, membatasi batch berlebih dengan urutan FEFO,
  dan mengisi kekurangan tanpa tanggal. Tanggal historis yang hilang harus diperiksa fisik.
- PO saat ini diterima penuh tanpa input tanggal kedaluwarsa; batch diberi label Belum diketahui.
- Lease lintas proses berlaku untuk aplikasi/helper baru yang memakai Db. Binary lama dan tool
  SQLite eksternal tidak ikut protokol; deteksi file terkunci tetap diterapkan sebelum replace.
- Kunci update privat berada di tools/UpdateKey/update-key.private.pem dan perlu backup aman.
  Distribusi update memerlukan installer, update.json, update.json.sig; jangan ubah manifest setelah signing.

## Temuan audit lanjutan

- [x] Parser nominal rupiah bulat yang ketat (angka polos, ribuan titik, prefix Rp, atau ,00);
  tolak negatif/pecahan/teks campuran/overflow, jangan potong digit atau ubah input invalid ke nol saat impor/editor.
  Aritmetika C# diperiksa overflow; perubahan saldo member dihitung checked sebelum UPDATE SQLite,
  dan saldo kas yang overflow menggagalkan transaksi.
- [x] Debounce pencarian kasir 200 ms (Enter scanner tetap langsung), binding pencarian
  produk/stok 250 ms, filter SQL dan katalog 100 baris per halaman. Performa diuji ulang.
- [x] Impor Excel berjalan pada worker dengan dialog progres modal dan pembatalan
  kooperatif sebelum commit. Pembatalan rollback produk, batch stok dan kategori;
  ID baru diterbitkan sesudah commit sehingga batch dapat dicoba ulang.
- [x] Backup manual, backup otomatis saat mulai/timer, pemuatan laporan dan ekspor Excel
  berjalan di worker. Backup memakai salinan konfigurasi yang konsisten dan shared lease
  sampai metadata selesai; restore ditolak bila backup masih aktif. Saat keluar, aplikasi
  tetap menunggu backup aktif selesai. Dialog backup tidak menyediakan pembatalan.
- [x] Ringkasan/harian/produk/pembayaran laporan dibaca dalam satu transaksi read snapshot.
  Pembatalan antar query mempertahankan tampilan sebelumnya; periode data terlihat jelas.
  Ekspor membuat workbook sementara dan mengganti tujuan hanya setelah selesai.
- [ ] Offset katalog pada data sangat besar perlu profil tambahan; pencarian substring
  masih dapat memindai tabel. Pembatalan query/workbook aktif menunggu tahap selesai.
- [x] Validasi ulang status/harga/biaya produk di dalam transaksi checkout; bila berubah, batalkan
  seluruh transaksi dan minta hapus/scan ulang barang, tanpa menagih total baru secara diam-diam.
- [x] Skema 5: unique partial index satu shift Open, pemeriksaan buka/tutup dan saldo dalam
  transaksi, arah nominal kas manual, serta penolakan mutasi/checkout pada shift tertutup.
- [x] Settings per kelompok disimpan atomik beserta audit, cache sesudah commit,
  dan akses cache dikunci. Aktivasi/nonaktif PIN dan pasangan secret/nonce ikut batch.
- [x] Retensi dijalankan sebelum cek kuota sambil melindungi backup valid terakhir dan
  file backup terbaru; setelah pengganti valid tersedia, retensi dilanjutkan. File di luar
  pola nama backup tidak dihapus. Backup sementara divalidasi sebelum rename tanpa overwrite.
- [ ] Putuskan target kehilangan data operasional: jadwal saat ini sekali per hari,
  diperiksa 30 menit sekali saat aplikasi terbuka (hingga sekitar 24 jam 30 menit antar
  snapshot bila aplikasi dan backup sehat). Kegagalan backup dapat memperpanjang jeda;
  interval lebih pendek memerlukan kebijakan dan konfigurasi tambahan.
- [x] TOTP: lima percobaan gagal mengunci dua menit; counter dan konsumsi kode dibaca/
  diperbarui dalam transaksi SQLite, bertahan lintas instance/restart. Reset PIN beserta
  konsumsi kode atomik, dan PIN invalid tidak menghabiskan kode.
- [x] Token bantuan dikonsumsi atomik menjadi izin setup yang dilindungi DPAPI dan
  mengikuti kedaluwarsa token asli. Setup dapat dilanjutkan setelah dialog/aplikasi
  ditutup; PIN lama tetap berlaku sampai pengganti berhasil disimpan. Izin dihapus
  dalam transaksi yang sama dengan penggantian PIN/authenticator. Prosedur migrasi
  perangkat/akun Windows dan authenticator didokumentasikan di README.
- [x] Riwayat stok difilter per produk sebelum LIMIT; stok dan transaksi memakai navigasi
  100 baris dengan cursor ID. Filter tanggal transaksi menggunakan batas akhir eksklusif
  agar pecahan detik terakhir hari tetap masuk. Pagination bukan snapshot lintas halaman;
  gunakan Muat Ulang/Cari untuk memuat perubahan baru.
- [x] Pilihan produk PO selalu menyegarkan harga/qty; duplikat dengan harga berbeda
  ditolak dengan instruksi edit baris. Grid harus commit tanpa validation error sebelum
  simpan, nilai negatif/overflow ditolak. Repository menolak produk duplikat/nonaktif,
  status awal bukan Draft, dan menerbitkan ID/nomor hanya sesudah commit.
- [x] Total transaksi harus > 0 pada kasir, repository, dan settlement. Pembayaran total
  nol ditolak tanpa mutasi stok; tooltip checkout menjelaskan aturan ini.
- [x] Invoice/PO/opname memakai urutan numerik dengan minimal empat digit; tetap meningkat
  setelah 9999, mengabaikan suffix malformed, dan menolak overflow tanpa wrap.
- [x] Tombol Tambah dan Enter memproses input terbaru melalui jalur yang sama; barcode
  tepat bekerja sebelum debounce, pilihan hasil dihormati, hasil pertama dipilih otomatis,
  dan Enter pada daftar hasil menambahkan pilihan. Input kosong menonaktifkan Tambah.
- [x] Audit penjualan/void/retur, stok, PO/status/penerimaan, opname, kas, profil serta status
  produk/member/pemasok dan impor berada dalam transaksi data. Kegagalan audit rollback
  operasi, termasuk alokasi batch/saldo/poin. ID baru diterbitkan sesudah commit.
- [ ] Perluas audit untuk kategori dan aksi settings individual; audit operasional/auth yang
  bersifat best-effort, observabilitas, identitas operator dan ketahanan log masih perlu desain.
- [x] Konfigurasi CI Windows untuk locked restore, build Release dengan warning sebagai error,
  dan smoke test STA; load test opsional lewat workflow_dispatch. SDK 10.0.403, action SHA,
  feed NuGet dan empat dependency lock dipatok; lock mencakup target publish win-x64.
- [ ] CI remote belum terverifikasi: run 42636528980 ditolak sebelum job mulai karena
  anggaran GitHub Actions membatasi penggunaan. Setelah batas akun diselesaikan, jalankan
  ulang run tersebut. Pemisahan domain dari ViewModel/repository besar dan reproduksibilitas
  artefak installer bertanda tangan masih pekerjaan lanjutan.
- [ ] Model perlindungan database/backup lokal dan akses file.

Verifikasi source skema 5: 266 pemeriksaan lulus melalui runner PowerShell STA,
termasuk input invalid/overflow, impor negatif, checkout stale, rollback stok/batch,
dua permintaan buka shift serentak, mutasi shift tertutup, dan migrasi backup v4.
Data lama dengan lebih dari satu shift Open ditolak sebelum migrasi; tidak ada shift
yang ditutup atau saldo yang diubah otomatis. Rekonsiliasi pada salinan diperlukan.
Paket installer 1.2.1 dan checksum di atas masih hasil build skema 4; perlu nomor versi
dan build baru sebelum mendistribusikan source skema 5. Database skema 5 tidak dapat
dibuka dengan binary skema 4. Belum ada perubahan pada data toko aktif.

## Penyempurnaan single-store (P1)

PO parsial/cetak/riwayat harga; opname draf/resume/filter/cetak; aturan poin member yang
bisa diatur dan riwayat member; rekening transfer per pembayaran; laporan shift X/Z,
laporan pembelian/member/stok; pagination dan tata letak layar kecil.

## LAN (P2) dan cloud (P3) — belum diimplementasikan

LAN: edisi terpisah untuk 2–5 terminal dengan server ASP.NET Core, klien WPF, role/audit,
shift per terminal, penomoran unik, dan backup server. Putuskan SQLite server vs PostgreSQL,
perilaku ketika LAN putus, offline sementara, serta lisensi. Dokumen desain harus disetujui
sebelum implementasi.

Cloud: API/PostgreSQL multi-tenant, sinkronisasi outbox/queue, dashboard banyak outlet,
konflik stok/harga, role, billing, monitoring, enkripsi, dan rotasi kunci; edisi terpisah.

## Perintah verifikasi

```powershell
dotnet build HeePOS.slnx
# Normal:
dotnet run --project tests/SmokeTest/SmokeTest.csproj
# Host PowerShell 7 STA yang dipakai pada lingkungan pengembangan ini:
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -FromMemory
# Paket + helper; signature dibuat bila kunci tersedia:
powershell -ExecutionPolicy Bypass -File build-installer.ps1
# Simulasi transaksi sederhana, bukan tes seluruh jalur aplikasi atau listrik fisik:
pwsh -File tests/PowerLossTest.ps1
# Uji beban opsional:
dotnet run --project tests/SmokeTest/SmokeTest.csproj -- --perf 10000 50000
```

Jumlah pemeriksaan aktual dicetak runner. Tes memakai direktori sementara, bukan data toko.
SHA256SUMS.txt menunjuk paket terbaru hasil build, tidak memuat checksum historis.

Verifikasi lanjutan settings/backup: 281 pemeriksaan lulus, termasuk kegagalan SQL
pada tengah batch/audit/aktivasi PIN, akses cache serentak, retensi sebelum kuota,
perlindungan recovery point saat backup baru gagal, dan backup berulang tanpa overwrite.
Perubahan ini tetap belum masuk installer kandidat 1.2.1.

Verifikasi TOTP/pagination/pencarian: 309 pemeriksaan fungsional lulus. Uji beban
10.000 produk / 50.000 transaksi lulus, termasuk halaman katalog tengah/filter SQL,
halaman transaksi, laporan, backup besar dan validasi restore. Hasil lokal sebelum
perapian query cursor: katalog 11 ms, filter 13 ms, transaksi 16–24 ms; angka bukan
jaminan untuk perangkat toko. Source tetap skema 5 dan installer belum dibangun ulang.

Verifikasi pemulihan/PO/impor latar: 333 pemeriksaan lulus. Mencakup token bantuan
serentak, izin terenkripsi yang bertahan lintas instance, kedaluwarsa/replay, rollback
setup saat audit gagal, pilihan/duplikat harga PO, retry PO setelah rollback, pembatalan
parsing dan transaksi impor, retry batch serta dispatcher UI yang tetap memproses event.
Runner PowerShell memakai resolver C# agar pemuatan assembly/native aman dari worker
thread. Uji beban ulang 10.000 produk / 50.000 transaksi juga lulus; build seluruh solusi
0 warning/error. Installer kandidat 1.2.1 tetap belum mencakup source skema 5 ini.

Verifikasi penomoran/total nol/backup-laporan latar: 349 pemeriksaan lulus, termasuk
urutan 9999 ke 10000, suffix dengan nol awal/malformed, overflow, invoice serentak unik,
penolakan total nol tanpa mutasi, snapshot laporan saat ada writer lain, pembatalan
setelah staging ekspor, callback backup pada dispatcher dan deduplikasi snapshot.
Uji beban 10.000 produk / 50.000 transaksi lulus: snapshot laporan 365 hari sekitar
950 ms, ekspor 194 ms pada mesin pengujian. Build seluruh solusi 0 warning/error.
Dialog cetak/printer tetap memakai thread UI; saat keluar backup aktif tetap ditunggu.
Installer 1.2.1 belum diperbarui dan masih memakai skema 4.

Verifikasi lokal tombol Tambah/audit/CI: 375 pemeriksaan Release lulus melalui runner
STA FromMemory. Locked restore dan build Release dengan ContinuousIntegrationBuild=true
lulus tanpa warning/error. Uji beban 10.000 produk / 50.000 transaksi juga lulus.
Workflow, SDK pin dan empat dependency lock sudah diperiksa, termasuk locked restore
self-contained win-x64 untuk aplikasi dan mesin restore. Remote CI pada commit 704285b
belum menjalankan satu langkah pun: GitHub melaporkan "The job was not started because
an Actions budget is preventing further use." Run:
https://github.com/herayafpm/heepos/actions/runs/42636528980
Ini hambatan anggaran akun, bukan hasil pengujian runner. CI tidak dinyatakan lulus.
Installer kandidat 1.2.1 belum dibangun ulang.
