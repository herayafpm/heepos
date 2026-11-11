# Checklist HeePOS 1.2.8 / skema 12

Status: validasi otomatis dan simulasi VM lokal lulus; validasi perangkat/eksternal belum.

## Sudah lulus lokal

- [x] Locked restore, build Release, 0 warning/0 error.
- [x] 67 unit test xUnit + coverage (line 24,42% / branch 16,56%).
- [x] 578 smoke dengan database SQLCipher.
- [x] 102 matriks restore skema 2–12.
- [x] Migrasi database plaintext ke SQLCipher, rekey lintas kunci, backup berlapis.
- [x] Barcode timbangan harga/berat, impor PLU Excel, dan PDF langsung (unit test).
- [x] Tombol PDF di laporan, PO, opname, X/Z, struk Riwayat, dan dialog pembayaran.
- [x] ACL `backup.key` dibatasi ke pengguna aktif saat dibuat/disalin.
- [x] Installer 1.2.8 dikompilasi; `SHA256SUMS.txt` cocok.
- [x] `e_sqlcipher.dll` dan PdfSharp ada di publish/helper.
- [x] VM Windows 10 Pro 19045 bersih: install 1.2.7, upgrade 1.2.8, SQLCipher, snapshot, dan uninstall.
- [x] Install/uninstall per-user non-elevated di host tanpa UAC.
- [x] `PosRestoreTool.exe` self-contained: kunci benar/salah/hilang, rekey, dan restore di atas database lama.
- [x] Installer `/RESTOREFILE` + `/RESTOREKEY`: kunci benar berhasil, kunci salah ditolak tanpa instalasi.
- [x] 6 simulasi listrik mati software dan runner smoke STA FromMemory lulus.

## Belum dijalankan

- [ ] Re-run CI GitHub setelah budget Actions tersedia.
- [ ] Build dengan sertifikat Authenticode produksi; uji SmartScreen/SAC.
- [ ] Restore dari paket installer di VM Windows bersih (host sudah diuji).
- [ ] Buka database plaintext lama dari toko nyata; pastikan `pos-sebelum-enkripsi-*` dan data utuh.
- [ ] Restore backup dari komputer lain secara fisik dengan `backup.key`; pastikan rekey dan data utuh.
- [x] Uji kunci salah/hilang: database harus menolak dibuka dengan pesan jelas.
- [ ] Uji barcode timbangan dengan printer timbangan nyata (mode harga dan berat).
- [ ] Uji halaman Backup Key wizard klik-through pada mesin bersih.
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
- Laporan teks memakai PDF teks yang dapat dipilih; struk tetap PDF berbasis gambar.
