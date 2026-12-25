# Checklist Uji Lapangan P0: Perangkat, LAN, dan Restore

Dokumen ini adalah checklist eksekusi untuk membuktikan HeePOS siap dipakai di
toko nyata. **Checklist ini belum lulus** sampai setiap butir diisi tanggal,
penguji, lingkungan, bukti (log/screenshot/video), dan status
`PASS`/`FAIL`/`BLOCKED`. Jangan menandai satu butir lulus hanya dari uji unit,
smoke test, atau verifikasi paket.

Gunakan data sintetis atau salinan data, bukan data toko aktif. Untuk pengujian
yang berisiko (restore, rollback, installer, firewall), gunakan VM/PC khusus
yang dapat dibuang dan simpan snapshot sebelum mulai.

## 0. Identitas pengujian

| Item | Isi |
|---|---|
| Tanggal / penguji | |
| Versi HeePOS / skema | 1.11.1 / 22 |
| Installer & SHA256 | |
| Windows (edisi, build, arsitektur) | |
| Peran (pemilik/kasir/admin) | |
| Lokasi / nama toko uji | |
| Folder bukti | |

## 1. Baseline otomatis

Jalankan sebelum uji manual. Semua harus lulus atau dicatat sebagai kegagalan
terpisah. Perintah membutuhkan .NET 10 SDK, PowerShell 7 (`pwsh`), dan Inno
Setup 6.

```powershell
dotnet restore HeePOS.slnx --locked-mode --nologo
dotnet build HeePOS.slnx -c Release --no-restore --nologo -warnaserror
pwsh -NoProfile -File tests/RunUnitTests.ps1 -Configuration Release
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -Configuration Release -NoBuild
pwsh -NoProfile -STA -Command '& ./tests/RunSmokeTest.ps1 -Configuration Release -NoBuild -TestArguments @("--release-restore", (Join-Path (Get-Location) "installer/output/restore-matrix-manual"))'
pwsh -NoProfile -File tools/CheckPowerShellScripts.ps1
pwsh -NoProfile -File tools/VerifyRelease.ps1
pwsh -NoProfile -File tests/PackagingVerificationSelfTest.ps1
```

- [ ] Locked restore lulus.
- [ ] Build Release `-warnaserror` lulus (0 warning, 0 error).
- [ ] xUnit lulus — jumlah: ____
- [ ] Smoke test lulus — jumlah: ____
- [ ] Matriks restore skema lama → 22 lulus — jumlah: ____
- [ ] `CheckPowerShellScripts.ps1` lulus.
- [ ] `VerifyRelease.ps1` lulus; status manifest/Authenticode dicatat.
- [ ] `PackagingVerificationSelfTest.ps1` lulus.

## 2. Perangkat toko fisik

Catat merek/model, koneksi (USB/Bluetooth/network), driver, dan setelan
Windows. Ulangi minimal pada satu PC kasir yang representatif.

| ID | Kasus | Langkah inti | Kriteria lulus | Status | Bukti |
|---|---|---|---|---|---|
| HW-01 | Printer struk 58 mm | Cetak struk penjualan tunai, QRIS, retur, cetak ulang, salinan | Karakter rapi, nominal/total benar, tidak terpotong, cut-off benar | BELUM | |
| HW-02 | Printer struk 80 mm | Sama seperti HW-01 | Sama; margin dan lebar kertas sesuai | BELUM | |
| HW-03 | Printer A4 | Cetak laporan/rekap, label barcode, struk PDF | Halaman lengkap, Unicode benar, tidak ada data hilang | BELUM | |
| HW-04 | Scanner USB | Scan produk, barcode tidak dikenal, scan berulang cepat, barcode timbangan | Karakter masuk benar, Enter berfungsi, tidak ada duplikasi/race | BELUM | |
| HW-05 | Timbangan | Produk berPLU timbangan, berat berbeda, barcode tidak valid | Harga/qty sesuai berat, pembulatan benar, produk salah ditolak | BELUM | |
| HW-06 | Laci kas | Buka laci saat bayar tunai dan kas masuk/keluar | Laci terbuka tepat waktu, tidak terbuka pada metode non-tunai | BELUM | |
| HW-07 | Layar pelanggan / monitor kedua | Buka mode Kasir + layar pelanggan, transaksi panjang, diskon, QRIS | Tampilan terbaca, total sinkron, tidak crash saat monitor dicabut | BELUM | |
| HW-08 | QRIS nyata | Nominal kecil pada dua bank/e-wallet berbeda; verifikasi manual kasir; refund manual | Kasir dapat menandai lunas, mutasi benar, bukti pembayaran cocok | BELUM | |
| HW-09 | Authenticator/TOTP | Enroll, login, token kedaluwarsa, replay, ganti perangkat | Token valid diterima, replay/kedaluwarsa ditolak | BELUM | |
| HW-10 | SmartScreen/SAC | Jalankan installer dan aplikasi di PC bersih | Pengguna mendapat langkah jelas; tidak crash; catat status signature | BELUM | |
| HW-11 | Daya listrik / proses mati | Putus daya/hentikan proses saat commit transaksi dan saat update | Transaksi committed utuh, yang belum commit hilang wajar, DB dapat dibuka | BELUM | |
| HW-12 | Media penuh / USB lepas | Backup ke drive penuh, lepas USB saat backup/restore | Gagal jelas, backup valid terakhir tetap ada, tidak ada klaim sukses palsu | BELUM | |

## 3. Jaringan LAN dan multi-outlet

Siapkan minimal satu host dan dua terminal pada jaringan toko (Wi-Fi/switch)
yang sebenarnya, termasuk aturan Windows Firewall yang akan dipakai.

| ID | Kasus | Langkah inti | Kriteria lulus | Status | Bukti |
|---|---|---|---|---|---|
| LAN-01 | Pairing host + 2 terminal | Host LAN port 47777, kode pasangan; terminal alamat IP host; izinkan firewall privat | Kedua terminal terdaftar, katalog terbaca, status tersambung | BELUM | |
| LAN-02 | Penjualan online | Transaksi di tiap terminal saat host aktif | Penjualan, shift, stok, dan laporan host benar; tidak dobel | BELUM | |
| LAN-03 | Offline local-first | Matikan host/jaringan saat terminal menjual; hidupkan lagi | Terminal tetap menjual, antrean outbox terkirim otomatis, tidak ada duplikasi | BELUM | |
| LAN-04 | Kirim ulang/idempoten | Matikan jaringan saat pengiriman, sambung ulang berulang | `sync_uuid` mencegah duplikasi penjualan/shift/transfer | BELUM | |
| LAN-05 | Firewall nyata | Uji dari jaringan privat vs publik; buka/tutup port | Perilaku sesuai panduan; tidak salah mengklaim aman di jaringan publik | BELUM | |
| LAN-06 | TLS + pin | Aktifkan TLS host/terminal, pairing pertama, buat ulang sertifikat host | Terminal menolak fingerprint berubah; reset pin/pairing memulihkan | BELUM | |
| LAN-07 | Dasbor pemilik dari ponsel | Buka `http://<IP>:47778/?code=<kode>` di Wi-Fi yang sama; ulangi HTTPS | Ringkasan tampil, hanya-baca, kode salah ditolak; catat peringatan sertifikat | BELUM | |
| LAN-08 | Konflik master | Ubah produk yang sama di host dan terminal dengan jam berbeda | Konflik terdeteksi, muncul di Riwayat Konflik, resolusi manual berfungsi | BELUM | |
| LAN-09 | Multi-outlet database terpisah | Buat outlet + database terpisah; terminal memakai kode outlet; transaksi; dasbor `?outlet=KODE` | Database di `outlets/<KODE>/pos.db`; data terisolasi; laporan/dasbor per outlet benar | BELUM | |
| LAN-10 | Backup/restore outlet terpisah | Backup/restore database outlet terkait; bandingkan dengan database utama | Hanya database outlet yang berubah; database utama tidak tertimpa | BELUM | |
| LAN-11 | Jam host/terminal | Uji selisih jam beberapa menit | Catat dampak LWW; tidak ada kehilangan data tanpa jejak konflik | BELUM | |
| LAN-12 | Outage saat transaksi | Putus jaringan tepat saat checkout dan saat sinkron | Tidak ada transaksi hilang/dobel; status antrean jelas | BELUM | |

## 4. Backup, restore, dan rollback

Ikuti juga [runbook migrasi & rollback](MIGRASI-ROLLBACK.md). Gunakan salinan
data dan VM/PC terpisah.

| ID | Kasus | Langkah inti | Kriteria lulus | Status | Bukti |
|---|---|---|---|---|---|
| RB-01 | Backup manual | Backup Sekarang; periksa berkas dan ukuran | Backup terbentuk, valid, dapat diverifikasi | BELUM | |
| RB-02 | Ekspor kunci | Ekspor `backup.key`, simpan terpisah, catat checksum | Kunci dapat dibaca aplikasi target; tanpa kunci restore ditolak | BELUM | |
| RB-03 | Restore di PC sama | Restore backup valid melalui aplikasi | Data pulih; `sebelum-restore-*` terbentuk; sumber tidak berubah | BELUM | |
| RB-04 | Restore lintas mesin | PC bersih + installer + backup + `backup.key` | Login, produk, member, penjualan, kas, pengaturan pulih | BELUM | |
| RB-05 | Kunci salah/hilang | Restore dengan kunci salah dan tanpa kunci | Ditolak sebelum database target dibuat/diganti | BELUM | |
| RB-06 | Berkas rusak/asing | Restore file bukan SQLite, tabel hilang, FK rusak | Ditolak; data aktif dan backup sumber utuh | BELUM | |
| RB-07 | File terkunci | Pegang koneksi saat restore, lalu lepas | Ditolak saat terkunci; berhasil saat dicoba ulang | BELUM | |
| RB-08 | Rollback skema | Upgrade data ke skema 22, coba buka dengan binary lama | Binary lama menolak tanpa mengubah data | BELUM | |
| RB-09 | Rollback penuh | Pasang versi lama + restore backup pra-upgrade | Data sesuai sebelum upgrade; verifikasi laporan/kas/stok | BELUM | |
| RB-10 | Restore multi-outlet | Restore database utama dan outlet terpisah | Masing-masing pulih; tidak tertukar | BELUM | |
| RB-11 | Update otomatis | Update dari rilis publik/folder dengan manifest bertanda tangan | Signature/hash diverifikasi; data utuh; backup pra-migrasi ada | BELUM | |
| RB-12 | Update rusak | Ubah manifest/signature/installer | Ditolak sebelum pemasangan; data utuh | BELUM | |

## 5. Uji operasional satu hari

- [ ] Satu hari penuh transaksi campuran (tunai, QRIS, transfer, kasbon,
      retur, void, diskon, voucher) di PC/VM uji.
- [ ] Rekonsiliasi penjualan, pembayaran, kas shift, stok, batch, dan poin.
- [ ] Backup otomatis berjalan sesuai interval dan retensi.
- [ ] Tidak ada error yang tidak tertangani di log aplikasi.
- [ ] Operator dapat menyelesaikan alur tanpa intervensi pengembang.

## 6. Format temuan

Catat setiap kegagalan dengan format berikut:

```text
ID kasus:
Status: FAIL/BLOCKED
Versi/skema:
Lingkungan (PC, Windows, perangkat, jaringan):
Langkah reproduksi:
Hasil yang diharapkan:
Hasil aktual:
Log/screenshot/video:
Dampak:
Tiket perbaikan:
```

## 7. Kriteria lulus P0

P0 uji lapangan dinyatakan lulus hanya jika:

1. Semua butir HW, LAN, dan RB berstatus `PASS` (atau ada pengecualian tertulis
   yang disetujui pemilik).
2. Tidak ada kegagalan terbuka yang menyebabkan kehilangan data, duplikasi
   transaksi, atau kebocoran kunci.
3. Bukti tersimpan dan dapat ditelusuri ke versi/checksum installer yang diuji.
4. Checklist ini ditandatangani penguji dan pemilik.
