# Checklist HeePOS 1.3.0 / skema 13

Status: validasi otomatis dan uji installer di Windows Sandbox lulus; validasi perangkat, tampilan, dan signing belum.

## Sudah lulus

- [x] Build Release (solusi, target Windows): 0 warning/0 error.
- [x] 258 tes xUnit lulus di Windows (`tests/RunUnitTests.ps1`, 20 Desember 2026).
- [x] 578 pemeriksaan smoke lulus di Windows (`tests/RunSmokeTest.ps1`).
- [x] 201 tes non-WPF lulus di Linux dengan database SQLCipher asli.
- [x] Checkout barcode timbangan mode Harga dan per-kg mode Berat (tes repository + `ScaleBarcodeTests`).
- [x] Kunci publik token bantuan tertanam; override env/file ditolak.
- [x] Impor Excel: satuan dasar produk lama tidak berubah; PLU bentrok dilewati per baris.
- [x] `build-installer.ps1` menghasilkan `HeePOS-Setup-1.3.0.exe`; ukuran/SHA256 dicatat di `RELEASE-1.3.0.md`.
- [x] Kompilasi `HeePOS.iss` dengan ISCC tanpa error (`Indonesian.isl`; pesan yang belum diterjemahkan memakai English).
- [x] `tests/InstallerTest.ps1` di Windows Sandbox: 51 pemeriksaan lulus (termasuk restore skema 2–13 dengan `/RESTOREKEY`).

## Belum dijalankan

### Paket
- [ ] `tools/VerifyRelease.ps1` lulus; `SHA256SUMS.txt` cocok. (Semua cek lulus kecuali `update.json` belum ada.)
- [ ] Upgrade 1.2.8 → 1.3.0 di VM Windows bersih: data utuh, aplikasi terbuka, uninstall tidak menghapus data. (Sandbox: aplikasi terbuka, migrasi 12 → 13 selesai, uninstall aman; isi data belum dicek di layar.)

### Perangkat (di PC toko)
- [ ] **Laci kas:** Pengaturan → Struk → pilih printer dan pin → *Uji Buka Laci* membuka laci.
- [ ] Bayar tunai di kasir: laci terbuka otomatis; bayar QRIS/transfer: laci tidak terbuka.
- [ ] Tombol *Buka Laci* di layar kas membuka laci dan tercatat di audit (`drawer.open`).
- [ ] Printer tanpa laci/printer mati: kasir menampilkan pesan, penjualan tetap tersimpan.
- [ ] **USB:** *Salin ke USB* menyalin backup terbaru; berkas cocok SHA-256; pengingat 7 hari muncul dan dapat ditunda.
- [ ] **Timbangan mode Berat per kg:** atur `scale.price_per` = kg, scan label nyata; harga di keranjang dan struk = gram × harga/kg ÷ 1000.
- [ ] **Timbangan mode Harga:** scan label berisi harga; transaksi dapat dibayar tunai dan QRIS.
- [ ] Peringatan pembulatan harga beli muncul untuk produk timbangan (PLU terisi, satuan gram).
- [ ] **Wizard `backup.key`:** muncul saat masuk di mesin bersih, ekspor ke USB berhasil dan diverifikasi, pengingat berhenti setelah selesai.

### Keamanan dan rilis
- [ ] Authenticode produksi untuk aplikasi, helper restore, dan installer; uji SmartScreen/SAC.
- [ ] Buat `update.json.sig` (`tools/SignUpdate.ps1`) dan uji update end-to-end.
- [ ] Re-run CI GitHub.
- [x] Tag/release GitHub `v1.3.0` (pre-release) + installer dan checksum.

## Catatan

- Harga beli produk timbangan tetap rupiah bulat per gram (selisih maksimum sekitar Rp500/kg); keputusan disengaja.
- `backup.key` membuka database utama dan backup; simpan salinannya terpisah dari komputer.

## Tambahan (installer bahasa dan konversi gram)

- [ ] Jalankan installer di Windows berbahasa Indonesia dan Inggris; halaman Pulihkan Data dan Kunci Backup tampil benar.
- [ ] Instalasi senyap `/LANG=en` dan `/LANG=id` dengan `/RESTOREFILE` + `/RESTOREKEY` tetap memulihkan data.
- [ ] Label mode Harga pada produk satuan gram: stok berkurang sesuai gram, struk menampilkan berat.

## Tampilan (perlu dicek mata di Windows)

- [ ] Menu samping: tombol Ganti Operator / Kelola Akun / Label / Grosir / Backup berjarak rapi.
- [ ] Baris tombol di Laporan, Stok, dan paginasi (Sebelumnya/Berikutnya) berjarak.
- [ ] Kolom isian: placeholder dan teks ketikan mulai di posisi horizontal yang sama; tampilan fokus (border ungu + glow) dan hover.
- [ ] Placeholder PIN (Masukkan PIN, PIN baru, Ulangi PIN) sejajar dengan titik PIN yang diketik.
- [ ] Dialog bentukan kode (Pemasok, Utang, Akun, Aturan Harga, Satuan, Penerimaan PO, Kerugian Stok): placeholder muncul, label bergaya, tombol terakhir berwarna utama.
- [ ] Menu **Beranda** (akun pemilik): kartu angka, grafik 7 hari, dan daftar peringatan tampil benar; kasir tidak melihat menu ini.
- [ ] Laporan → **Stok Lambat / Mati**: pilih periode 30–90 hari; daftar, modal tertahan, dan tombol Cetak/PDF di jendela laporan tampil benar.
- [ ] Kasbon: Member → **Batas Kasbon** (pemilik) isi mis. 100.000; di Kasir pilih member itu → opsi pembayaran **Kasbon** muncul dan sisa batas tampil; transaksi melebihi sisa batas ditolak.
- [ ] Kasbon: **Terima Kasbon** Tunai (butuh shift terbuka; muncul sebagai "Pembayaran Kasbon" di Kas) dan Transfer (wajib referensi); nominal melebihi utang ditolak.
- [ ] Kasbon: void transaksi kasbon dan retur sebagian menurunkan utang; **Riwayat Kasbon** dan laporan **Piutang Kasbon** cocok dengan saldo; struk mencantumkan metode Kasbon.
- [ ] Upgrade database skema 12 → 13 di VM: data lama utuh, kolom **Utang Kasbon** di Member bernilai 0.
- [ ] Kasbon bayar terpisah: member berbatas, Bayar Terpisah → isi Kasbon + Tunai; kolom Kasbon hanya muncul untuk member berbatas; kasbon melebihi sisa batas ditolak; utang bertambah sebesar porsi kasbon saja.
- [ ] Terima Kasbon: setelah berhasil, dialog menawarkan cetak bukti pembayaran; isi (member, nominal, sisa utang) benar.
- [ ] Laporan → **Laba per Produk**: pendapatan, modal, laba, dan persen margin per produk cocok dengan hitungan manual untuk beberapa transaksi (termasuk satu retur).
- [ ] Beranda: member berutang tanpa aktivitas >30 hari muncul sebagai peringatan "Kasbon lama".
- [ ] Member berutang → **Ingatkan via WA**: WhatsApp terbuka dengan pesan berisi nama toko, nama member, dan nominal utang; tombol nonaktif bila tidak berutang.
- [ ] Jendela laporan operasional → **Simpan Excel**: file terbuka di Excel, baris dipecah per kolom, tidak ada pesan galat.
