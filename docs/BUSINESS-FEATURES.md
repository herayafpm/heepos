# Refund tertunda, persetujuan pemilik dan biaya operasional

Source pengembangan 10 November 2026, skema 10. Belum dikemas ke installer 1.2.5 (skema 7). Uji otomatis, runtime, migrasi dan perangkat ditunda sesuai permintaan pengguna. Kompilasi bukan bukti kelulusan pengujian tersebut.

**Pembaruan skema 11:** pembatalan biaya, kerugian stok dan hasil setelah keduanya dijelaskan pada [panduan operasional](OPERATIONS-FEATURES.md). Keterangan keterbatasan pembatalan pada dokumen ini merupakan status skema 10.

## Refund pemasok tertunda

Pembelian > Utang & Retur Pemasok > Retur barang menyediakan metode **Belum diterima** sebagai default. Retur tetap mengurangi stok batch asal dan memotong utang lebih dahulu; kelebihan menjadi saldo **Menunggu refund** tanpa menambah kas. Pilihan Tunai/Transfer tetap tersedia bila refund langsung diterima.

Pilih tagihan lalu **Terima refund** untuk mencatat sebagian atau seluruh dana yang sudah masuk. Nominal positif tidak boleh melebihi saldo terkini. Tunai membutuhkan shift terbuka dan menambah drawer; transfer membutuhkan referensi tanpa mengubah drawer. Penerimaan, mutasi kas dan audit disimpan atomik. Pemasok nonaktif tetap dapat melunasi refund historis.

Filter **Utang / refund terbuka**, kolom Menunggu refund, rincian/cetak dan ringkasan utang/refund menampilkan saldo yang belum diterima. Riwayat penerimaan tidak ditimpa. Refund lama tetap dianggap sudah diterima sesuai pencatatan sebelumnya; tidak diubah menjadi tagihan baru.

## Persetujuan pemilik di kasir

Kasir dapat meminta Pemilik atau Admin memasukkan username dan kata sandi pada dialog untuk diskon, retur dan pembatalan. Akun harus Pemilik atau Admin yang aktif. Pembatasan lima kegagalan login dan penguncian dua menit tetap berlaku. Persetujuan tidak mengganti identitas operator dan tidak membuka akses pengaturan atau akun.

Diskon diminta persetujuan saat pengisian. Saat checkout dengan diskon manual, pemilik kembali mengesahkan nominal akhir, termasuk diskon pada keranjang yang dilanjutkan. Dialog menampilkan total akhir dan jumlah diskon manual. Pembatalan dialog menghentikan tindakan; izin dibuang setelah tindakan selesai atau gagal. Identitas kasir dan pemberi persetujuan tercatat dalam audit bisnis. Retur dikaitkan ke kasir penjualan asal pada laporan.

## Laporan kasir bersih

Laporan > **Per Kasir Bersih** atau Pengaturan → Keamanan → Kelola Akun > Laporan kasir memakai perhitungan yang sama: jumlah transaksi, penjualan sebelum retur, refund dan penjualan bersih termasuk pajak. Retur diakui pada tanggal retur dan dikaitkan ke operator transaksi asal. Periode yang hanya berisi retur dapat negatif. Void dikecualikan dari periode transaksi asal, sesuai perilaku laporan utama. Transaksi sebelum akun operator dibuat diberi keterangan Belum tercatat. Pratinjau dan cetak/PDF tersedia.

## Biaya operasional

Pemilik membuka Laporan > **Catat Biaya**, memilih/mengetik kategori (listrik, sewa, gaji, transportasi, perlengkapan atau lainnya), nominal, metode, referensi transfer dan keterangan. Biaya dicatat pada waktu pencatatan untuk pembayaran yang sudah dilakukan. Tunai mengurangi drawer shift aktif; transfer tidak mengubah drawer. Jangan mencatat pengeluaran yang sama lagi melalui kas keluar umum. Catatan disimpan bersama mutasi kas dan audit dalam satu transaksi.

**Biaya Operasional** mengikuti periode pada halaman Laporan, menampilkan kategori, rincian pembayaran, laba kotor, total biaya dan hasil setelah biaya tercatat. Laba kotor menggunakan snapshot serta aturan pajak/retur laporan utama. Hasil ini hanya memperhitungkan biaya yang dicatat di menu tersebut; pembayaran utang pemasok dan kas keluar umum tidak otomatis dianggap biaya. Pratinjau dan cetak/PDF tersedia. Catatan biaya tidak diedit atau dihapus melalui antarmuka saat ini.

Migrasi skema 10 memakai backup pra-migrasi yang sudah ada dan disertakan dalam helper restore. Aplikasi versi skema lebih lama tidak dapat membuka database skema 10. Database toko aktif tidak dipakai selama pengerjaan.
