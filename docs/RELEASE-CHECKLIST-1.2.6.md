# Checklist kandidat HeePOS 1.2.6 / skema 11

Kandidat uji, 10 November 2026. Gunakan PC/VM khusus dan data sintetis/salinan.
Checklist ini tidak menyatakan pengujian perangkat/VM sudah lulus.

## Perubahan khusus kandidat

- [ ] Bangun ulang installer 1.2.6 dari source terbaru; perubahan setelah commit `eca288f`
  (shift tunai, setup pemilik, navigasi, log, setting, performa) ikut terpaket.
- [ ] Upgrade dari skema 7/8/9/10: backup pra-migrasi terbentuk; transaksi, stok, batch, kas,
  poin, utang, biaya, kerugian stok, dan pengaturan utuh; skema menjadi 11.
- [ ] Penjualan tunai tanpa shift ditolak tanpa mutasi stok/batch; QRIS/transfer tetap bisa.
  Penjualan tunai dengan shift terbuka mencatat kas bersih ke drawer dan masuk laporan X/Z.
- [ ] Instalasi tanpa akun operator meminta pembuatan Pemilik pertama; menutup dialog
  menutup aplikasi. Login kasir membatasi menu ke Kasir, Riwayat, dan Kas.
- [ ] Halaman pemilik yang dipilih kasir ditolak dengan pesan; UI tidak menampilkan pilihan
  halaman terlarang.
- [ ] Error pada aksi dialog dan error UI muncul di `AppLog` serta tetap tampil ke operator.
- [ ] Folder sumber dan checkbox pemeriksaan pembaruan otomatis tersimpan setelah aplikasi
  ditutup dan dibuka kembali.
- [ ] Saran belanja tetap terbuka saat satu produk berubah/tidak lagi memenuhi kriteria;
  draf PO dengan snapshot lama tetap ditolak.
- [ ] Opname: daftar awal 250 baris, cari produk di luar daftar lewat nama/barcode, isi 0
  dihitung, kosong berarti belum dihitung, draf/resume dan penyelesaian tetap benar.
- [ ] Purchase Order: cari produk lewat nama/barcode, tambah baris, ubah qty/harga, total,
  dan simpan draf.
- [ ] Laporan biaya operasional dan penjualan per kasir menampilkan progres dan dapat
  dibatalkan; data yang tampil setelah selesai konsisten.
- [ ] Keranjang tersimpan: daftar maksimal 100 terbaru, revisi lama ditolak, checkout
  mengonsumsi keranjang atomik.
- [ ] Restore backup skema 2–11: data lama dicadangkan, skema 11 valid, trigger/view resmi
  diverifikasi; file rusak/future-schema ditolak.
- [ ] Binary skema 10 menolak salinan skema 11. Rollback memakai backup pra-migrasi.

## Lingkungan dan perangkat

- [ ] Install baru sebagai pengguna biasa pada Windows bersih tanpa .NET tambahan; silent
  install tidak membuka aplikasi.
- [ ] Upgrade dari 1.2.1–1.2.6, restore aplikasi/installer, silent restore valid/invalid,
  dan uninstall yang mempertahankan data.
- [ ] Update lengkap memakai manifest/signature/hash valid; manifest, signature, atau
  installer yang diubah ditolak.
- [ ] Disk penuh, USB terputus, file terkunci, dan folder tanpa izin: data/cadangan valid
  terakhir tidak rusak.
- [ ] Matikan VM/listrik sebelum/sesudah commit serta saat penggantian database; periksa
  stok, batch, dan integritas.
- [ ] Printer thermal 58/80 mm dan A4 fisik; scanner USB cepat/berulang.
- [ ] PIN/TOTP/reset bantuan pada ponsel pemilik; QRIS nominal kecil pada dua bank/e-wallet
  dan settlement dana.
- [ ] Authenticode app/helper/installer dan Smart App Control/SmartScreen.
- [ ] Trial satu hari; rekonsiliasi kas/stok/poin/retur/void/biaya/kerugian dan restore
  backup pada salinan.
- [ ] CI remote untuk revisi final berhasil.

Catat tanggal/penguji, OS/build, versi asal/tujuan, SHA256, langkah, expected/actual,
PASS/FAIL/BLOCKED, serta log/screenshot untuk setiap kasus. Pengujian lokal otomatis dan
render WPF tidak menggantikan uji manual, perangkat fisik, atau VM bersih.
