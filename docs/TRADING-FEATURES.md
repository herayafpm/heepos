# Keranjang, multi-satuan, retur dan utang pemasok

Source pengembangan, 10 November 2026. Skema database **8**. Installer kandidat 1.2.5 tetap memakai skema 7; fitur dalam dokumen ini belum dikemas ke installer. Kompilasi Release aplikasi dan helper restore berhasil dengan warning sebagai error: **0 warning, 0 error**. Aplikasi tidak dijalankan dan database toko tidak dipakai. Pengujian otomatis, migrasi/restore saat runtime, interaksi operator, dan perangkat ditunda sesuai arahan pengguna.

## Simpan dan lanjutkan keranjang

Di **Kasir**, pilih **Simpan keranjang**, lalu isi nama pelanggan atau penanda. Keranjang aktif dikosongkan setelah penyimpanan berhasil. Pilih **Lanjutkan keranjang** saat keranjang aktif kosong untuk memilih atau menghapus keranjang tersimpan.

- Barang, satuan pilihan, jumlah, diskon per baris/transaksi, member dan jumlah poin yang ingin ditukar disimpan dalam database. Keranjang tersimpan tetap tersedia setelah aplikasi ditutup.
- Penyimpanan belum mengurangi stok, memakai poin, menerima pembayaran, atau mencatat penjualan. Nilai uang diterima dan konfirmasi pembayaran tidak dibawa ke transaksi yang dilanjutkan.
- Saat dilanjutkan, harga, konversi satuan, stok dan aturan poin memakai data terkini; diskon dibatasi kembali terhadap nilai barang. Member nonaktif tidak dipasang kembali. Periksa member, jumlah dan total sebelum membayar. Produk/satuan nonaktif perlu diaktifkan kembali atau keranjang dihapus.
- Jumlah yang melebihi stok tidak dipotong diam-diam. Pembayaran memvalidasi ulang stok dan harga di dalam transaksi database.
- Keranjang sumber tetap tersimpan sampai pembayaran berhasil atau dihapus dari daftar. **Kosongkan** hanya membersihkan keranjang aktif; perubahan setelah melanjutkan harus disimpan ulang jika ingin dilanjutkan di lain waktu.
- Nomor revisi menolak penyimpanan/pembayaran dari salinan yang telah berubah atau diselesaikan di jendela lain. Penghapusan keranjang dan penyimpanan penjualan berada dalam transaksi yang sama.

## Multi-satuan dan barcode

Tetapkan satuan dasar terkecil, misalnya **pcs**, saat membuat produk. Simpan produk, lalu buka **Produk → Ubah → Kelola satuan dan barcode tambahan**. Isi misalnya **dus**, konversi **12**, barcode opsional dan harga jual per dus. Perubahan pada dialog satuan disimpan langsung melalui **Simpan satuan**. Satuan dapat dinonaktifkan; referensi historis dipertahankan.

- Konversi berupa bilangan bulat positif terhadap satuan dasar; satuan pecahan/timbangan belum didukung.
- Barcode dasar dan tambahan tidak boleh bertabrakan, termasuk lewat impor. Nama satuan tambahan harus berbeda dari satuan dasar dan satuan tambahan lain untuk produk itu.
- Kasir mengenali barcode satuan tambahan secara langsung. Untuk memilih manual, tambahkan barang lalu pilih baris dan klik **Ubah satuan**. Jumlah baris tetap dalam satuan yang dipilih; periksa kembali setelah mengubahnya. Baris satuan sama digabung.
- Di PO, pilih satuan pada pilihan di bawah produk. Qty dan harga beli mengikuti satuan itu. Penerimaan 2 dus isi 12 menambah **24 pcs**, dengan batch, pergerakan dan harga rata-rata dalam satuan dasar.
- Harga rata-rata dihitung dari nilai penerimaan sebenarnya lalu dibulatkan ke rupiah per satuan dasar. Tagihan tetap menyimpan harga asli per satuan PO.
- Stok masuk manual, koreksi, opname, stok minimum, impor produk dan laporan kuantitas produk terlaris tetap memakai satuan dasar. Impor Excel belum mengelola daftar satuan tambahan.
- Penjualan dan PO menyimpan nama/faktor satuan sebagai snapshot. Struk, riwayat dan retur membaca snapshot tersebut. Retur pelanggan dan void mengembalikan jumlah dasar serta batch asal yang sesuai.
- Satuan dasar produk yang sudah memiliki stok, satuan tambahan, PO, penjualan atau pergerakan stok tidak dapat diganti; gunakan satuan konversi.

## Utang dan pembayaran pemasok

Setiap **penerimaan PO baru** otomatis membuat satu tagihan sebesar nilai barang yang benar-benar diterima. Isi nomor faktur pemasok (opsional) dan jatuh tempo saat menerima barang. Penerimaan parsial memiliki tagihan tersendiri; nomor faktur yang diisi harus unik per pemasok/penerimaan. Bila satu faktur mencakup beberapa kiriman, gunakan penanda kiriman yang berbeda pada referensinya.

Buka **Pembelian → Utang & Retur Pemasok**. Akses dan pencatatan memakai PIN pemilik bila diaktifkan.

- Cari berdasarkan pemasok/nomor/PO, filter belum lunas, lihat jatuh tempo dan navigasi per 100 tagihan.
- **Bayar / cicil** menerima sebagian atau seluruh sisa utang melalui tunai atau transfer. Transfer memerlukan referensi dan dikonfirmasi manual setelah benar-benar dibayar. Pembayaran berlebih ditolak.
- Pembayaran tunai mencatat kas keluar pada shift aktif. Tanpa shift terbuka, pencatatan tunai ditolak. Transfer tidak mengubah drawer.
- **Rincian / cetak** memuat posisi tagihan dan riwayat pembayaran, retur dan refund, dengan cetak/PDF melalui printer Windows. **Ringkasan semua utang** memuat seluruh tagihan belum lunas dan total lewat jatuh tempo, termasuk pemasok nonaktif, tanpa batas halaman daftar.
- **Saldo awal / faktur lain** mencatat sisa utang lama dengan nomor faktur, tanggal, jatuh tempo, nominal dan keterangan wajib, tanpa mengubah stok. Data PO/penerimaan sebelum pembaruan tidak otomatis menjadi utang karena status pembayaran lamanya tidak diketahui. Jangan mencatat ulang tagihan penerimaan yang sudah dibuat otomatis.

## Retur pembelian

Pilih tagihan penerimaan, lalu **Retur barang**. Isi jumlah dalam **satuan dasar**, alasan, dan metode refund jika diperlukan. Misalnya dari pembelian 1 dus isi 12, retur dapat diisi 2 pcs.

- Jumlah dibatasi oleh penerimaan yang belum diretur dan sisa batch asal; barang yang sudah habis terjual dari batch itu tidak dapat diretur ke pemasok.
- Nilai retur dihitung dari biaya pembelian asal, dengan pembulatan kumulatif agar retur bertahap tidak kehilangan rupiah ketika seluruh barang dikembalikan.
- Retur mengurangi stok dan batch asal. Harga rata-rata persediaan yang masih tersisa dipertahankan; nilai kredit pemasok memakai harga pembelian asal. Status/qty penerimaan PO tetap mencatat barang yang pernah datang; retur tidak membuka kembali pesanan.
- Nilai retur memotong sisa utang terlebih dahulu. Kelebihannya dapat dicatat sebagai refund yang **sudah diterima** atau **refund tertunda** (Belum diterima). Contoh: sisa utang Rp30.000 dan retur Rp50.000 menghasilkan potongan utang Rp30.000 serta refund Rp20.000.
- Refund tunai menambah kas shift aktif; refund transfer memerlukan referensi. Pastikan dana diterima sebelum menyimpan. Refund tertunda dapat diterima sebagian, tercatat pada tagihan dan ringkasan utang/refund; lihat [BUSINESS-FEATURES.md](BUSINESS-FEATURES.md).
- Saldo/tagihan dan jumlah retur diperiksa kembali saat penyimpanan; perubahan setelah dialog dibuka mengharuskan muat ulang.
- Retur stok membutuhkan rincian batch penerimaan yang dicatat setelah pembaruan. Tagihan saldo awal tidak memiliki hubungan batch untuk retur otomatis.
- Stok, batch, dokumen retur, saldo tagihan, kas dan audit disimpan dalam satu transaksi database. Riwayat tidak diedit/dihapus langsung.

## Kompatibilitas

Migrasi ke skema 8 membuat backup pra-migrasi melalui mekanisme yang sudah ada. Aplikasi skema 7 tidak dapat membuka database skema 8. Helper restore juga menyertakan migrasi baru. Tidak ada migrasi yang dijalankan terhadap data toko selama pengerjaan fitur ini.

Kompilasi tidak membuktikan perilaku migrasi, keuangan, printer atau antarmuka saat dijalankan. Pengujian fitur baru dan regresi dilanjutkan pada tahap pengujian yang terpisah; installer belum dibangun ulang.
