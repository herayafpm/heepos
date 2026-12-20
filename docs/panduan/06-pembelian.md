# 6. Pembelian dan pemasok

[Daftar panduan](README.md) · [Sebelumnya](05-stok-opname.md) · [Berikutnya: Member dan kasbon](07-member-kasbon.md)

## Pemasok

![Pemasok](../images/pembelian-pemasok.png)

Klik **Pemasok Baru** atau **Ubah Pemasok**.

![Pemasok baru](../images/pembelian-pemasok-baru.png)

## Purchase Order (PO)

![Daftar PO](../images/pembelian-po.png)

Alur status: **Draf → Dipesan → Diterima sebagian → Diterima** (atau **Dibatalkan**).

1. Klik **PO Baru**, pilih pemasok dan tanggal.
2. Ketik nama atau barcode di kotak **Cari barang**, pilih dari daftar (atau tekan Enter), isi qty dan harga beli, klik **Tambah**.
3. Klik **Simpan PO**.
4. Pilih PO → **Lihat Detail PO** (atau klik dua kali / tekan Enter).
5. **Cetak PO** / **PDF PO** untuk dikirim ke pemasok.
6. Klik **Tandai Dipesan** setelah dipesan.

![PO baru](../images/pembelian-po-baru.png)

![Detail PO](../images/pembelian-po-detail.png)

## Menerima barang

Pilih PO → **Lihat Detail PO** → **Terima**. Isi jumlah yang benar-benar datang (0 dilewati), tanggal kedaluwarsa (opsional, `yyyy-MM-dd`), nomor faktur pemasok, dan jatuh tempo. Klik **Simpan Penerimaan**.

![Terima barang](../images/pembelian-terima.png)

Stok dan harga beli rata-rata diperbarui, dan tagihan pemasok dibuat. PO yang sudah diterima sebagian tidak bisa diubah atau dibatalkan.

## Utang dan retur pemasok

Klik **Utang & Retur Pemasok**.

![Utang dan retur](../images/pembelian-utang-retur.png)

| Tombol | Fungsi |
| --- | --- |
| **Saldo awal / faktur lain** | Catat utang di luar PO |
| **Bayar / cicil** | Bayar tagihan |
| **Retur barang** | Kembalikan barang ke pemasok |
| **Terima refund** | Catat uang kembali dari pemasok |
| **Rincian / cetak** | Detail satu tagihan |

## Saran belanja ulang

Klik **Saran Belanja Ulang** untuk daftar barang yang perlu dipesan.

![Saran belanja](../images/pembelian-saran-belanja.png)

Saran = (stok minimum × pengali) − stok sekarang − jumlah di PO terbuka. Pengali 1–10 (awalnya 2); bila stok minimum 0, targetnya 1. Centang barang, lalu **Buat draf PO**.
