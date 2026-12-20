# 4. Produk

[Daftar panduan](README.md) · [Sebelumnya](03-kasir.md) · [Berikutnya: Stok dan opname](05-stok-opname.md)

![Daftar produk](../images/produk.png)

Cari berdasarkan nama, barcode, atau kategori. Centang **Tampilkan nonaktif** untuk melihat barang yang disembunyikan. Warna merah berarti stok sudah menyentuh batas minimum.

## Menambah dan mengubah produk

Klik **Tambah Produk** atau pilih barang lalu **Ubah Produk**.

![Ubah produk](../images/produk-ubah.png)

| Kolom | Keterangan |
| --- | --- |
| Barcode | Scan, ketik, atau klik **Buat** |
| PLU timbangan | Hanya untuk barang yang ditimbang |
| Satuan dasar | Satuan hitungan stok, misalnya pcs |
| Harga beli, Harga jual | Rupiah |
| Stok awal | Hanya untuk produk baru. Setelahnya ubah lewat [Stok](05-stok-opname.md) |
| Stok minimum | Batas peringatan |
| Lacak tanggal kedaluwarsa per batch | Untuk barang yang bisa kedaluwarsa |
| Tampilkan sebagai tombol cepat di Kasir | Memasang produk sebagai [tombol favorit](03-kasir.md#memasukkan-barang) |
| Jasa / tanpa stok | Untuk fotokopi, ongkir, pulsa manual: tidak ada stok, stok minimum, atau kedaluwarsa, dan stok masuk ditolak. Produk yang masih punya stok harus dikosongkan dulu lewat Koreksi Stok |

Klik **Simpan Produk** (gulir ke bawah bila tombol belum terlihat). Produk yang tidak dijual lagi cukup di-**Aktifkan / Nonaktifkan**.

## Kategori

Di formulir produk, pilih kategori dari daftar atau ketik sendiri. Tombol **×** di ujung isian mengosongkannya kembali.

Klik **Kategori** untuk tambah, ubah, atau hapus. Kategori hanya bisa dihapus bila tidak dipakai produk.

![Kategori](../images/produk-kategori.png)

## Satuan tambahan

Dari **Ubah Produk → Kelola satuan dan barcode tambahan**, buat misalnya "dus isi 24" dengan barcode dan harga sendiri. Stok tetap dihitung dalam satuan dasar.

![Kelola satuan](../images/produk-satuan-kelola.png)

## Harga grosir dan promo

Buka menu **Grosir & Promo** (Pemilik dan Admin). Atur per satuan: jumlah minimum, rentang tanggal, dan opsi khusus member. Bila beberapa aturan cocok, dipakai yang termurah; potongan tidak dijumlahkan.

![Harga grosir](../images/produk-harga-grosir.png)

## Label harga dan barcode

Buka menu **Label Harga**, lalu di kotak **Produk** ketik nama atau barcode dan pilih dari daftar (atau tekan Enter). Ukuran 62×35 mm, susunan 3×7 pada A4, 1–200 per barang, maksimal 1000 label sekali cetak. Cetak pada skala **100%**.

![Label](../images/produk-label.png)

## Riwayat harga

Pilih barang → **Riwayat Harga** untuk melihat perubahan harga beli dan harga jual.

![Riwayat harga](../images/produk-riwayat-harga.png)

## Impor dari Excel

1. Klik **Template Excel** dan isi berkasnya.
2. Klik **Impor Excel**.

| Kolom | Wajib | Isi |
| --- | :-: | --- |
| `Barcode` | ✔ | |
| `Nama` | ✔ | |
| `HargaJual` | ✔ | angka |
| `Kategori`, `Satuan` | | |
| `HargaBeli`, `Stok`, `StokMinimum` | | angka |
| `LacakKadaluwarsa` | | `Ya` atau `Tidak` |
| `PLU` | | barang timbangan |

Baris berawalan `#` diabaikan. Untuk produk yang sudah ada, **stok tidak diubah**. Impor dapat dibatalkan sebelum selesai.

## Barcode timbangan

Untuk label timbangan EAN-13 (prefix + PLU + nilai 5 digit + digit cek):

1. Aktifkan di [Pengaturan → Toko](11-pengaturan.md#toko) dan pilih mode **Harga (Rp)** atau **Berat (gram)**.
2. Isi **PLU timbangan** pada produk.
3. Scan label di kasir; tiap label menjadi satu baris.

Pada mode berat, harga bisa per gram atau per kg. Harga beli tetap dicatat per gram.
