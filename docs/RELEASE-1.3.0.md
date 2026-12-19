# Kandidat HeePOS 1.3.0 / skema 13

Tanggal: 19 Desember 2026.

Kandidat uji, bukan rilis produksi. Menambahkan laci kas otomatis, wizard ekspor
`backup.key`, pengingat salinan backup ke USB, harga jual per kg untuk barcode timbangan
mode Berat, serta perbaikan checkout mode Harga dan kunci token bantuan. Skema database naik ke **13**
(kasbon pelanggan: kolom `members.credit_limit` dan tabel `member_credit_entries`; backup pra-migrasi otomatis,
binary lama tidak dapat membuka database skema 13).

## Paket

- Installer `installer/output/HeePOS-Setup-1.3.0.exe` **belum dibangun**; bangun di Windows
  dengan `pwsh -NoProfile -File build-installer.ps1`.
- Ukuran dan SHA256 dicatat di sini setelah build (`SHA256SUMS.txt` ikut diperbarui otomatis):
  - Ukuran: _(isi setelah build)_
  - SHA256: _(isi setelah build)_
- Versi aplikasi, helper restore, dan installer: 1.3.0.0. Skema database: 13.

Checklist validasi: [RELEASE-CHECKLIST-1.3.0.md](RELEASE-CHECKLIST-1.3.0.md).

## Perubahan utama

### Perbaikan

- **Barcode timbangan mode Harga kini dapat dibayar.** Sebelumnya harga dari barcode ditolak
  saat checkout. Kini harga divalidasi terhadap PLU produk; barang timbangan tidak dapat
  disimpan di keranjang tersimpan atau diganti satuannya.
- **Keamanan token bantuan (reset PIN):** kunci publik penanda tangan token kini tertanam di
  aplikasi sebagai resource. Override lewat variabel lingkungan/file dihapus, sehingga
  pihak yang menguasai komputer toko tidak dapat mengganti kunci verifikasi.
- **Impor Excel:** satuan dasar produk lama tidak diubah dari file (baris diberi catatan), dan
  PLU yang sudah dipakai produk lain dilewati per baris. Sebelumnya keduanya menggagalkan
  seluruh impor dengan pesan galat database.

### Fitur baru

- **Harga per kg untuk mode Berat** (Pengaturan → Toko, `scale.price_per`): harga jual
  disimpan per kg, total baris = gram × harga ÷ 1000 dibulatkan ke rupiah. Editor produk
  menampilkan peringatan pembulatan harga beli per gram (selisih maksimum sekitar Rp500/kg;
  harga beli pecahan sengaja tidak diimplementasikan karena seluruh uang bertipe rupiah bulat).
- **Wizard ekspor `backup.key`:** pengingat saat masuk sampai kunci diekspor; salinan
  diverifikasi sebelum dinyatakan berhasil.
- **Pengingat salin backup ke USB** (Pengaturan → Backup): backup terbaru disalin ke media
  eksternal, diverifikasi SHA-256, interval pengingat default 7 hari dan dapat ditunda.
- **Laci kas otomatis** (Pengaturan → Struk): pulsa ESC/POS dikirim ke printer struk setelah
  pembayaran tunai; tombol **Buka Laci** manual di layar kas dicatat di audit (`drawer.open`).

- **Installer dwibahasa** (Indonesia/English), mengikuti bahasa Windows; `/LANG=id|en` untuk instalasi senyap.
- **Konversi gram untuk label mode Harga:** pada produk berstok satuan gram, stok berkurang sebesar
  gram yang setara dengan harga label (harga ÷ harga per gram, atau × 1000 ÷ harga per kg).
- **Beranda** (pemilik): ringkasan penjualan, laba kotor, stok menipis, kedaluwarsa, utang pemasok, kas shift, dan grafik 7 hari.
- **Log:** pembukaan laci kas, ekspor kunci backup, dan salinan backup eksternal dicatat di `AppLog`.

## Verifikasi

- Build solusi Release: 0 warning, 0 error.
- **258 tes xUnit lulus di Windows** (20 Desember 2026); 201 tes yang tidak bergantung WPF juga lulus di Linux
  dengan database SQLCipher asli.
- **578 pemeriksaan smoke lulus di Windows.**
- Area baru tercakup tes: kunci publik/token, wizard `backup.key`, salinan USB, laci kas
  (pengirim disuntikkan), update, batch stok, Excel, PO, pemasok, keuangan pemasok, kas, member,
  biaya, kerugian stok, belanja ulang, riwayat harga, opname, dan pengaturan.

## Belum diuji

- Perangkat fisik: pulsa laci kas pada printer sebenarnya, salinan ke USB nyata, label timbangan
  nyata (mode Berat per kg).
- Installer 1.3.0, upgrade dari 1.2.8 di VM bersih, dan restore lintas mesin.
- Code signing produksi, `update.json.sig`, dan uji pembaruan end-to-end.

## Pembaruan dari 1.2.8

Jalankan installer 1.3.0 di atas 1.2.8; data dimigrasi otomatis dari skema 12 ke 13 (backup pra-migrasi dibuat lebih dulu; member lama berbatas kasbon 0 = kasbon tidak aktif).
Pengaturan baru memakai nilai bawaan: laci nonaktif, harga timbangan per gram (perilaku lama),
pengingat USB tiap 7 hari.
