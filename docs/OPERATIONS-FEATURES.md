# Pembatalan biaya, kerugian stok dan belanja ulang

Source pengembangan 10 November 2026, **skema 11**. Installer 1.2.5 tetap memakai skema 7 dan belum mencakup fitur ini. Uji otomatis, interaksi aplikasi, migrasi/restore dan perangkat ditunda sesuai arahan pengguna. Kompilasi tidak membuktikan kelulusan pengujian tersebut. Database toko aktif tidak dipakai.

## Pembatalan biaya operasional

Pemilik membuka **Laporan → Riwayat / Batalkan Biaya**. Periode mengikuti tanggal pencatatan biaya, bukan tanggal pembatalan. Pilih periode lalu Muat ulang; tersedia navigasi 100 catatan per halaman dan pilihan menyertakan biaya yang sudah dibatalkan. Pilih baris lalu **Rincian / Batalkan** untuk melihat informasi atau membatalkannya.

- Alasan pembatalan wajib. Konfirmasikan dana sudah kembali atau pencatatan perlu dikoreksi; PIN pemilik diminta jika aktif.
- Biaya tunai dikembalikan seluruh nominalnya ke **shift yang sedang terbuka**, termasuk jika shift pengeluaran semula sudah ditutup. Buka shift dahulu dan pastikan kas fisik sesuai. Laporan Z dan saldo penutupan shift lama tidak diubah.
- Biaya transfer tidak mengubah drawer; referensi pengembalian atau koreksi wajib diisi. Aplikasi hanya mencatat, tidak memindahkan dana bank.
- Satu biaya hanya dapat dibatalkan sekali. Catatan asli, alasan, referensi, waktu, pemilik dan shift pembatalan tetap disimpan. Riwayat dapat dibuka kembali.
- Biaya dan pembatalannya menjadi dua kejadian laporan: biaya positif pada tanggal pencatatan, pembatalan negatif pada tanggal pembatalan. Contoh: biaya Rp100.000 pada Oktober dibatalkan November; biaya Oktober tetap Rp100.000, pembalik November −Rp100.000. Periode November dapat memiliki biaya bersih negatif.
- Pencatatan pembatalan, koreksi kas dan audit berada dalam satu transaksi database. Kegagalan tidak meninggalkan koreksi kas parsial.

## Barang rusak, hilang dan kedaluwarsa

Pemilik membuka **Stok**, memilih produk lalu **Catat Kerugian**. Pilih batch asal, jenis Rusak/Hilang/Kedaluwarsa, jumlah dalam **satuan dasar** serta alasan kejadian. Periksa nilai kerugian lalu simpan. PIN pemilik diminta jika aktif.

- Jumlah harus bulat positif dan tidak melebihi stok produk maupun sisa batch pilihan. Satu catatan untuk satu batch; ulangi bila melibatkan beberapa batch.
- Pilih batch sesuai barang fisik. Batch yang belum memiliki tanggal tetap ditandai Belum diketahui; periksa tanggal pada kemasan. Jenis Kedaluwarsa menolak batch dengan tanggal yang masih di masa depan; tanggal hari ini diperbolehkan.
- Nilai kerugian = jumlah × **harga beli rata-rata produk saat pencatatan**. Bukan harga jual atau biaya batch asal. Nilai tersimpan bersama nama/barcode/satuan/tanggal batch dan identitas pemilik. Perubahan profil atau harga berikutnya tidak mengubah laporan historis. Produk dengan harga beli nol menghasilkan nilai kerugian nol; periksa harga sebelum mencatat.
- Stok produk dan batch pilihan berkurang bersama catatan kerugian, pergerakan stok dan audit. Tidak mengubah kas, utang pemasok atau harga rata-rata persediaan yang tersisa.
- Perubahan stok, harga beli, satuan atau batch selama formulir dibuka mengharuskan tutup dan buka kembali. Tidak ada pengurangan stok diam-diam dari snapshot lama.
- **Stok → Riwayat Kerugian** dan **Laporan → Kerugian Stok** menyediakan periode dan halaman 100 catatan. Laporan/cetak/PDF mencakup seluruh catatan dalam periode, dengan ringkasan per jenis dan rincian batch, nilai, alasan serta pemilik. Pemuatan laporan berjalan di worker dan dapat dibatalkan antarbaris.
- **Laporan → Biaya Operasional** menampilkan biaya bersih, kerugian stok tercatat dan hasil setelah keduanya. Laba kotor penjualan tetap memakai aturan laporan penjualan. Koreksi stok umum dan kerugian sebelum fitur ini tidak otomatis direkonstruksi sebagai kerugian.
- Catatan kerugian tidak diedit/dihapus melalui antarmuka. Jangan mencatat pengurangan yang sama lagi di Koreksi Stok atau opname.

## Saran belanja ulang

Pemilik membuka **Pembelian → Saran Belanja Ulang**. Daftar mencakup produk aktif dengan stok **kurang dari atau sama dengan stok minimum**. Cari nama/barcode, atur pengali 1–10 (default 2), lalu Muat ulang.

Rumus:

```text
target = maksimum(1, stok minimum × pengali)
sisa PO = jumlah dasar yang belum diterima dalam PO Draf/Dipesan/Diterima sebagian
saran = maksimum(0, target − stok saat ini − sisa PO)
```

Contoh: minimum 10 pcs, pengali 2, stok 4 dan sisa pesanan 6 → target 20, saran beli **10 pcs**. Jika stok minimum nol, target minimum 1 dipakai untuk produk yang habis.

- Sisa PO dihitung dari **semua pemasok**, termasuk draf, dalam satuan dasar. Misalnya sisa 1 dus isi 12 dihitung 12 pcs. PO diterima penuh atau dibatalkan tidak ikut dihitung. Setelah draf dibuat, jumlahnya langsung masuk perhitungan sisa PO pada pemuatan berikutnya. Jika draf tak jadi dibeli, batalkan melalui alur PO.
- Pilih pemasok aktif, centang produk, dan ubah Jumlah beli bila perlu. **Pilih halaman** mencentang produk dengan saran positif. Qty nol tidak dapat disimpan; jumlah positif boleh disesuaikan pemilik meskipun berbeda dari saran.
- Satu draf berisi maksimal 100 produk dari halaman saat ini dan satu pemasok yang dipilih. Pilihan/jumlah tidak dibawa saat muat ulang atau pindah halaman. Untuk pemasok lain atau halaman berikutnya buat draf terpisah. Produk belum memiliki pemetaan pemasok otomatis.
- Harga perkiraan memakai harga beli rata-rata per satuan dasar. Konfirmasi menampilkan pemasok, jumlah produk dan perkiraan nilai. Periksa/ubah harga dan jumlah di tab Purchase Order sebelum ditandai dipesan. Fitur tidak memesan ke pemasok secara otomatis.
- Simpan memvalidasi ulang sesi pemilik, status pemasok, produk, stok, minimum, harga, satuan dan sisa PO di dalam transaksi pembuatan draf. Jika berubah, muat ulang saran dahulu. Pembuatan draf tidak mengubah stok, kas atau utang; penerimaan/pembayaran tetap melalui alur Pembelian.
- Nilai dan konversi memakai aritmetika bilangan bulat yang menolak overflow. Audit saran belanja dan pembuatan PO disimpan bersama; gagal simpan tidak meninggalkan PO parsial.

## Kompatibilitas dan status

Migrasi skema 11 ditambahkan pada aplikasi dan helper restore melalui sumber migrasi bersama. Mekanisme backup sebelum migrasi tetap digunakan. Binary skema lama tidak dapat membuka database skema 11; kembali ke binary lama membutuhkan backup yang cocok.

Build Release aplikasi dan helper restore diperiksa dengan warning sebagai error. Uji otomatis/runtime/migrasi/restore, interaksi operator, scanner/printer dan pembuatan installer baru belum dilakukan untuk fitur ini.
