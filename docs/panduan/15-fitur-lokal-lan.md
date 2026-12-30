# 15. Fitur Lokal Lanjutan dan Sinkronisasi LAN

[Daftar panduan](README.md) · [Sebelumnya: Backup dan Pembaruan](12-backup-pembaruan.md)

Semua fitur di panduan ini tetap berjalan **lokal tanpa server internet**. Sinkronisasi hanya memakai jaringan lokal toko (LAN/Wi-Fi yang sama) atau folder bersama/USB.

## Voucher, gift card, dan tier member

### Voucher

Buka menu **Promo & Member → Kelola Voucher**. Isi kode, jenis (`nominal` atau `percent`), nilai, minimal belanja, batas diskon persen, kuota pemakaian, periode berlaku, dan opsi khusus member.

Di **Kasir**, ketik kode pada kolom **VOUCHER (OPSIONAL)**. Pesan di bawahnya menampilkan potongan yang didapat atau alasan voucher ditolak. Voucher dipotong setelah diskon transaksi, potongan poin, dan diskon tier, lalu pajak dihitung dari nilai setelah potongan. Kuota berkurang saat transaksi disimpan.

### Gift card

Buka **Promo & Member → Kelola Gift Card** untuk membuat kartu dengan saldo awal, top up, menyesuaikan saldo, menonaktifkan, atau melihat riwayat. Di **Kasir**, pilih metode pembayaran **Gift Card** lalu masukkan kode kartu. Saldo harus mencukupi total transaksi; untuk pembayaran sebagian gunakan **Bayar terpisah** dengan metode lain. Pembatalan (void) mengembalikan saldo penuh ke kartu, dan retur mengembalikan porsi refund ke kartu yang sama.

### Bundle / buy X get Y

Buka **Promo & Member → Kelola Bundle / Buy X Get Y**. Tentukan produk yang dibeli, jumlahnya, produk gratis/diskon, jumlahnya, persentase diskon (100% = gratis penuh), dan periode. Promo dihitung otomatis di kasir pada satuan dasar bila isi keranjang memenuhi syarat, tampil sebagai baris promo di ringkasan, dan tervalidasi ulang saat transaksi disimpan. Promo dihitung sebelum voucher dan pajak. Contoh: beli 2 A gratis 1 B, atau beli 2 A gratis 1 A (produk sama).

### Tier member

Buka **Promo & Member → Kelola Tier Member**. Tier dipilih otomatis dari total belanja member (tier dengan minimal belanja tertinggi yang terpenuhi). Contoh bawaan: Reguler, Silver (≥ Rp1.000.000, diskon 2%, poin ×1,1), Gold (≥ Rp5.000.000, diskon 5%, poin ×1,2), dan Platinum (≥ Rp15.000.000, diskon 8%, poin ×1,5). Nama tier tercantum pada ringkasan member di kasir.

## Lokasi stok, transfer, dan pemasok

Menu **Lokasi Stok** menyediakan:

- **Kelola Lokasi** — tambah outlet atau gudang (pilih jenis **outlet**/**gudang**). **Toko Utama** adalah lokasi default; stok produk utama selalu mencerminkan lokasi ini.
- **Transfer Stok** — pindahkan sejumlah stok dari lokasi asal ke tujuan dalam satu transaksi. Stok asal dicek agar tidak negatif; nomor transfer berawalan `TRF-` tercatat di riwayat.
- **Pemasok per Produk** — petakan produk ke pemasok dengan SKU, harga beli per satuan dasar, lead time, dan tanda pemasok utama. Penerimaan PO otomatis memperbarui harga terakhir pemasok. Daftar diurutkan dengan pemasok utama di atas sehingga mudah membandingkan harga.
- **Laporan Nilai & Selisih Lokasi** — menampilkan jumlah produk, total unit, nilai stok (stok × harga beli), stok menipis, transfer bersih, dan selisih per outlet/gudang. Selisih outlet utama = jumlah |stok lokasi utama − stok produk|; selisih lokasi lain = stok saat ini − transfer bersih.

Batch kedaluwarsa saat ini dikelola pada lokasi utama. Stok non-utama dicatat per lokasi pada tabel stok lokasi.

## Outlet / toko dan laporan konsolidasi

Di **Lokasi Stok → Kelola Outlet & Outlet Aktif**, tambah outlet/cabang, ubah identitasnya, dan pilih **Jadikan Outlet Aktif**. Penjualan, shift kas, biaya operasional, dan pembelian baru otomatis ditandai outlet aktif; data lama masuk ke outlet pusat (`PUSAT`). **Laporan per Outlet** menampilkan transaksi, omzet, laba kotor, penjualan tunai, biaya, dan kas shift terbuka per outlet untuk 30 hari terakhir. Daftar outlet ikut ditarik terminal dari host saat sinkronisasi katalog.

### Host multi-outlet: database terpisah per toko

Satu PC host dapat melayani banyak outlet dengan **database SQLCipher masing-masing**:

1. Di host, buka **Lokasi Stok → Kelola Outlet & Outlet Aktif**, tambah outlet, lalu pilih outlet dan klik **Buat Database Terpisah**. Database dibuat di folder data host `outlets/<KODE>/pos.db` dan disalin master awalnya (produk, satuan, batch, member, pemasok, voucher, gift card, aturan harga) dari database pusat; identitas toko mengikuti outlet.
2. Di terminal, isi **Kode outlet di host** (mis. `CABANG2`; kosong = outlet aktif perangkat) di halaman **Sinkronisasi**. Host merutekan sinkronisasi terminal ke database outlet tersebut; pairing/token dan data penjualan/shift/master/pemasok tersimpan di database outlet itu, terpisah dari outlet pusat. Untuk otorisasi dan enkripsi tambahan per outlet, isi **Rahasia per outlet** di host dengan format `KODE=RAHASIA` (satu atau lebih, dipisahkan `;`, rahasia minimal 8 karakter) dan isi **Rahasia outlet** yang sama di terminal; permintaan sinkronisasi untuk outlet tersebut ditolak bila rahasia tidak cocok dan bingkai LAN outlet memakai kunci sesi terpisah yang diturunkan dari kode pasangan + kode outlet + rahasia outlet.
3. Dasbor web host dapat membuka outlet tertentu dengan `http://<IP-host>:<port>/?code=<kode>&outlet=<KODE>` (HTTPS jika diaktifkan).
4. **Laporan per Outlet** di host mengonsolidasikan outlet pusat dan seluruh outlet aktif yang memiliki database terpisah (dibaca read-only) untuk 30 hari terakhir, termasuk total omzet, laba kotor, biaya, penjualan tunai, dan kas shift terbuka; database outlet yang hilang/rusak dilaporkan `GAGAL` per baris tanpa membatalkan baris lain. Backup/restore tetap dilakukan per database; `Data & Ekspor` dapat menyalin backup berhasil secara otomatis ke folder tujuan tambahan.

## Kedaluwarsa dan markdown otomatis

Menu **Kedaluwarsa** menampilkan batch yang kedaluwarsa dalam 60 hari beserta saran harga markdown. Atur aturan H- (misalnya H-3 diskon 10%, H-1 diskon 25%) lewat **Aturan Markdown**. Bila beberapa aturan cocok, diskon terbesar yang dipakai.

**Terapkan Markdown Sekarang** membuat aturan harga sementara per batch yang dibaca kasir sampai tanggal kedaluwarsa. Aplikasi juga menjalankan penerapan otomatis saat dibuka. Markdown tidak mengubah harga dasar produk dan otomatis nonaktif saat batch habis atau kedaluwarsa.

## Kas: hitung pecahan, tutup buta, dan serah terima

Di menu **Kas**:

- **Hitung Buta (Tutup)** menampilkan daftar pecahan uang. Kasir menghitung uang fisik tanpa melihat angka kas seharusnya; sistem baru menghitung selisih setelah nominal disimpan.
- **Serah Terima Shift** mencatat operator penerima, menutup shift lama dengan uang fisik terhitung, lalu membuka shift baru atas nama operator penerima dengan kas awal sebesar hasil hitungan.
- **Selisih per Operator** menampilkan ringkasan 30 hari: jumlah shift, total selisih, jumlah shift kurang/lebih, penjualan, dan penjualan tunai per operator.

## Struk digital tanpa server

Di dialog **Pembayaran Berhasil**, tombol **WhatsApp** dan **Email** menyimpan PDF struk ke folder `Struk` di folder data HeePOS lalu membuka tautan `wa.me` atau `mailto` berisi ringkasan struk dan lokasi file PDF. Nomor/email diambil dari member terpilih bila ada, atau diminta saat itu. Aplikasi tidak mengirim pesan otomatis dan tautan tidak dapat melampirkan PDF; lampirkan file PDF secara manual bila diperlukan.

## Data & Ekspor

Menu **Data & Ekspor** menyediakan:

- **Folder backup tambahan** (satu folder per baris, mis. flashdisk atau network share). **Backup & Salin ke Semua** membuat backup terenkripsi lalu menyalin ke setiap folder dan memverifikasi SHA-256. Centang **Salin otomatis backup terbaru ke semua folder tujuan** agar setiap backup terjadwal/manual yang berhasil langsung disalin ke semua tujuan; status terakhir per tujuan (`OK`/`GAGAL` beserta waktu dan pesan) disimpan dan dapat dilihat di halaman ini maupun **Pengaturan → Backup**. Folder yang tidak tersedia dilaporkan gagal tanpa membatalkan backup lokal atau salinan lain; salin otomatis dapat dinonaktifkan.
- **Ekspor/Impor Paket Sync** (`.heeposync`) — paket master data (produk, member, pemasok, voucher, gift card) terenkripsi dengan kunci backup lokal. Impor bersifat idempoten berdasarkan kode/barcode. **Ekspor Paket Delta (7 hari)** hanya menyertakan data yang `updated_at`-nya dalam 7 hari terakhir.
- **Impor Member / Pemasok / Satuan Produk (Excel)** — unduh template dari dialog, isi, lalu impor. Produk lama hanya diperbarui data utamanya.
- **Template & Impor Katalog (Excel)** — template multi-sheet **Produk** + **Satuan**; impor katalog memproses sheet Produk terlebih dahulu lalu Satuan sekaligus.
- **Ekspor Riwayat Penjualan (Excel)** — workbook berisi sheet **Penjualan**, **Item**, dan **Pembayaran** untuk 30 hari terakhir.
- **Ekspor CSV Akuntansi** — lima file CSV (penjualan, pembayaran, pembelian, biaya, kas) untuk 30 hari terakhir ke folder pilihan.
- **Ekspor Jurnal Umum (CSV)** — file `jurnal_umum.csv` berisi akun Kas/Bank/QRIS/Kasbon/Gift Card, Diskon Penjualan, HPP, Persediaan, Penjualan, Retur Penjualan, Biaya per kategori, Pembelian/Persediaan, Utang Pemasok, dan pembayaran pemasok. Total debit selalu sama dengan total kredit; ekspor dibatalkan bila tidak seimbang.
- **Ekspor Jurnal Format Import Akuntansi** — file `jurnal_import_akuntansi.csv` dengan kolom `Tanggal, NoBukti, KodeAkun, NamaAkun, Debit, Kredit, Keterangan` (kode akun bawaan seperti 1-1100 Kas, 1-1300 Piutang Kasbon, 1-1400 Persediaan, 2-1100 Utang Pemasok, 4-1000 Penjualan, 4-1100 Diskon, 5-1000 HPP, 6-1000 Biaya) untuk diimpor ke software pembukuan lain.

## Sinkronisasi LAN (local-first)

Buka menu **Sinkronisasi**. Ada tiga mode:

1. **Mandiri** — hanya database lokal (perilaku lama).
2. **Host LAN** — komputer ini menjadi pusat data lokal. Klik **Mulai / Ulangi Host** (port bawaan `47777`). Aplikasi menampilkan kode pasangan dan alamat IP LAN. Izinkan port tersebut di Windows Firewall untuk jaringan **privat**.
3. **Terminal LAN** — masukkan alamat host (mis. `192.168.1.10:47777`) dan kode pasangan yang sama. Terminal tetap dapat menjual saat host/jaringan tidak tersedia: transaksi, shift kas, perubahan produk, dan transfer stok tersimpan di database lokal dan antre di outbox. Saat terhubung, antrean dikirim otomatis dan katalog produk, satuan, member, voucher, gift card, serta lokasi ditarik dari host setiap 3 detik. Tombol **Sinkronkan Sekarang** dan **Tes Koneksi Host** tersedia untuk pemeriksaan manual. Status singkat sinkronisasi tampil di bawah versi aplikasi pada sidebar.

**Dasbor web pemilik:** di host, centang **Aktifkan dasbor web pemilik** (port bawaan `47778`, harus berbeda dari port host). Buka `http://<IP-host>:<port-dasbor>/?code=<kode-pasangan>` dari ponsel di Wi-Fi yang sama untuk melihat ringkasan penjualan hari ini, stok menipis, batch kedaluwarsa, shift terbuka, dan transaksi terbaru. Dasbor hanya-baca dan memerlukan kode pasangan. Centang **Gunakan HTTPS/TLS untuk dasbor web** untuk mengaktifkan HTTPS dengan sertifikat self-signed (browser akan memberi peringatan sertifikat sampai dipercaya).

**TLS LAN:** centang **Gunakan TLS bersertifikat untuk koneksi LAN** di host dan terminal. Aplikasi membuat sertifikat self-signed per pengguna Windows (`CN=HeePOS LAN`) di certificate store `CurrentUser\My`. Terminal mem-pin fingerprint sertifikat host pada pairing pertama dan menolak host dengan fingerprint berbeda; fingerprint host tampil di halaman Sinkronisasi. Tombol **Rotasi Sertifikat TLS Host** membuat sertifikat baru; setelah itu tekan **Hapus Pin Sertifikat Host** di setiap terminal (atau pasangkan ulang) agar terminal mempelajari fingerprint baru.

**Kode pasangan dan perlindungan percobaan:** host baru membuat kode pasangan acak 12 karakter (sekitar 60 bit). Kode buatan pengguna minimal 8 karakter untuk kode baru. Mode ketat (`sync.require_strong_pair_code`, aktif secara bawaan) menolak kode lama 4-7 karakter; host memigrasikan kode lama ke kode acak 12 karakter saat dijalankan sehingga terminal perlu memasukkan kode baru dari host, dan mode ketat dapat dinonaktifkan sementara untuk kompatibilitas. Host menahan percobaan kode pasangan salah, rahasia outlet salah, dan token perangkat salah setelah 5 kegagalan dalam 5 menit dengan backoff eksponensial (30 detik bertambah hingga 15 menit per alamat IP/perangkat); dasbor web juga membatasi percobaan kode salah. Permintaan `sync` dengan `RequestId` dan payload identik dalam jendela 10 menit dikembalikan dari cache jawaban tanpa mengulang efek samping.

Komunikasi memakai TCP dengan bingkai JSON terenkripsi **AES-256-GCM**; kunci diturunkan dari kode pasangan host memakai PBKDF2-SHA256. Perangkat terminal dipasangkan sekali dan mendapat token acak yang disimpan hash-nya di host. Pengiriman bersifat idempoten berdasarkan `sync_uuid`, sehingga pengiriman ulang tidak menggandakan transaksi/shift/transfer.

Yang disinkronkan:

- **Penjualan terminal → host**, tertaut ke shift kas asal.
- **Shift kas terminal → host**: buka/tutup/serah terima, mutasi kas, dan hitung pecahan; laporan kas host dapat menampilkan shift terminal.
- **Perubahan master produk terminal → host**: nama, kategori, satuan, harga, atribut aktif/favorit. Konflik memakai *last-write-wins* berdasarkan `updated_at`; stok host tetap otoritatif dan tidak ditimpa.
- **Member, voucher, gift card terminal → host**: profil member dan batas kasbon, metadata/kuota voucher (pemakaian voucher dihitung host dari penjualan sinkron), mutasi gift card (pembuatan, top up, penyesuaian, refund void/retur, status aktif) sebagai operasi delta idempoten yang dijumlahkan host dan dicatat konfliknya bila saldo tidak cukup, serta retur/void penjualan sebagai operasi penyesuaian idempoten (status void, stok/batch, catatan retur); konflik master lain memakai *last-write-wins* berbasis `updated_at`. Pembayaran gift card pada penjualan tetap divalidasi dan dipotong di host saat penjualan diterapkan; di mode Terminal pembayaran gift card secara bawaan menolak saat host tidak terhubung (`sync.gift_card_require_online`).
- **Pembelian/PO terminal → host**: pemasok, item, status, dan jumlah diterima; penerimaan barang dari terminal menambah stok dan memperbarui harga rata-rata host secara idempoten (penerimaan ulang tidak menggandakan stok).
- **Faktur, pembayaran, retur & refund utang pemasok terminal → host**: faktur (termasuk saldo awal), pembayaran tunai/transfer, retur barang, dan refund pemasok tercatat di host secara idempoten; transaksi terminal ini tidak mengubah laci kas host.
- **Transfer stok terminal → host**: mengurangi stok lokasi asal dan menambah lokasi tujuan di host (gagal/tertahan di outbox bila stok host tidak cukup).
- **Katalog host → terminal**: produk, satuan, member, voucher, gift card, lokasi, dan outlet.

### Batasan tahap ini

- Konflik master tetap dideteksi dengan *last-write-wins* berbasis `updated_at`; perubahan yang kalah masuk antrean **Sinkronisasi → Riwayat Konflik Sinkronisasi** dan dapat diselesaikan manual: **Terapkan Data Terminal** (paksa) atau **Pertahankan Data Host**. Pastikan jam komputer host/terminal relatif sinkron.
- Retur barang dari terminal disinkronkan sebagai nilai finansial (tanpa merinci item batch di host).
- Laporan konsolidasi lintas database outlet hanya mencakup outlet aktif yang terdaftar di host dan membaca database outlet terpisah secara read-only; database outlet yang sedang dipakai proses lain atau tidak tersedia dilaporkan `GAGAL` pada barisnya. Backup/restore tetap per database outlet.
- TLS memakai sertifikat self-signed (bukan sertifikat CA publik) dan bukan enkripsi ganda dengan TLS untuk frame LAN—frame LAN tetap memakai AES-256-GCM di atas TLS. Dasbor HTTPS juga self-signed. Gunakan jaringan toko tepercaya dan jaga kerahasiaan kode pasangan.
- Bila kuota voucher, saldo gift card, atau aturan tier berubah di host sebelum terminal sempat sinkron, penjualan terminal dapat tertahan di outbox dengan pesan kesalahan. Periksa status sinkronisasi dan selesaikan transaksi tersebut (void/ulang) atau samakan data sebelum melanjutkan.
- Uji lapangan multi-PC dengan firewall dan perangkat toko nyata tetap perlu dilakukan sebelum operasional penuh.
