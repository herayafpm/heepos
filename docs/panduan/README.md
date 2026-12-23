# Panduan Pengguna HeePOS

Panduan pemakaian HeePOS 1.11.0 untuk pemilik toko dan kasir. Semua gambar memakai **data contoh** (toko fiktif).

![Beranda HeePOS](../images/beranda.png)

## Daftar isi

| No | Panduan | Isi |
| --- | --- | --- |
| 1 | [Instalasi dan langkah pertama](01-instalasi.md) | Pasang aplikasi, buat akun, siapkan toko |
| 2 | [Akun dan keamanan](02-akun-keamanan.md) | Pemilik, kasir, PIN, authenticator |
| 3 | [Kasir](03-kasir.md) | Scan, diskon, member, pembayaran, struk, pintasan |
| 4 | [Produk](04-produk.md) | Barang, kategori, satuan, label, grosir, Excel, timbangan |
| 5 | [Stok dan opname](05-stok-opname.md) | Stok masuk, koreksi, kerugian, hitung fisik |
| 6 | [Pembelian](06-pembelian.md) | Pemasok, purchase order, penerimaan, utang, retur |
| 7 | [Member, poin, kasbon](07-member-kasbon.md) | Pelanggan, poin, piutang |
| 8 | [Kas](08-kas.md) | Buka dan tutup shift, kas masuk/keluar |
| 9 | [Riwayat dan retur](09-riwayat-retur.md) | Cetak ulang, retur, pembatalan |
| 10 | [Laporan dan biaya](10-laporan.md) | Penjualan, laba, biaya operasional |
| 11 | [Pengaturan](11-pengaturan.md) | Toko, pajak, struk, pembayaran, QRIS |
| 12 | [Backup, pemulihan, pembaruan](12-backup-pembaruan.md) | Melindungi data dan memperbarui aplikasi |
| 13 | [Pemecahan masalah](13-pemecahan-masalah.md) | Pesan yang sering muncul dan solusinya |
| 14 | [Peringatan SmartScreen](14-peringatan-smartscreen.md) | Melanjutkan pemasangan saat Windows memperingatkan |
| 15 | [Fitur lokal lanjutan dan sinkronisasi LAN](15-fitur-lokal-lan.md) | Voucher/gift card/tier, multi-lokasi, markdown, kas buta, struk digital, backup multi-tujuan, impor/ekspor, host LAN |

## Menu dan hak akses

| Menu | Fungsi | Pemilik | Admin | Kasir |
| --- | --- | :-: | :-: | :-: |
| Beranda | Ringkasan toko hari ini | ✔ | ✔ | |
| Kasir | Scan, hitung, dan bayar | ✔ | ✔ | ✔ |
| Label Harga | Cetak label harga dan barcode | ✔ | ✔ | ✔ |
| Produk | Kelola barang dan harga | ✔ | ✔ | |
| Grosir & Promo | Harga grosir dan promo | ✔ | ✔ | |
| Stok | Stok masuk dan koreksi | ✔ | ✔ | |
| Pembelian | Pemasok dan purchase order | ✔ | ✔ | |
| Opname | Hitung stok fisik | ✔ | ✔ | |
| Member | Pelanggan dan poin | ✔ | ✔ | |
| Riwayat | Transaksi dan retur | ✔ | ✔ | ✔ |
| Laporan | Penjualan dan laba | ✔ | ✔ | |
| Kas | Buka, tutup, hitung pecahan, serah terima, selisih kas | ✔ | ✔ | ✔ |
| Promo & Member | Voucher, gift card, tier member | ✔ | ✔ | |
| Lokasi Stok | Transfer stok dan harga pemasok | ✔ | ✔ | |
| Kedaluwarsa | Peringatan batch dan markdown | ✔ | ✔ | |
| Data & Ekspor | Backup multi-tujuan, impor/ekspor, paket sync | ✔ | ✔ | |
| Sinkronisasi | Host LAN dan terminal local-first | ✔ | ✔ | |
| Pengaturan | Toko, pajak, QRIS, backup | ✔ | Akun saja | |

## Beranda

Beranda menampilkan penjualan dan laba kotor hari ini, hal yang perlu perhatian (stok menipis, kedaluwarsa, utang pemasok, kas shift), serta grafik penjualan 7 hari. Klik **Muat Ulang** untuk menyegarkan angka.

[Kembali ke README utama](../../README.md)
