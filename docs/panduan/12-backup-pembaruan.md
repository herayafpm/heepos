# 12. Backup, pemulihan, dan pembaruan

[Daftar panduan](README.md) · [Sebelumnya](11-pengaturan.md) · [Berikutnya: Pemecahan masalah](13-pemecahan-masalah.md)

## Kunci backup: yang paling penting

Database dan backup dienkripsi dengan berkas `backup.key`. **Bila kunci hilang, data tidak bisa dibuka oleh siapa pun.**

Setelah masuk, pemilik diingatkan mengekspor kunci sampai selesai dilakukan. Simpan salinannya di tempat aman, terpisah dari komputer toko.

![Kunci backup](../images/backup-kunci.png)

## Mengatur backup

**Pengaturan → Backup**:

![Backup](../images/pengaturan-backup.png)

- **Pilih Folder**: sebaiknya drive atau disk lain.
- Batas ruang (awalnya 200 GB), dengan peringatan pada 80%.
- Interval otomatis 15–1440 menit (awalnya 24 jam); juga saat aplikasi dibuka dan ditutup.
- Hapus backup lama otomatis (awalnya 30 hari).
- **Simpan Pengaturan Backup**.

| Tombol | Fungsi |
| --- | --- |
| **Backup Sekarang** | Buat backup saat ini juga |
| **Ekspor Kunci Backup** | Salin `backup.key` |
| **Salin Backup ke USB** | Salin backup terbaru dengan verifikasi. Ada pengingat tiap 7 hari (0 = mati) |
| **Enkripsi Backup Lama** | Enkripsi backup dari versi lama |
| **Pulihkan dari Backup** | Kembalikan data |

## Memulihkan data

**Dari aplikasi:** **Pulihkan dari Backup**, pilih berkas `.db`, periksa ringkasannya, lalu setujui. Data sekarang disalin dulu ke folder `sebelum-restore-*`, kemudian aplikasi menutup. Buka kembali.

**Saat memasang di komputer baru:** pilih berkas `.db` di halaman **Pulihkan Data** dan `backup.key` di halaman **Kunci Backup**.

## Memperbarui aplikasi

Siapkan satu folder (USB atau folder jaringan) berisi tiga berkas dari pembuat aplikasi: installer, `update.json`, dan `update.json.sig`.

1. **Pengaturan → Tentang**, pilih folder sumber pembaruan.
2. **Periksa Pembaruan**.
3. **Pasang Pembaruan**. Aplikasi menutup, memasang, lalu terbuka lagi.

![Tentang](../images/pengaturan-tentang.png)

Data toko tidak dihapus, tetapi buat backup dulu. Berkas yang tanda tangan atau checksum-nya tidak cocok akan ditolak. Saat skema data berubah, database lama disalin otomatis menjadi `pos-sebelum-update-*`. Versi lama tidak bisa membuka data yang sudah ditingkatkan.
