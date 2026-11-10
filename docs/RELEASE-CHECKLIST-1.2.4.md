# Checklist kandidat HeePOS 1.2.4 / skema 6

Kandidat uji, 10 November 2026. Gunakan PC/VM khusus dan data sintetis/salinan.
Checklist ini tidak menyatakan pengujian perangkat/VM sudah lulus.

## Perubahan khusus kandidat

- [ ] Upgrade 1.2.3/skema 5: backup pra-migrasi terbentuk; transaksi, stok, batch, kas dan poin utuh; skema menjadi 6.
- [ ] Riwayat harga produk lama menampilkan Saldo awal migrasi, tanpa mengarang harga lama. Editor, impor, stok masuk dan PO menghasilkan harga sebelum/sesudah yang benar.
- [ ] Riwayat harga dapat dibuka untuk produk nonaktif; navigasi setelah 100 catatan tidak mengulang/melewatkan catatan pada data yang tidak berubah.
- [ ] Cetak PO draf/parsial/selesai/batal ke A4/PDF dan printer: nama panjang, pemasok, harga, total, qty diterima dan sisa; PO panjang mengalir ke beberapa halaman.
- [ ] Penerimaan PO parsial: qty 0 dilewati, qty berlebih ditolak, expiry opsional/berbeda disimpan melalui penerimaan terpisah, stok dan batch FEFO sesuai.
- [ ] Opname: kosong berarti belum dihitung, 0 dihitung nol, hasil tanpa selisih tetap tersimpan.
- [ ] Simpan draf, tutup aplikasi dan buka kembali: catatan dan hasil hitung tetap, stok belum berubah. Lanjutkan draf dan selesaikan hanya satu kali.
- [ ] Stok berubah setelah hitung: penyelesaian ditolak. Hitung Ulang mengosongkan seluruh hasil di dialog; hitung kembali lalu simpan/selesaikan.
- [ ] Edit draf yang sama dari dua dialog/instance: revisi lama ditolak. Perubahan tidak tersimpan mendapat konfirmasi saat dialog ditutup.
- [ ] Filter/halaman sesi, cetak draf (penanda stok belum disesuaikan), dan cetak hasil selesai.
- [ ] Restore backup skema 2–6: data lama dicadangkan, riwayat harga/draf skema 6 utuh; trigger tambahan/definisi resmi yang diubah ditolak.
- [ ] Binary skema 5 menolak salinan skema 6. Rollback memakai backup pra-migrasi, bukan database yang sudah dimigrasi.

## Lingkungan dan perangkat

- [ ] Install baru sebagai pengguna biasa pada Windows bersih tanpa .NET tambahan; silent install tidak membuka aplikasi.
- [ ] Upgrade dari 1.2.1/1.2.2/1.2.3, restore aplikasi/installer, silent restore valid/invalid dan uninstall yang mempertahankan data.
- [ ] Update lengkap memakai manifest/signature/hash valid; manifest, signature atau installer yang diubah ditolak.
- [ ] Disk penuh, USB terputus, file terkunci dan folder tanpa izin: tidak merusak data/cadangan valid terakhir.
- [ ] Matikan VM/listrik sebelum/sesudah commit serta saat penggantian database; periksa stok, batch dan integritas.
- [ ] Printer thermal 58/80 mm dan A4 fisik; scanner USB cepat/berulang.
- [ ] PIN/TOTP/reset bantuan pada ponsel pemilik; QRIS nominal kecil pada dua bank/e-wallet dan settlement dana.
- [ ] Authenticode app/helper/installer dan Smart App Control/SmartScreen.
- [ ] Trial satu hari; rekonsiliasi kas/stok/poin/retur/void dan restore backup pada salinan.
- [ ] CI remote untuk revisi final berhasil; catatan kandidat sebelumnya tertahan anggaran Actions.
- [ ] Petunjuk/screenshot operator ditinjau pada perangkat toko.

Runner installer: [INSTALLER-QA.md](INSTALLER-QA.md), gunakan fixture matriks skema 2–6 dan installer 1.2.4. Jangan jalankan runner installer pada akun Windows/data toko aktif.

Catat tanggal/penguji, OS/build, versi asal/tujuan, SHA256, langkah, expected/actual,
PASS/FAIL/BLOCKED, serta log/screenshot untuk setiap kasus. Pengujian lokal otomatis
dan render WPF tidak menggantikan uji manual, perangkat fisik atau VM bersih.
