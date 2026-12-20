# 3. Kasir

[Daftar panduan](README.md) · [Sebelumnya](02-akun-keamanan.md) · [Berikutnya: Produk](04-produk.md)

> Sebelum menerima uang tunai, buka shift di menu [Kas](08-kas.md).

![Halaman kasir](../images/kasir-kosong.png)

## Memasukkan barang

- **Scan barcode**: arahkan scanner, barang langsung masuk.
- **Cari nama**: ketik di kolom **SCAN BARCODE / CARI BARANG**, tekan panah bawah, pilih, lalu Enter atau klik **Tambah**.
- Ubah jumlah dengan **＋** dan **−**. Buang dengan **Hapus**, atau **Kosongkan** untuk semua.
- **Ubah satuan** mengganti misalnya pcs ke dus (bila produk punya [satuan tambahan](04-produk.md#satuan-tambahan)). Barang timbangan tidak bisa diubah satuannya.

![Keranjang terisi](../images/kasir-keranjang.png)

## Diskon

- **Diskon Barang**: potongan untuk baris yang dipilih.
- **Diskon Transaksi (F6)**: potongan untuk seluruh belanja.

![Diskon](../images/kasir-diskon.png)

Harga grosir dan promo yang sudah diatur pemilik dipakai otomatis.

## Member dan poin

1. Di bagian **MEMBER (OPSIONAL)** klik **Cari** dan pilih pelanggan.
2. Klik **Tukar Poin** untuk memakai poin sebanyak mungkin (ada konfirmasi). Klik lagi untuk membatalkan.

## Menyimpan keranjang

Bila pelanggan masih ingin mengambil barang, klik **Simpan keranjang** dan beri nama penanda. Panggil lagi lewat **Lanjutkan keranjang**. Keranjang berisi barang timbangan tidak bisa disimpan.

## Pembayaran

Klik **BAYAR (F9)** untuk membuka popup pembayaran. Pilih **METODE PEMBAYARAN**, lalu klik **BAYAR SEKARANG** atau tekan `F9` sekali lagi. `Enter` tidak menyelesaikan transaksi, supaya scan barcode yang tidak sengaja tidak tercatat sebagai pembayaran. **Tutup** (`Esc`) kembali ke keranjang tanpa membayar. Popup tertutup sendiri setelah transaksi berhasil.

![Popup pembayaran tunai](../images/kasir-bayar-tunai.png)

| Metode | Cara |
| --- | --- |
| **Tunai** | Isi **Uang diterima** (atau **Uang Pas**, 50.000, 100.000, 200.000). Kembalian dihitung otomatis. |
| **QRIS** | Tampilkan QR bernominal, pastikan dana masuk di aplikasi bank, baru konfirmasi. |
| **Transfer** | Pilih rekening, cek dana masuk, lalu konfirmasi. |
| **Kasbon** | Wajib memilih member aktif yang punya batas kasbon cukup. |

QRIS (perlu [diunggah dulu](11-pengaturan.md#qris)):

![Bayar QRIS](../images/kasir-qris.png)

Transfer bank:

![Bayar transfer](../images/kasir-transfer.png)

Kasbon:

![Bayar kasbon](../images/kasir-member-kasbon.png)

## Bayar Terpisah

Di popup pembayaran, klik **Bayar Terpisah** untuk menggabungkan tunai, QRIS, transfer, dan kasbon dalam satu transaksi. Kasbon hanya satu baris dan tidak boleh melebihi total.

![Pembayaran terpisah](../images/kasir-bayar-terpisah.png)

## Struk

Setelah bayar, pilih **Cetak Struk**, **Simpan PDF**, atau **Selesai**.

![Transaksi berhasil](../images/kasir-struk-sukses.png)

## Pintasan keyboard

| Tombol | Fungsi |
| --- | --- |
| `F2` | Fokus ke kolom scan |
| `F4` | Fokus ke daftar belanja |
| `F6` | Diskon transaksi |
| `F9` | Buka popup pembayaran; di dalam popup: bayar sekarang |
| `Esc` | Bersihkan kolom scan |
| `Delete` | Hapus barang terpilih (bukan saat mengetik) |
| `↓` | Pindah ke hasil pencarian |
| `Enter` | Tambahkan barang |
