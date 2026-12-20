# 5. Stok dan opname

[Daftar panduan](README.md) · [Sebelumnya](04-produk.md) · [Berikutnya: Pembelian](06-pembelian.md)

## Stok

![Stok](../images/stok.png)

Halaman ini berisi **Daftar Stok** dan **Segera Kedaluwarsa** (batch yang kedaluwarsa dalam 30 hari). Untuk mengurus satu barang, pilih barang lalu klik **Kelola Stok** (atau klik dua kali / tekan Enter). Jendela **Kelola Stok** berisi tombol tindakan, tab **Batch** (asal stok per batch), dan tab **Riwayat** (pergerakan stok). Penjualan otomatis mengambil batch yang paling cepat kedaluwarsa.

![Kelola stok](../images/stok-detail.png)

### Stok masuk

Pilih barang → **Kelola Stok** → **Stok Masuk**. Isi jumlah, harga beli per satuan, pemasok, tanggal kedaluwarsa (opsional), dan catatan.

![Stok masuk](../images/stok-masuk.png)

### Koreksi stok

Pilih barang → **Kelola Stok** → **Koreksi Stok**. Isi **stok fisik hasil hitung** dan alasan (wajib).

![Koreksi stok](../images/stok-koreksi.png)

### Catat kerugian

Untuk barang rusak, hilang, atau kedaluwarsa: di jendela **Kelola Stok** klik **Catat Kerugian**, pilih batch, jenis, jumlah, dan alasan. Stok berkurang tanpa mengubah kas. Catatan ini permanen.

![Catat kerugian](../images/stok-kerugian.png)

**Riwayat Kerugian** menampilkan laporan per rentang tanggal dan bisa dicetak.

![Riwayat kerugian](../images/stok-riwayat-kerugian.png)

## Stok opname

Opname adalah hitung fisik untuk mencocokkan rak dengan sistem.

![Daftar opname](../images/opname.png)

1. Klik **Mulai Opname**.
2. Cari barang, isi jumlah fisik. **Kosong** berarti belum dihitung; **0** berarti stoknya memang habis.
3. Klik **Simpan Draf** bila belum selesai (stok belum berubah), lalu nanti **Lanjutkan Draf**.
4. Klik **Selesaikan** untuk menyesuaikan stok.

![Hitung opname](../images/opname-hitung.png)

Bila stok berubah sejak dihitung (misalnya ada penjualan), penyelesaian ditolak. Klik **Hitung Ulang** dan hitung kembali. Hasil opname bisa dilihat, dicetak, atau disimpan sebagai PDF.
