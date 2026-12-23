# 3. Kasir

[Daftar panduan](README.md) · [Sebelumnya](02-akun-keamanan.md) · [Berikutnya: Produk](04-produk.md)

> Sebelum menerima uang tunai, buka shift di menu [Kas](08-kas.md).

![Halaman kasir](../images/kasir-kosong.png)

Saat halaman **Kasir** aktif, jendela tampil **layar penuh tanpa sidebar** agar area kerja lebih luas. Klik tombol **Menu** di header untuk membuka sidebar sementara; pilih halaman lain untuk keluar dari mode layar penuh dan mengembalikan tampilan jendela biasa.

## Memasukkan barang

- **Scan barcode**: arahkan scanner, barang langsung masuk.
- **Cari nama**: ketik di kolom **SCAN BARCODE / CARI BARANG**, tekan panah bawah, pilih, lalu Enter atau klik **Tambah**.
- **Tombol cepat**: barang tanpa barcode (es batu, telur, gorengan) bisa dipasang sebagai tombol di bawah kolom scan; klik untuk menambah satu. Tombol muncul setelah produk [ditandai favorit](04-produk.md#menambah-dan-mengubah-produk).
- **Cek harga** (`F3`): lihat harga, stok, satuan lain, dan harga grosir tanpa memasukkan barang ke keranjang. Scan atau ketik barcode/nama, lalu Enter.

  ![Cek harga](../images/kasir-cek-harga.png)

- **Jasa** (fotokopi, ongkir, pulsa manual) dimasukkan seperti barang biasa dan tidak mengurangi stok.
- Ubah jumlah dengan **＋** dan **−**. Buang dengan **Hapus**, atau **Kosongkan Semua** (diminta konfirmasi dulu).
- Isi keranjang tersimpan otomatis. Bila komputer mati mendadak atau aplikasi tertutup, keranjang muncul lagi setelah masuk; periksa barang dan totalnya sebelum membayar. Nominal bayar dan metode pembayaran diisi ulang.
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

*QR pada gambar adalah contoh palsu, tidak bisa dipakai membayar.*

Transfer bank:

![Bayar transfer](../images/kasir-transfer.png)

Kasbon:

![Bayar kasbon](../images/kasir-member-kasbon.png)

### Pembulatan tunai

Bila [pembulatan tunai](11-pengaturan.md#bayar) aktif, total pembayaran **Tunai** dibulatkan ke bawah ke kelipatan Rp100 atau Rp500. Selisihnya tampil sebagai **Pembulatan** di ringkasan, struk, dan detail transaksi, dan di laporan ikut dihitung sebagai diskon. QRIS, transfer, kasbon, dan bayar terpisah tidak dibulatkan.

## Layar pelanggan

Bila [diaktifkan](11-pengaturan.md#bayar) dan komputer tersambung ke monitor kedua (mode **Extend** di Windows), monitor itu menampilkan nama toko, jam dan tanggal, daftar belanja, jumlah item, subtotal, diskon, pajak, pembulatan, total, QRIS, serta info member. Layar muncul saat halaman Kasir dibuka dan tetap tampil saat Anda berpindah halaman. Tanpa monitor kedua tidak ada yang tampil.

![Layar pelanggan](../images/kasir-layar-pelanggan.png)

## Bayar Terpisah

Di popup pembayaran, klik **Bayar Terpisah** untuk menggabungkan tunai, QRIS, transfer, dan kasbon dalam satu transaksi. Kasbon hanya satu baris dan tidak boleh melebihi total.

![Pembayaran terpisah](../images/kasir-bayar-terpisah.png)

## Voucher, gift card, dan tier member

Ketik kode voucher pada kolom **VOUCHER (OPSIONAL)** di panel ringkasan; potongan tampil otomatis. Untuk membayar dengan gift card, pilih metode **Gift Card** di popup pembayaran lalu isi kode kartu. Member dengan total belanja tertentu otomatis mendapat diskon dan pengali poin sesuai tier. Kelola semuanya di menu **Promo & Member**; detail di [panduan fitur lokal & LAN](15-fitur-lokal-lan.md).

## Struk

Setelah bayar, pilih **Cetak Struk**, **Simpan PDF**, **WhatsApp**, **Email**, atau **Selesai**. Tombol WhatsApp/Email menyimpan PDF struk lokal lalu membuka aplikasi masing-masing dengan ringkasan struk dan lokasi PDF (lampirkan PDF manual bila perlu).

![Transaksi berhasil](../images/kasir-struk-sukses.png)

## Pintasan keyboard

Tombol `F2`, `F3`, `F4`, `F6`, `F9`, dan `Delete` bisa diganti Pemilik di [Pengaturan → Shortcut](11-pengaturan.md#shortcut). Tabel ini memakai bawaannya.

| Tombol | Fungsi |
| --- | --- |
| `F2` | Fokus ke kolom scan |
| `F3` | Cek harga |
| `F4` | Fokus ke daftar belanja |
| `F6` | Diskon transaksi |
| `F9` | Buka popup pembayaran; di dalam popup: bayar sekarang |
| `Esc` | Bersihkan kolom scan |
| `Delete` | Hapus barang terpilih (bukan saat mengetik) |
| `↓` | Pindah ke hasil pencarian |
| `Enter` | Tambahkan barang |
