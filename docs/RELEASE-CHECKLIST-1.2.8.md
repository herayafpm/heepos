# Checklist HeePOS 1.2.8 / skema 12

Status: validasi otomatis lokal lulus; validasi eksternal belum.

## Sudah lulus lokal

- [x] Locked restore, build Release, 0 warning/0 error.
- [x] 61 unit test xUnit + coverage.
- [x] 578 smoke dengan database SQLCipher.
- [x] 102 matriks restore skema 2–12.
- [x] Migrasi database plaintext ke SQLCipher, rekey lintas kunci, backup berlapis.
- [x] Barcode timbangan harga/berat, impor PLU Excel, dan PDF langsung (unit test).
- [x] Tombol PDF di laporan, PO, opname, X/Z, struk Riwayat, dan dialog pembayaran.
- [x] ACL `backup.key` dibatasi ke pengguna aktif saat dibuat/disalin.
- [x] Installer 1.2.8 dikompilasi; `SHA256SUMS.txt` cocok.
- [x] `e_sqlcipher.dll` dan PdfSharp ada di publish/helper.

## Belum dijalankan

- [ ] Re-run CI GitHub setelah budget Actions tersedia.
- [ ] Build dengan sertifikat Authenticode produksi; uji SmartScreen/SAC.
- [ ] Install bersih, upgrade dari 1.2.7, uninstall, dan data lama dipertahankan.
- [ ] Buka database plaintext lama di komputer uji; pastikan `pos-sebelum-enkripsi-*` dan data utuh.
- [ ] Restore backup 1.2.8 dari komputer lain dengan `backup.key`; pastikan rekey dan data utuh.
- [ ] Uji kunci salah/hilang: database harus menolak dibuka dengan pesan jelas.
- [ ] Uji barcode timbangan dengan printer timbangan nyata (mode harga dan berat).
- [ ] Uji Simpan PDF untuk laporan, PO, opname, X/Z, dan struk; buka hasil di PDF viewer.
- [ ] Uji impor Excel dengan kolom PLU dan PLU ganda.
- [ ] Verifikasi ACL `backup.key` pada akun Windows nyata.
- [ ] Printer thermal 58/80/A4, scanner USB, QRIS dua bank/e-wallet.
- [ ] Pemutusan listrik/hardware saat commit, backup, dan migrasi enkripsi.
- [ ] Volume >100.000 transaksi dan penggunaan jangka panjang.
- [ ] Buat `update.json.sig` dan uji update end-to-end.
- [ ] Tag/release GitHub + lampiran installer dan checksum.

## Catatan

- Paket standar `HeePOS-Setup-1.2.8.exe` saat ini `NotSigned`.
- `backup.key` membuka database utama dan backup; cadangkan terpisah dari folder data.
  ACL membatasi file ke pengguna aktif; rotasi/escrow belum tersedia.
- PDF berbasis gambar (bukan teks yang dapat dipilih).
