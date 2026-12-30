# 12. Backup, pemulihan, dan pembaruan

[Daftar panduan](README.md) · [Sebelumnya](11-pengaturan.md) · [Berikutnya: Pemecahan masalah](13-pemecahan-masalah.md)

## Kunci backup: yang paling penting

Database dan backup dienkripsi dengan berkas `backup.key`. **Bila kunci hilang, data tidak bisa dibuka oleh siapa pun.**

Di folder data HeePOS, `backup.key` lokal dilindungi Windows DPAPI untuk akun dan komputer tersebut. Untuk cadangan atau memulihkan di komputer lain, gunakan **Ekspor Kunci Backup** yang menghasilkan file `backup.key` mentah 32 byte yang portabel, atau **Ekspor Kunci Backup (Terkunci Kata Sandi)** yang menghasilkan file terenkripsi PBKDF2-SHA256 + AES-256-GCM. File terenkripsi dapat dibuka lewat tombol **Pulihkan dari Backup** di aplikasi (aplikasi meminta kata sandi) atau langsung di wizard installer pada halaman **Kata Sandi Kunci Backup** (atau parameter `/RESTOREKEYPASSWORD` untuk instalasi senyap); `tools/Decrypt-BackupKey.ps1` juga tersedia untuk dekripsi manual. Setelah masuk, pemilik diingatkan mengekspor kunci sampai selesai dilakukan. Simpan salinannya di tempat aman, terpisah dari komputer toko.

![Kunci backup](../images/backup-kunci.png)

## Mengatur backup

**Pengaturan → Backup**:

![Backup](../images/pengaturan-backup.png)

- **Pilih Folder**: sebaiknya drive atau disk lain.
- Batas ruang (awalnya 200 GB), dengan peringatan pada 80%.
- Interval otomatis 15–1440 menit (awalnya 24 jam); juga saat aplikasi dibuka dan ditutup.
- Hapus backup lama otomatis (awalnya 30 hari).
- **Simpan Pengaturan Backup**.

- **Simpan Pengaturan Backup** pada **Pengaturan → Backup** juga menyimpan daftar folder tujuan tambahan (satu folder per baris) dan opsi **Salin otomatis backup terbaru ke semua folder tujuan setelah backup berhasil** (aktif secara bawaan). Status terakhir tiap tujuan (`OK`/`GAGAL`, waktu, pesan) ditampilkan di sana; folder tujuan juga dapat diatur di menu **Data & Ekspor**.
- Backup yang berhasil disalin otomatis ke semua tujuan dengan verifikasi SHA-256. Bila satu folder (mis. USB lepas atau share offline) gagal, backup lokal tetap sukses dan peringatan ditampilkan; kegagalan tidak menghentikan salinan ke tujuan lain.

## Ekspor laporan otomatis

Di **Pengaturan → Backup**, kartu **EKSPOR LAPORAN OTOMATIS** dapat mengekspor workbook Excel laporan penjualan (Ringkasan, Harian, Produk Terlaris, Pembayaran) secara berkala ke folder lokal, USB, atau network share tanpa internet.

- Centang **Aktifkan ekspor laporan otomatis**, pilih **Folder tujuan ekspor laporan**, isi **Interval ekspor (menit)** (15–10080, bawaan 1440), **Periode laporan (hari)** (1–365, bawaan 1; selalu hari lengkap yang berakhir kemarin), dan **Retensi laporan (hari)** (0 = simpan semua, bawaan 30). Centang **Sertakan PDF ringkasan di samping Excel** untuk menghasilkan PDF A4 selain workbook Excel. Klik **Simpan Pengaturan Ekspor**.
- File Excel bernama `Laporan-YYYYMMDD-YYYYMMDD.xlsx` dan PDF ringkasan bernama `Laporan-YYYYMMDD-YYYYMMDD.pdf`; ekspor berjalan saat aplikasi dibuka, setiap menit saat jatuh tempo, dan saat aplikasi ditutup. File laporan lama yang dibuat aplikasi dan melewati masa retensi dihapus otomatis; file lain di folder tidak disentuh. Bila folder tujuan tidak tersedia, kegagalan dicatat dan file laporan lama tidak dihapus; ekspor dicoba lagi pada pemeriksaan berikutnya.
- **Ekspor Laporan Sekarang** membuat workbook saat itu juga untuk periode yang dipilih, tanpa menunggu interval.
- Status ekspor terakhir dan folder tujuan tampil di kartu tersebut; aktivitas sukses/gagal tercatat di audit.

| Tombol | Fungsi |
| --- | --- |
| **Backup Sekarang** | Buat backup saat ini juga (dan salin otomatis ke tujuan bila aktif) |
| **Ekspor Kunci Backup** | Ekspor `backup.key` mentah portabel (file lokal di folder data dilindungi DPAPI) |
| **Ekspor Kunci Backup (Terkunci Kata Sandi)** | Ekspor kunci mentah terbungkus kata sandi (PBKDF2-SHA256 + AES-256-GCM) |
| **Salin Backup ke USB** | Salin backup terbaru dengan verifikasi. Ada pengingat tiap 7 hari (0 = mati) |
| **Enkripsi Backup Lama** | Enkripsi backup dari versi lama |
| **Pulihkan dari Backup** | Kembalikan data |

## Memulihkan data

**Dari aplikasi:** **Pulihkan dari Backup**, pilih berkas `.db`, periksa ringkasannya, lalu setujui. Data sekarang disalin dulu ke folder `sebelum-restore-*`, kemudian aplikasi menutup. Buka kembali.

**Saat memasang di komputer baru:** pilih berkas `.db` di halaman **Pulihkan Data** dan `backup.key` di halaman **Kunci Backup**.

## Memperbarui aplikasi

Aplikasi dapat memeriksa rilis baru dari dua sumber:

- **GitHub Releases** (default instalasi baru): centang **Ambil pembaruan langsung dari GitHub Releases** di **Pengaturan → Tentang**. Repositori bawaan `herayafpm/heepos`; repositori harus publik dan memiliki rilis dengan aset installer, `update.json`, dan `update.json.sig`.
- **Folder lokal/USB/jaringan**: siapkan satu folder berisi tiga berkas dari pembuat aplikasi: installer, `update.json`, dan `update.json.sig`; hapus centang GitHub lalu pilih folder sumber.

1. **Pengaturan → Tentang**, pilih sumber pembaruan.
2. **Periksa Pembaruan**.
3. **Pasang Pembaruan**. Untuk GitHub, installer diunduh dengan progress (dapat dibatalkan) lalu tanda tangan dan checksum diverifikasi; aplikasi menutup, memasang, lalu terbuka lagi.

![Tentang](../images/pengaturan-tentang.png)

Data toko tidak dihapus, tetapi buat backup dulu. Berkas yang tanda tangan atau checksum-nya tidak cocok akan ditolak. Saat skema data berubah, database lama disalin otomatis menjadi `pos-sebelum-update-*`. Versi lama tidak bisa membuka data yang sudah ditingkatkan. Pengguna HeePOS 1.6.0 harus memasang 1.6.1 atau versi lebih baru secara manual sekali karena kunci pembaruan berubah. Setelah rotasi kunci diselesaikan pada 1.18.0, pengguna versi 1.16.0 atau lebih lama yang belum pernah memasang 1.17.0 juga perlu memasang installer 1.17.0/1.18.0 secara manual sekali. Prosedur upgrade dan rollback lengkap ada di [runbook migrasi & rollback](../MIGRASI-ROLLBACK.md).
