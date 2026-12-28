# 1. Instalasi dan langkah pertama

[Daftar panduan](README.md) · [Berikutnya: Akun dan keamanan](02-akun-keamanan.md)

## Yang dibutuhkan

- Windows 10 atau 11 (64-bit).
- Printer struk/nota yang sudah terpasang di Windows.
- Scanner barcode USB yang bekerja seperti keyboard.
- Internet tidak diperlukan untuk berjualan.

## Memasang aplikasi

1. Jalankan `HeePOS-Setup-1.12.0.exe`. Pemasangan tidak memerlukan hak administrator. Muncul "Windows melindungi PC Anda"? Ikuti [panduan peringatan SmartScreen](14-peringatan-smartscreen.md).
2. Jika pindah dari komputer lama, pilih file backup `.db` di halaman **Pulihkan Data**. Untuk backup terenkripsi, pilih juga `backup.key` di halaman **Kunci Backup**. Toko baru cukup melewati halaman ini.
3. Biarkan **Mulai dengan data bersih** di halaman **Data Bersih** tidak dicentang, kecuali Anda memang ingin [mulai dari nol](13-pemecahan-masalah.md#lupa-akun-pemilik).
4. Buka HeePOS dari shortcut di Desktop atau Start Menu.

> Installer belum ditandatangani secara digital. Bila **Smart App Control** Windows aktif, aplikasi dapat diblokir. Lihat [Pemecahan masalah](13-pemecahan-masalah.md).

## Memperbarui versi

Jalankan installer versi baru di komputer yang sama. Installer mengenali HeePOS yang sudah terpasang dan masuk ke mode **pembaruan**: menampilkan versi lama dan baru beserta **Yang baru**, lalu cukup klik **Perbarui**. Data toko tidak diubah oleh installer.

Perlu memulihkan cadangan atau mulai dengan data bersih? Pilih **Lanjutan** di halaman pembaruan.

## Membuat akun Pemilik

Saat pertama dibuka, tampil halaman pembuatan akun. Isi username, nama, dan kata sandi (minimal 8 karakter).

![Membuat akun pemilik](../images/akun-pemilik-pertama.png)

Setelah itu, setiap kali aplikasi dibuka (dan saat ganti operator) tampil halaman masuk.

![Masuk](../images/akun-masuk.png)

Menutup aplikasi selalu meminta konfirmasi; pilih **Tidak** untuk kembali.

## Menyiapkan toko

Kerjakan berurutan:

| No | Yang dilakukan | Di mana |
| --- | --- | --- |
| 1 | Isi nama, alamat, telepon toko | [Pengaturan → Toko](11-pengaturan.md#toko) |
| 2 | Aktifkan pajak bila dipakai (awalnya nonaktif) | [Pengaturan → Pajak](11-pengaturan.md#pajak) |
| 3 | Pilih ukuran kertas struk | [Pengaturan → Struk](11-pengaturan.md#struk) |
| 4 | Pilih metode bayar dan isi rekening | [Pengaturan → Bayar](11-pengaturan.md#bayar) |
| 5 | Unggah QRIS lalu uji dengan nominal kecil | [Pengaturan → QRIS](11-pengaturan.md#qris) |
| 6 | Pilih folder backup dan ekspor kunci backup | [Backup](12-backup-pembaruan.md) |
| 7 | (Opsional) aktifkan PIN + Authenticator | [Keamanan](02-akun-keamanan.md) |
| 8 | Masukkan produk, satu per satu atau lewat Excel | [Produk](04-produk.md) |
| 9 | Catat stok awal | [Stok](05-stok-opname.md) |
| 10 | Buka kas sebelum menerima tunai | [Kas](08-kas.md) |

## Lokasi data

Data tersimpan di `%LOCALAPPDATA%\HeePOS`. Buka lewat **Pengaturan → Data → Buka Folder Data**. Data dari nama aplikasi lama (`MinimarketPos`) disalin otomatis saat pertama dibuka.
