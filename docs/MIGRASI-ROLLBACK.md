# Migrasi, upgrade, dan rollback data HeePOS

Dokumen ini adalah runbook untuk upgrade aplikasi, migrasi skema database, dan
rollback yang aman. **Migrasi skema bersifat satu arah**: binary versi lama
menolak database yang skemanya lebih baru. Rollback karena itu selalu memakai
cadangan pra-upgrade, bukan membuka database baru dengan aplikasi lama.

Status: versi 1.11.1 memakai skema **22**. Jalankan prosedur ini pada salinan/VM
terlebih dahulu bila memungkinkan.

## 1. Lokasi penting

| Item | Lokasi |
|---|---|
| Folder data | `%LOCALAPPDATA%\HeePOS` (atau path dari variabel lingkungan `HEEPOS_DATA`) |
| Database utama | `<folder data>\pos.db` (SQLCipher) |
| Database outlet terpisah | `<folder data>\outlets\<KODE>\pos.db` |
| Kunci backup/database | `<folder data>\backup.key` |
| Backup terjadwal/manual | folder yang diatur di **Pengaturan → Backup** (bawaan `Documents\Backup HeePOS`) |
| Backup otomatis sebelum migrasi | `<folder data>\pos-sebelum-update-<yyyyMMdd-HHmmss>.db` |
| Cadangan sebelum restore | `<folder data>\sebelum-restore-<timestamp>-<id>\pos.db` |
| Log aplikasi | folder log di bawah folder data |

Catatan penting:

- `backup.key` wajib ada untuk membuka database dan backup terenkripsi. Tanpa
  kunci ini data tidak dapat dipulihkan.
- Database outlet terpisah di `outlets/<KODE>/pos.db` **tidak otomatis menjadi
  satu berkas dengan backup database utama**. Pastikan setiap database outlet
  yang dipakai ikut dicadangkan/dipulihkan sesuai panduan 15.
- Backup dibuat dengan kontainer terenkripsi `HEEPOS-BACKUP-2` pada versi
  terkini. Gunakan installer/app versi rollback yang dapat membaca format
  tersebut; jika ragu, uji restore di VM/folder terpisah lebih dulu.

## 2. Sebelum upgrade (wajib)

1. Umumkan jendela maintenance; minta kasir berhenti bertransaksi dan tidak
   menutup paksa aplikasi.
2. Pastikan semua shift kas sudah ditutup atau dicatat statusnya.
3. Di semua terminal, biarkan antrean sinkronisasi terkirim ke host
   (**Sinkronkan Sekarang** hingga tidak ada antrean/konflik). Catat konflik
   yang belum selesai.
4. Sebagai pemilik: **Pengaturan → Backup → Backup Sekarang**.
5. **Ekspor Kunci Backup** dan simpan `backup.key` di media terpisah dari
   komputer toko.
6. Salin backup terbaru dan `backup.key` ke media/folder lain (USB, network
   share, atau penyimpanan di luar PC). Verifikasi ukuran dan waktu berkas.
7. Untuk setiap outlet dengan database terpisah, buat backup database outlet
   terkait melalui aplikasi/outlet aktif dan salin juga `pos.db` outlet bila
   diperlukan sebagai cadangan darurat.
8. Catat versi aplikasi, skema database, versi Windows, checksum installer
   (`SHA256SUMS.txt`), tanggal, dan nama penguji.
9. Pastikan daya listrik stabil, ruang disk cukup, dan installer baru tersedia
   bersama `SHA256SUMS.txt` (serta `update.json`/`update.json.sig` untuk update
   otomatis).

## 3. Upgrade

### Jalur manual

1. Jalankan installer versi baru (`HeePOS-Setup-<versi>.exe`).
2. Pilih upgrade biasa; jangan pilih opsi yang menghapus data.
3. Setelah aplikasi dibuka, migrasi skema berjalan otomatis. Sebelum migrasi,
   aplikasi membuat `pos-sebelum-update-<timestamp>.db`.
4. Login sebagai pemilik dan periksa data kritis.

### Jalur pembaruan otomatis

Hanya paket dengan `update.json` dan `update.json.sig` valid yang diterima.
Aplikasi memverifikasi signature dan SHA256, menutup aplikasi, menjalankan
installer senyap, lalu membuka kembali. Backup pra-migrasi tetap dibuat oleh
aplikasi sebelum migrasi skema.

### Verifikasi pasca-upgrade

- [ ] Versi aplikasi dan skema sesuai rilis.
- [ ] Login pemilik, operator, dan PIN/TOTP berfungsi.
- [ ] Jumlah produk, member, penjualan terakhir, shift, dan saldo kas sesuai.
- [ ] Laporan penjualan/laba/stok terbuka dan angkanya wajar.
- [ ] Backup baru dapat dibuat dan muncul di folder backup.
- [ ] Setiap outlet terpisah dapat dibuka dan datanya sesuai.
- [ ] Host LAN melayani terminal; terminal dapat sinkron; tidak ada konflik
      atau antrean macet.
- [ ] Printer, scanner, dan QRIS diuji singkat bila perangkat tersedia.
- [ ] File `pos-sebelum-update-*.db` ada di folder data.

## 4. Rollback

### Kapan rollback diperlukan

Gunakan rollback bila upgrade menyebabkan kegagalan fungsional yang tidak dapat
segera diperbaiki, data tidak terbaca, atau migrasi gagal. Hentikan transaksi
lebih dulu; jangan biarkan terminal terus menjual ke host yang sedang di-rollback.

### Prinsip

- **Jangan** membuka database skema baru dengan binary lama; aplikasi akan
  menolaknya. Ini disengaja untuk mencegah kerusakan data.
- **Jangan** mengedit database untuk menurunkan `user_version` skema.
- Rollback = pasang kembali binary lama + pulihkan cadangan pra-upgrade dengan
  `backup.key` yang benar.
- Jangan menimpa backup asli; restore dilakukan dari salinan.

### Langkah rollback

1. Hentikan semua transaksi dan tutup semua terminal/aplikasi.
2. Salin seluruh folder data saat ini ke folder arsip, misalnya
   `%LOCALAPPDATA%\HeePOS-gagal-<tanggal>`, untuk investigasi. Jangan menghapus
   `backup.key` lama.
3. Siapkan cadangan yang akan dipakai:
   - backup manual sebelum upgrade, **atau**
   - `pos-sebelum-update-<timestamp>.db` bila ingin kembali tepat sebelum
     migrasi.
4. Pasang installer versi lama yang stabil. Jika installer mendukung restore,
   gunakan halaman **Pulihkan Data** dan **Kunci Backup**; jika tidak, pasang
   dulu lalu gunakan **Pulihkan dari Backup** di aplikasi.
5. Pilih berkas backup dan `backup.key` yang benar. Aplikasi akan memvalidasi
   backup, membuat cadangan `sebelum-restore-*`, lalu mengganti database secara
   atomik.
6. Buka aplikasi dan verifikasi data seperti checklist pasca-upgrade.
7. Untuk outlet dengan database terpisah, ulangi pemulihan pada database
   outlet masing-masing. Jangan menukar database utama dengan database outlet.
8. Buka kembali host LAN, periksa antrean terminal. Jika terminal sempat
   berjualan offline selama rollback, jangan hapus database terminal; selesaikan
   antrean/konflik sesuai prosedur sinkronisasi setelah host stabil.

### Jika restore gagal

- Aplikasi/installer harus berhenti tanpa mengubah data aktif atau berkas
  backup sumber.
- Periksa kecocokan `backup.key`, integritas berkas, ruang disk, dan izin
  folder. File yang terkunci harus dilepas lalu restore dicoba ulang.
- Jangan menandai restore berhasil sebelum aplikasi dapat dibuka dan data
  terverifikasi.

## 5. Uji latihan rollback (wajib sebelum produksi)

Latihan berikut cukup dilakukan pada VM/salinan data, bukan data toko aktif:

- [ ] Restore backup valid ke folder kosong dan ke instalasi yang sudah ada.
- [ ] Restore dengan kunci salah ditolak tanpa meninggalkan database target.
- [ ] Restore dari berkas rusak/bukan SQLite ditolak.
- [ ] Restore saat berkas sedang terkunci ditolak lalu berhasil setelah
      dikunci dilepas.
- [ ] Backup skema lama berhasil dimigrasikan ke skema 22.
- [ ] Binary lama menolak database skema 22 tanpa mengubah berkas.
- [ ] Rollback ke versi sebelumnya memakai backup pra-upgrade berhasil dan data
      terverifikasi.
- [ ] Rollback multi-outlet memulihkan database utama dan database outlet
      secara terpisah.
- [ ] Restore lintas mesin dengan `backup.key` berhasil.
- [ ] Laporan `tools/VerifyRelease.ps1 -RequireSigned` (bila signing tersedia)
      dan checksum installer dicocokkan sebelum distribusi.

## 6. Bukti yang disimpan

Untuk setiap upgrade/rollback, simpan: tanggal dan penguji, versi asal/tujuan,
skema, checksum installer, salinan `backup.key` di tempat aman terpisah, lokasi
backup, langkah aktual, hasil verifikasi, log aplikasi, dan screenshot bila ada.
Jangan pernah memasukkan `backup.key`, kunci privat, atau data pelanggan ke
repositori.
