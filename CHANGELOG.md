# Riwayat Perubahan

## [1.2.0] - 09 November 2026

### Ditambahkan
- Modul pemasok dan purchase order, termasuk penerimaan barang, penambahan stok, dan pembaruan harga rata-rata.
- Stok opname dengan input stok fisik, selisih otomatis, penyesuaian stok, dan riwayat sesi.
- Member pelanggan dengan kode otomatis, pencarian, poin belanja, penukaran poin, dan total belanja.
- Pembayaran terpisah (split payment) untuk tunai, QRIS, dan transfer dalam satu transaksi.
- Kas/drawer dengan shift buka-tutup, kas masuk/keluar, kas seharusnya, dan selisih kas.
- Navigasi baru: Pembelian, Opname, Member, dan Kas.
- Migrasi database otomatis ke skema versi 2.

### Diperbaiki
- Laporan metode pembayaran membaca seluruh baris pembayaran, termasuk transaksi campuran.
- Struk menampilkan member, poin, dan rincian pembayaran terpisah.
- Void dan retur mencatat pengembalian tunai ke kas jika shift sedang terbuka.

## [1.1.1] - 08 November 2026

### Diubah
- Nama aplikasi, proyek, assembly, dan installer menjadi **HeePOS**.
- Ikon aplikasi baru dan logo **H** pada sidebar.
- Data lama dari `%LOCALAPPDATA%\MinimarketPos` disalin otomatis ke `%LOCALAPPDATA%\HeePOS` saat pertama kali dibuka.

### Ditambahkan
- Ekspor laporan ke Excel (.xlsx) dengan ringkasan, rincian harian, produk terlaris, dan metode pembayaran.
- Retensi backup otomatis: backup lebih lama dari batas hari dapat dihapus setelah backup baru berhasil.
- Tab Aktivitas berisi riwayat perubahan produk/harga, stok, retur, pembatalan, backup, pemulihan, dan keamanan.
- Batas percobaan PIN: setelah 5 kali salah, PIN dikunci sementara dan percobaan dicatat.
- Pemeriksaan integritas database dari Pengaturan → Data.
- Log aplikasi harian di folder data, termasuk kesalahan tak terduga dan kegagalan backup/pemulihan.
- Logo toko pada struk dan tanda SALINAN pada cetak ulang dari Riwayat.
- Pemeriksa pembaruan dari folder lokal/USB/network share dengan verifikasi checksum, pemasangan senyap, dan pembukaan ulang aplikasi otomatis.
- Halaman Tentang berisi versi aplikasi dan riwayat perubahan.
- Skrip `tests/PowerLossTest.ps1` untuk simulasi listrik mati dan pemeriksaan rollback/durability.
- Upgrade installer membersihkan folder dan shortcut `MinimarketPos` lama secara otomatis.

### Diperbaiki
- Tampilan diseragamkan: ukuran teks, input, tombol, label, dan tinggi baris data grid; DatePicker, kalender, ComboBox, checkbox, radio button, dan scrollbar kini mengikuti tema ungu.
- Input scan barcode dan tombol di sebelahnya memakai tinggi yang sama; padding kiri input dirapatkan; sel tabel diberi padding dan isinya rata tengah.
- Tanggal di kanan atas kini disertai jam yang diperbarui setiap detik.
- Baris periode pada halaman Laporan tidak lagi bertumpuk dengan tombol ekspor/cetak.
- Impor Excel kini memakai satu koneksi dan satu transaksi: 10.000 produk turun dari ±140 detik menjadi ±2,5 detik.
- Validasi file backup tidak lagi membuat atau mengunci file `-wal`/`-shm` pada backup asli.
- Koneksi SQLite memakai `synchronous=FULL` agar transaksi yang sudah commit tetap aman saat listrik mati.

## [1.0.0] - 07 November 2026

### Fitur awal
- Kasir offline dengan barcode, diskon, pajak, tunai, transfer, dan QRIS.
- Produk, kategori, stok masuk, koreksi stok, batch kedaluwarsa, dan impor Excel.
- Riwayat transaksi, retur sebagian, dan pembatalan transaksi.
- Laporan penjualan, laba, produk terlaris, dan metode pembayaran.
- Struk 58 mm, 80 mm, kustom, dan A4.
- Backup harian, pemulihan dari installer dan dari dalam aplikasi, serta migrasi skema berversi.
- PIN + authenticator (TOTP) dan token bantuan reset sekali pakai.
