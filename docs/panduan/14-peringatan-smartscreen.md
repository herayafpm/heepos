# 14. Peringatan SmartScreen saat memasang

[Daftar panduan](README.md) · [Sebelumnya: Pemecahan masalah](13-pemecahan-masalah.md)

Installer HeePOS belum ditandatangani secara digital, sehingga Windows belum mengenali penerbitnya dan dapat menampilkan peringatan. Lanjutkan **hanya bila** file berasal dari penyedia HeePOS atau halaman rilis resminya.

Teks tombol di bawah dapat sedikit berbeda, tergantung versi dan bahasa Windows.

## 1. Pastikan file asli (disarankan)

1. Buka folder tempat installer disimpan.
2. Klik kanan area kosong, pilih **Buka di Terminal** (*Open in Terminal*).
3. Ketik perintah berikut, lalu tekan Enter:

   ```powershell
   Get-FileHash .\HeePOS-Setup-1.22.0.exe
   ```

4. Cocokkan kode **Hash** dengan kode SHA256 di halaman rilis atau file `SHA256SUMS.txt`. Huruf besar atau kecil tidak berpengaruh.

Bila kodenya **berbeda**, jangan jalankan file itu. Hapus, lalu unduh ulang.

## 2. Jika peringatan muncul saat mengunduh

**Microsoft Edge** (pesan "tidak umum diunduh"):

1. Di daftar unduhan, arahkan kursor ke file, klik **⋯**.
2. Pilih **Simpan** (*Keep*).
3. Bila ditanya lagi, klik **Tampilkan lainnya** lalu **Tetap simpan** (*Keep anyway*).

**Google Chrome:** buka daftar unduhan, lalu pilih **Simpan** (*Keep*).

## 3. Jika muncul "Windows melindungi PC Anda"

Kotak biru ini (*Windows protected your PC*) muncul saat installer dijalankan.

1. Klik **Info selengkapnya** (*More info*).
2. Pastikan **Aplikasi** berisi `HeePOS-Setup-1.22.0.exe`. **Penerbit** tertulis tidak dikenal; ini wajar karena belum ditandatangani.
3. Klik **Tetap jalankan** (*Run anyway*).

Pemasangan lalu berjalan seperti biasa. Lanjutkan ke [Instalasi](01-instalasi.md#memasang-aplikasi).

### Tombol "Tetap jalankan" tidak ada

1. Tutup peringatan.
2. Klik kanan file installer → **Properti** (*Properties*).
3. Di tab **Umum**, centang **Buka blokir** (*Unblock*) bila ada, lalu klik **OK**.
4. Jalankan installer lagi.

Bila tetap tidak bisa, komputer mungkin diatur oleh administrator. Hubungi pengelola komputer.

## 4. Jika yang memblokir Smart App Control

Cirinya: pesan menyebut **Smart App Control** (*Kontrol Aplikasi Pintar*) dan **tidak ada** tombol untuk melanjutkan. Langkah di atas tidak berlaku.

- Pasang di komputer yang Smart App Control-nya tidak aktif, atau minta versi bertanda tangan.
- Mematikan Smart App Control tidak disarankan. Di sebagian versi Windows, fitur ini tidak dapat dinyalakan lagi tanpa reset Windows.

Status fitur ini ada di **Keamanan Windows → Kontrol aplikasi & browser**.

## Yang tidak perlu dilakukan

- Jangan mematikan antivirus atau SmartScreen untuk seluruh komputer.
- Bila antivirus menyatakan file berbahaya (bukan sekadar "tidak dikenal"), jangan lanjutkan. Hubungi penyedia HeePOS.
