# 15. Fitur Lokal Lanjutan dan Sinkronisasi LAN

[Daftar panduan](README.md) · [Sebelumnya: Backup dan Pembaruan](12-backup-pembaruan.md)

Semua fitur di panduan ini tetap berjalan **lokal tanpa server internet**. Sinkronisasi hanya memakai jaringan lokal toko (LAN/Wi-Fi yang sama) atau folder bersama/USB.

## Voucher, gift card, dan tier member

### Voucher

Buka menu **Promo & Member → Kelola Voucher**. Isi kode, jenis (`nominal` atau `percent`), nilai, minimal belanja, batas diskon persen, kuota pemakaian, periode berlaku, dan opsi khusus member.

Di **Kasir**, ketik kode pada kolom **VOUCHER (OPSIONAL)**. Pesan di bawahnya menampilkan potongan yang didapat atau alasan voucher ditolak. Voucher dipotong setelah diskon transaksi, potongan poin, dan diskon tier, lalu pajak dihitung dari nilai setelah potongan. Kuota berkurang saat transaksi disimpan.

### Gift card

Buka **Promo & Member → Kelola Gift Card** untuk membuat kartu dengan saldo awal, top up, menyesuaikan saldo, menonaktifkan, atau melihat riwayat. Di **Kasir**, pilih metode pembayaran **Gift Card** lalu masukkan kode kartu. Saldo harus mencukupi total transaksi; untuk pembayaran sebagian gunakan **Bayar terpisah** dengan metode lain. Pembatalan (void) mengembalikan saldo penuh ke kartu, dan retur mengembalikan porsi refund ke kartu yang sama.

### Tier member

Buka **Promo & Member → Kelola Tier Member**. Tier dipilih otomatis dari total belanja member (tier dengan minimal belanja tertinggi yang terpenuhi). Contoh bawaan: Reguler, Silver (≥ Rp1.000.000, diskon 2%, poin ×1,1), Gold (≥ Rp5.000.000, diskon 5%, poin ×1,2), dan Platinum (≥ Rp15.000.000, diskon 8%, poin ×1,5). Nama tier tercantum pada ringkasan member di kasir.

## Lokasi stok, transfer, dan pemasok

Menu **Lokasi Stok** menyediakan:

- **Kelola Lokasi** — tambah gudang/toko lain. **Toko Utama** adalah lokasi default; stok produk utama selalu mencerminkan lokasi ini.
- **Transfer Stok** — pindahkan sejumlah stok dari lokasi asal ke tujuan dalam satu transaksi. Stok asal dicek agar tidak negatif; nomor transfer berawalan `TRF-` tercatat di riwayat.
- **Pemasok per Produk** — petakan produk ke pemasok dengan SKU, harga beli per satuan dasar, lead time, dan tanda pemasok utama. Penerimaan PO otomatis memperbarui harga terakhir pemasok. Daftar diurutkan dengan pemasok utama di atas sehingga mudah membandingkan harga.

Batch kedaluwarsa saat ini dikelola pada lokasi utama. Stok non-utama dicatat per lokasi pada tabel stok lokasi.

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

- **Folder backup tambahan** (satu folder per baris, mis. flashdisk atau network share). **Backup & Salin ke Semua** membuat backup terenkripsi lalu menyalin ke setiap folder dan memverifikasi SHA-256. Folder yang tidak tersedia dilaporkan gagal tanpa membatalkan salinan lain.
- **Ekspor/Impor Paket Sync** (`.heeposync`) — paket master data (produk, member, pemasok, voucher, gift card) terenkripsi dengan kunci backup lokal. Impor bersifat idempoten berdasarkan kode/barcode.
- **Impor Member / Pemasok / Satuan Produk (Excel)** — unduh template dari dialog, isi, lalu impor. Produk lama hanya diperbarui data utamanya.
- **Ekspor CSV Akuntansi** — lima file CSV (penjualan, pembayaran, pembelian, biaya, kas) untuk 30 hari terakhir ke folder pilihan.

## Sinkronisasi LAN (local-first)

Buka menu **Sinkronisasi**. Ada tiga mode:

1. **Mandiri** — hanya database lokal (perilaku lama).
2. **Host LAN** — komputer ini menjadi pusat data lokal. Klik **Mulai / Ulangi Host** (port bawaan `47777`). Aplikasi menampilkan kode pasangan dan alamat IP LAN. Izinkan port tersebut di Windows Firewall untuk jaringan **privat**.
3. **Terminal LAN** — masukkan alamat host (mis. `192.168.1.10:47777`) dan kode pasangan yang sama. Terminal tetap dapat menjual saat host/ jaringan tidak tersedia: transaksi tersimpan di database lokal dan antre di outbox. Saat terhubung, penjualan dikirim otomatis dan katalog produk, satuan, member, voucher, gift card, serta lokasi ditarik dari host setiap 3 detik. Tombol **Sinkronkan Sekarang** dan **Tes Koneksi Host** tersedia untuk pemeriksaan manual.

Komunikasi memakai TCP dengan bingkai JSON terenkripsi **AES-256-GCM**; kunci diturunkan dari kode pasangan host memakai PBKDF2-SHA256. Perangkat terminal dipasangkan sekali dan mendapat token acak yang disimpan hash-nya di host. Penjualan bersifat idempoten berdasarkan `sync_uuid`, sehingga pengiriman ulang tidak menggandakan transaksi. Data master berarah host → terminal; terminal tidak mengirim perubahan produk/member. Stok host dapat menjadi negatif bila terminal menjual melebihi stok host saat offline; lakukan opname untuk rekonsiliasi. Buka kas (shift) dan laporan kas tetap per komputer.

### Batasan tahap ini

- Sinkronisasi mencakup penjualan dan katalog master; perubahan stok non-utama, transfer stok, dan data pembelian dibuat di host.
- Tidak ada enkripsi transport TLS berbasis sertifikat; keamanan berasal dari kode pasangan dan AES-GCM. Gunakan jaringan toko yang tepercaya dan jaga kerahasiaan kode pasangan.
- Bila kuota voucher, saldo gift card, atau aturan tier berubah di host sebelum terminal sempat sinkron, penjualan terminal dapat tertahan di outbox dengan pesan kesalahan. Periksa status sinkronisasi dan selesaikan transaksi tersebut (void/ulang) atau samakan data sebelum melanjutkan.
- Uji lapangan multi-PC dengan firewall dan perangkat toko nyata tetap perlu dilakukan sebelum operasional penuh.
