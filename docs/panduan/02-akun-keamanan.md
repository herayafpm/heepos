# 2. Akun dan keamanan

[Daftar panduan](README.md) · [Sebelumnya](01-instalasi.md) · [Berikutnya: Kasir](03-kasir.md)

## Akun operator

Ada tiga peran:

- **Pemilik** (hanya satu akun): semua menu dan tindakan.
- **Admin**: barang, stok, pembelian, member, laporan, persetujuan di kasir, dan mengelola akun Kasir.
- **Kasir**: hanya Kasir, Label Harga, Riwayat, dan Kas.

Hanya Pemilik yang dapat mengatur akun Admin, backup dan pemulihan, pembaruan aplikasi, PIN, aturan poin, serta pengaturan toko, pajak, struk, dan pembayaran. Di Pengaturan, Admin hanya melihat kartu akun.

Pemilik dan Admin menambah akun di **Pengaturan → Keamanan → Kelola Akun**.

![Kelola akun](../images/akun-operator.png)

Aturannya:

- Kata sandi minimal 8 karakter.
- Akun Pemilik tidak dapat dinonaktifkan atau diubah perannya. Data lama dengan beberapa pemilik: pemilik aktif paling awal tetap Pemilik, sisanya menjadi Admin.
- Ganti operator hanya bisa saat keranjang kosong.
- Lima kali gagal masuk mengunci sementara selama 2 menit.

## Persetujuan pemilik

Bila kasir melakukan tindakan berikut, muncul dialog **Persetujuan pemilik**:

- diskon pada transaksi yang akan dibayar,
- retur,
- pembatalan transaksi.

Pemilik atau Admin mengisi username dan kata sandinya lalu klik **Setujui**. Persetujuan berlaku hanya untuk satu tindakan itu. Diskon manual hanya dapat diberikan atau disetujui Pemilik atau Admin.

## PIN dan authenticator (opsional)

PIN menambah konfirmasi untuk tindakan sensitif: ubah harga, koreksi stok, retur, pembatalan, dan pengaturan. Penjualan biasa tidak meminta PIN.

![Pengaturan keamanan](../images/pengaturan-keamanan.png)

**Mengaktifkan:**

1. Buka **Pengaturan → Keamanan → Aktifkan PIN + Authenticator**.
2. Buat PIN.
3. Pindai QR dengan Google Authenticator, Microsoft Authenticator, Aegis, atau sejenisnya.
4. Masukkan kode 6 digit dari ponsel.

**Lupa PIN:** pakai **Reset PIN dengan Authenticator**. Lima kode salah mengunci verifikasi 2 menit.

**Ganti ponsel** (PIN masih diingat): pakai **Ganti Authenticator**, daftarkan QR di ponsel baru, konfirmasi kodenya, baru hapus akun lama.

**Authenticator hilang:**

1. Buka **Pengaturan → Keamanan → Bantuan Reset**, salin kode permintaan.
2. Kirim kode itu ke pembuat aplikasi.
3. Masukkan token balasan. Token berlaku 24 jam dan hanya sekali pakai.
4. Buat PIN baru dan daftarkan authenticator baru.

Bila setup terputus, lanjutkan dengan **Lanjutkan Pemulihan PIN**.

> Authenticator terikat pada akun Windows ini. Setelah pindah komputer, daftarkan ulang.

## Kunci otomatis (opsional)

Pemilik dapat mengaktifkan **Pengaturan → Keamanan → Kunci Otomatis** dengan batas tidak aktif 1–480 menit. Bawaan 0 (nonaktif).

- Aktivitas mouse, sentuhan, dan keyboard di jendela aplikasi maupun dialog modal dihitung, sehingga dialog yang sedang dipakai tidak terkunci.
- Saat batas terlampaui, sesi operator keluar dan halaman masuk tampil kembali. Keranjang tersimpan tidak dihapus dan muncul lagi setelah masuk.
- Kunci tidak berjalan selama jendela utama nonaktif (mis. dialog masih terbuka); begitu kembali aktif, sisa waktu idle tetap dihitung.

## Riwayat aktivitas

Perubahan produk, harga, stok, retur, backup, dan keamanan tercatat di **Pengaturan → Aktivitas** (500 catatan terbaru).

![Aktivitas](../images/pengaturan-aktivitas.png)
