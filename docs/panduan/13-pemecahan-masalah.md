# 13. Pemecahan masalah

[Daftar panduan](README.md) · [Sebelumnya](12-backup-pembaruan.md) · [Berikutnya](14-peringatan-smartscreen.md)

| Pesan atau gejala | Yang dilakukan |
| --- | --- |
| "Buka shift kas di menu Kas sebelum menerima pembayaran tunai." | [Buka Kas](08-kas.md) |
| "Masuk sebagai pemilik terlebih dahulu." | Ganti operator ke akun Pemilik |
| "Diskon manual hanya dapat diberikan pemilik." | Minta pemilik yang memberikan |
| Tidak bisa ganti operator | Selesaikan, simpan, atau kosongkan keranjang dulu |
| Scanner tidak memasukkan barang | Tekan `F2`; pastikan scanner bekerja sebagai keyboard (coba di Notepad) dan mengirim Enter |
| Kasbon ditolak | Pilih member aktif dan cek batas kasbonnya |
| Stok tidak boleh minus | Catat stok masuk atau koreksi stok dulu |
| Opname tidak bisa diselesaikan | Stok sudah berubah: klik **Hitung Ulang** |
| Keranjang tidak bisa disimpan | Ada barang timbangan |
| QRIS ditolak aplikasi bank | Gunakan QRIS statis atau asli, pelanggan mengetik nominal |
| "QRIS belum diatur" | [Unggah QRIS](11-pengaturan.md#qris) |
| Peringatan ruang backup | Perbesar batas, pindah folder, atau aktifkan penghapusan backup lama |
| Aplikasi langsung tertutup dengan pesan sudah berjalan | HeePOS sudah terbuka; cek taskbar |
| Data lama tidak muncul setelah pindah komputer | Pulihkan backup beserta `backup.key` yang sesuai |
| Data tampak rusak | **Pengaturan → Data → Periksa Database**, lalu pulihkan backup terakhir |

## Windows memblokir installer

Installer belum ditandatangani. Untuk peringatan "Windows melindungi PC Anda", ikuti [panduan SmartScreen](14-peringatan-smartscreen.md). Bila **Smart App Control** aktif, pakai komputer yang fitur itu tidak aktif atau minta versi bertanda tangan. Mematikan Smart App Control tidak disarankan karena tidak dapat dinyalakan lagi tanpa reset Windows.

## Meminta bantuan

Sertakan versi aplikasi (**Pengaturan → Tentang**), langkah yang dilakukan, pesan yang muncul, dan berkas log dari **Pengaturan → Data → Buka Folder Log**. **Jangan** mengirim `backup.key`, PIN, atau kata sandi.

## Lupa akun Pemilik

Bila masih ada akun Pemilik lain, masuk dengan akun itu dan ganti kata sandinya di **Pengaturan → Keamanan → Kelola Akun**.

Bila tidak ada, jalankan installer lagi dan centang **Mulai dengan data bersih**. Aplikasi mulai kosong dan meminta akun Pemilik baru. **Semua akun, produk, dan transaksi tidak lagi tampil.** Data lama tidak dihapus: tersimpan di `%LocalAppData%\HeePOS-cadangan-<tanggal>`. Simpan folder itu bila datanya masih dibutuhkan.

Memulihkan backup lama akan mengembalikan juga akun lama beserta kata sandinya.
