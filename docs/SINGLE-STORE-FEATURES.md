# Pengembangan fitur single-store

10 November 2026. Source pengembangan skema 7, belum menjadi paket kandidat baru. Installer 1.2.4 tetap skema 6. Data uji sintetis; database toko aktif tidak digunakan.

## Poin member

Buka **Member → Aturan Poin** (PIN pemilik jika aktif). Default tetap Rp10.000 belanja per poin dan Rp100 potongan per poin; keduanya bilangan bulat 1–1.000.000.000. Perolehan dibulatkan ke bawah dari total akhir setelah diskon termasuk pajak. Setelah perubahan, muat ulang halaman Kasir. Keranjang yang masih memakai aturan lama ditolak saat commit.

Pilih member lalu **Riwayat Poin** untuk melihat saldo awal, perolehan, penukaran dan pembalikan retur/void, dengan referensi invoice serta saldo sesudahnya. Navigasi 100 catatan per halaman. Poin yang sudah dipakai dapat menyebabkan saldo negatif ketika sumbernya diretur; saldo negatif tidak dapat ditukar. Retur memakai poin asli, bukan aturan terkini.

Migrasi menulis saldo awal yang diberi label; riwayat sebelum migrasi tidak direkonstruksi. Profil member tidak dapat menimpa saldo poin atau belanja dari data editor yang sudah lama.

## Rekening transfer

Kelola daftar rekening di **Pengaturan → Bayar**. Kasir wajib memilih tujuan transfer, termasuk pada dialog **Pembayaran Terpisah**. Nomor rekening dan nama penerima disalin sebagai detail pada baris pembayaran serta dicetak di struk. Mengubah daftar rekening kemudian tidak mengubah transaksi lama. Pembayaran tetap dikonfirmasi manual.

## Laporan tambahan

Di halaman **Laporan**, gunakan tombol Pembelian, Member, Stok Saat Ini atau Transfer per Rekening. Laporan dibuka sebagai teks yang dapat disalin dan dicetak/PDF melalui dialog printer Windows. Tombol Ekspor Excel yang sudah ada tetap untuk laporan penjualan.

- Pembelian: PO berdasarkan tanggal pesanan; status, nilai pesanan, nilai diterima kumulatif dan sisa. Total mengecualikan PO batal. Ini bukan laporan pembayaran pemasok atau penerimaan berdasarkan tanggal kedatangan.
- Member: saldo poin/status/total belanja saat dimuat, termasuk member nonaktif, serta perolehan/penukaran bersih dalam periode (retur/void negatif, saldo awal dikecualikan).
- Stok: posisi saat ini, status aktif, stok minimum, jumlah kedaluwarsa dan valuasi stok × harga beli rata-rata. Periode tidak berlaku; tidak merekonstruksi persediaan historis.
- Transfer: transaksi penjualan aktif dalam periode, detail rekening historis dan ringkasan nominal bruto per rekening. Void dikecualikan; nominal belum dikurangi retur dan bukan bukti settlement bank. Rekening lama yang belum dicatat tidak direkonstruksi.

Pratinjau dan hasil cetak memakai data snapshot yang sama. Pemuatan berjalan di worker, dapat dibatalkan antarbaris; query SQLite yang sedang berjalan tetap ditunggu.

## Verifikasi

- Build Release dengan warning sebagai error: 0 warning/error.
- Smoke STA FromMemory: 489 pemeriksaan lulus.
- Matriks restore sintetis skema 2–7: 67 pemeriksaan lulus, termasuk saldo awal migrasi dan pemulihan ledger skema 7.
- Regresi: penggantian aturan lintas instance, keranjang lama, pembalikan poin asli setelah perubahan aturan, rollback ledger/retur/stok, edit profil lama, rekening pada struk, batas periode laporan dan pembatalan.
- Render dialog riwayat poin, aturan, transfer campuran dan pratinjau stok diperiksa di `installer/output/qa-single-store/`.

Interaksi operator lengkap dan printer fisik belum diuji. Installer belum dibangun ulang. Backup pra-migrasi dibuat otomatis; binary skema 6 tidak dapat membuka database skema 7. Rollback memerlukan backup pra-migrasi.
