# 11. Pengaturan

[Daftar panduan](README.md) · [Sebelumnya](10-laporan.md) · [Berikutnya: Backup dan pembaruan](12-backup-pembaruan.md)

Khusus pemilik. Setiap bagian punya tombol simpannya sendiri.

## Toko

Nama, telepon, dan alamat toko (tampil di struk) → **Simpan Identitas**.

Di bagian **BARCODE TIMBANGAN**: aktifkan, isi prefix 2 digit, jumlah digit nilai (4–6, umumnya 5), pilih mode harga atau berat → **Simpan Timbangan**.

![Pengaturan toko](../images/pengaturan-toko.png)

## Pajak

Aktifkan pajak, isi tarif, dan tandai bila harga produk sudah termasuk pajak → **Simpan Pajak**.

![Pajak](../images/pengaturan-pajak.png)

## Struk

- Ukuran kertas 58 mm, 80 mm, atau kustom; teks penutup; cetak otomatis; logo.
- Laci kas: **Buka laci kas otomatis saat pembayaran mengandung tunai**, pilih printer dan pin (2 atau 5), coba dengan **Uji Buka Laci**.

![Struk](../images/pengaturan-struk.png)

## Bayar

Pilih metode yang dipakai (minimal satu) dan tambahkan rekening transfer lewat **Tambah Rekening** → **Simpan Metode Pembayaran**.

![Metode bayar](../images/pengaturan-bayar.png)

Di bagian yang sama:

- **Pembulatan tunai**: tanpa pembulatan (bawaan), ke bawah kelipatan Rp100, atau ke bawah kelipatan Rp500. Hanya untuk [pembayaran tunai penuh](03-kasir.md#pembulatan-tunai).
- **Tampilkan layar pelanggan di monitor kedua**: lihat [Layar pelanggan](03-kasir.md#layar-pelanggan).

Klik **Simpan Metode Pembayaran** setelah mengubahnya.

## QRIS

1. **Unggah Gambar QRIS** toko, atau tempel teks payload lalu **Gunakan Payload**.
2. Klik **Uji QR bernominal**.
3. Pindai dengan aplikasi bank dan bayar nominal kecil. Pastikan dana benar-benar masuk.

![QRIS](../images/pengaturan-qris.png)

*QR pada gambar adalah contoh palsu, tidak bisa dipakai membayar.*

Aplikasi mengganti nominal pada QRIS Anda dan **tidak memeriksa pembayaran**: kasir selalu mengonfirmasi manual. QRIS statis paling aman; tidak semua penyedia dijamin menerima QR yang nominalnya diubah. Bila ditolak, pakai QRIS asli dan minta pelanggan mengetik nominal.

## Shortcut

Klik kolom tombol di samping nama aksi, tekan tombol baru, lalu **Simpan shortcut**. Yang bisa dipakai: `F1`–`F12`, `Delete`, `Insert`, `Home`, `End`, `PageUp`, `PageDown`, atau `Ctrl`/`Alt` + huruf/angka. Satu tombol hanya untuk satu aksi. **Isi dengan bawaan** mengembalikan `F2`, `F3`, `F4`, `F6`, `F9`, `Delete` (tetap perlu disimpan). `Esc` dan `Enter` tidak bisa diubah.

![Shortcut](../images/pengaturan-shortcut.png)

## Data

![Data](../images/pengaturan-data.png)

| Tombol | Fungsi |
| --- | --- |
| **Buka Folder Data** | Lokasi database |
| **Periksa Database** | Cek kerusakan |
| **Ekspor Plaintext (rollback)** | Salinan tanpa enkripsi untuk kembali ke versi 1.2.7. Jaga dan hapus setelah dipakai |
| **Buka Folder Log** | Catatan kesalahan aplikasi |

Tab lain: [Backup](12-backup-pembaruan.md), [Keamanan dan Aktivitas](02-akun-keamanan.md), [Tentang](12-backup-pembaruan.md#memperbarui-aplikasi).
