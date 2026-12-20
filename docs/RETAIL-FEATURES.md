# Akun operator, label dan harga

Source pengembangan 10 November 2026, skema 9. Installer 1.2.5 tetap skema 7. Fitur belum diuji saat aplikasi berjalan; tidak menggunakan data toko aktif.

## Akun operator

Jika belum ada akun sama sekali, aplikasi meminta pembuatan akun Pemilik saat pertama dibuka; menutup dialog tersebut menutup aplikasi. Akun berikutnya dikelola lewat **Pengaturan → Keamanan → Kelola Akun**. Kata sandi minimal delapan karakter. PIN pemilik lama tetap diminta jika aktif. Akun dapat diubah, dinonaktifkan atau direset sandinya; minimal satu pemilik harus tetap aktif. Setelah pengelolaan akun aplikasi meminta login kembali. Startup berikutnya wajib login. Menutup dialog login menutup aplikasi.

**Ganti Operator** meminta login baru. Selesaikan atau simpan keranjang terlebih dahulu. Akun Kasir dapat mengakses Kasir, Riwayat dan Kas, serta mencetak label lewat menu **Label Harga**; halaman lain tidak ditampilkan pada navigasi kasir. Perubahan produk/harga, retur/void, diskon manual, pengelolaan akun Kasir/promo dan kas masuk/keluar manual memerlukan sesi Pemilik atau Admin. Pengaturan, backup, pembaruan, serta akun Admin hanya untuk Pemilik (satu akun). Untuk memberi diskon sendiri, simpan keranjang lalu berganti operator. Lima kegagalan login mengunci akun dua menit, tersimpan di database; sandi disimpan sebagai hash PBKDF2 dengan salt acak.

Penjualan menyimpan ID/nama operator sebagai snapshot; nama tercetak pada struk baru maupun cetak ulang. Penjualan lama ditandai Belum tercatat. Pembuka shift menggunakan identitas sesi, audit menyertakan nama operator. Shift tetap satu drawer bersama, bukan drawer terpisah per operator. **Kelola Akun → Laporan kasir** menyediakan periode, jumlah transaksi dan penjualan aktif bruto; void dikecualikan dan retur belum dikurangkan. Cetak/PDF tersedia.

## Label harga / barcode

Cari produk (maksimal 100 hasil, persempit pencarian), pilih satuan dasar/tambahan, isi jumlah 1–200 lalu Tambah. Antrean dapat memuat beberapa barang, maksimal 1.000 label. Hapus menghapus baris antrean terpilih.

Pratinjau menggunakan label 62 × 35 mm, tiga kolom dan tujuh baris pada A4, margin 12 mm. Toolbar pratinjau menyediakan cetak/PDF. Gunakan A4 dan skala 100%; sesuaikan dengan media label. Harga yang dicetak adalah harga reguler satuan saat ditambahkan ke antrean, bukan promo. Barcode kosong menghasilkan label harga tanpa barcode; Code 128 menerima maksimal 40 karakter ASCII cetak. Kesesuaian media/printer dan keterbacaan scanner belum diuji.

## Harga grosir / promo

Pemilik membuka menu **Grosir & Promo**. Cari produk, pilih satuan, Tambah aturan: judul, jumlah minimum, harga per satuan, tanggal mulai/berakhir, khusus member opsional dan status aktif. Ubah aturan untuk mengganti atau menonaktifkannya. Satuan aturan yang sudah ada tetap; buat aturan baru bila satuannya berbeda.

Minimum 1 dapat digunakan untuk promo biasa; minimum lebih besar untuk grosir. Tanggal inklusif mengikuti tanggal lokal komputer. Aturan berlaku menurut jumlah pada satu baris/satuan keranjang: 2 dus tidak dihitung sebagai 24 pcs untuk aturan satuan pcs. Harga termurah antara reguler dan seluruh aturan yang berlaku dipilih; aturan tidak ditumpuk. Harga khusus member berlaku ketika member dipilih. Diskon manual pemilik, poin dan pajak mengikuti perhitungan transaksi yang ada.

Kasir menghitung ulang harga saat jumlah/member berubah. Penyimpanan penjualan memvalidasi ulang aturan dalam transaksi database dan menolak harga lama jika aturan berubah atau melewati tanggal berlaku. Muat ulang/perbarui keranjang lalu periksa total sebelum membayar. Harga final disimpan pada item penjualan sehingga perubahan aturan tidak mengubah struk/retur historis.

## Status pengembangan

Migrasi skema 9 ditautkan pada aplikasi dan helper restore, dengan mekanisme backup pra-migrasi yang sudah ada. Binary skema lama tidak dapat membuka skema 9. Kompilasi Release diperiksa; uji otomatis, runtime migrasi/restore, interaksi operator, scanner dan printer ditunda sesuai arahan pengguna. Installer belum dibuat ulang.
