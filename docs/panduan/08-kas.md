# 8. Kas dan shift

[Daftar panduan](README.md) · [Sebelumnya](07-member-kasbon.md) · [Berikutnya: Riwayat dan retur](09-riwayat-retur.md)

Menu **Kas** mencatat uang di laci. Penjualan tunai hanya bisa dilakukan saat shift terbuka; QRIS dan transfer tetap bisa tanpa shift.

![Kas](../images/kas.png)

## Satu hari kerja

1. **Buka Kas**: isi modal awal.
2. Berjualan. Penjualan tunai tercatat otomatis.
3. **Kas Masuk** / **Kas Keluar** untuk uang di luar penjualan (nominal harus lebih dari 0).

   ![Kas masuk](../images/kas-masuk.png)

4. **Cetak X** / **PDF X**: ringkasan sementara tanpa menutup shift.
5. **Tutup Kas**: hitung uang fisik dan masukkan jumlahnya. Aplikasi menampilkan selisih.

   ![Tutup shift](../images/kas-tutup-shift.png)

Pada **RIWAYAT SHIFT · 30 HARI TERAKHIR**, pilih shift lalu **Cetak Z shift terpilih** atau **PDF Z shift terpilih**.

## Hitung pecahan, tutup buta, dan serah terima

- **Hitung Buta (Tutup)** menghitung uang fisik per pecahan tanpa menampilkan kas seharusnya; selisih baru muncul setelah disimpan.
- **Serah Terima Shift** mencatat operator penerima, menutup shift lama, dan membuka shift baru dengan kas awal hasil hitungan.
- **Selisih per Operator** menampilkan ringkasan selisih kas dan penjualan per operator selama 30 hari.

Detail di [panduan fitur lokal & LAN](15-fitur-lokal-lan.md).

## Laci kas

**Buka Laci** membuka laci secara manual dan tercatat di riwayat aktivitas. Laci juga bisa terbuka otomatis saat pembayaran tunai; atur di [Pengaturan → Struk](11-pengaturan.md#struk).

> Biaya toko sebaiknya dicatat di [Laporan → Catat Biaya](10-laporan.md#biaya-operasional). Jangan dicatat lagi sebagai Kas Keluar agar tidak terhitung dua kali.
