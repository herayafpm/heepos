# Daftar periksa uji lapangan fisik dan rilis HeePOS

Dokumen ini dipakai sebelum rilis dianggap siap produksi. Isi **Status**, **Penguji/Tanggal**, dan **Bukti** pada setiap baris. Jangan menandai lulus tanpa bukti yang bisa diperiksa ulang. Untuk mencatat satu sesi pengujian gunakan [TEMPLATE-LOG-UJI-LAPANGAN.md](TEMPLATE-LOG-UJI-LAPANGAN.md); urutan gate rilis ada di [CHECKLIST-RILIS.md](CHECKLIST-RILIS.md) dan bukti rantai pasok di [PROVENANCE.md](PROVENANCE.md).

## Hasil otomatis yang sudah lulus (31 Desember 2026)

| Pemeriksaan | Hasil |
| --- | --- |
| xUnit + coverage | 433 lulus; baris 55,83%, cabang 41,96% |
| Smoke test | 683 pemeriksaan lulus |
| Matriks restore skema 2-22 | 173 pemeriksaan lulus (termasuk validasi kunci terenkripsi dengan kata sandi) |
| Simulasi listrik mati SQLite (`tests/PowerLossTest.ps1`) | Lulus |
| Uji beban 10.000 produk / 50.000 transaksi (`SmokeTest --perf 10000 50000`) | Lulus 22,6 detik: buat transaksi 3.243 ms, ringkasan 365 hari 69 ms, snapshot laporan 809 ms, ekspor Excel 266 ms, backup 7.838 ms, validasi backup 3.546 ms |
| Uji mandiri rotasi kunci manifest (`tests/UpdateKeyRotationSelfTest.ps1`) | Lulus: dual-sign `update.json.sig` + `.sig2`, verifikasi kunci lama/baru, pembersihan `.sig2` basi, override `HEEPOS_UPDATE_KEY`/`HEEPOS_UPDATE_KEY_NEXT`, penolakan kunci hilang |
| Uji mandiri keamanan kunci SupportTool (`tests/SupportKeySafetySelfTest.ps1`) | Lulus: penolakan folder repo, tidak menimpa kunci, ACL, verifikasi token `SupportTool.ps1` dan `PosSupportTool.exe` |
| Uji mandiri SBOM (`tests/SbomSelfTest.ps1`) | Lulus: CycloneDX 1.5, 37 komponen NuGet, metadata versi/commit, tanpa kunci privat |
| QA installer Windows Sandbox 1.22.0 (`tests/ui/Start-InstallerSandbox.ps1`) | 82 pemeriksaan: instal, restore v2-22, fixture invalid, kunci terenkripsi + `/RESTOREKEYPASSWORD` (salah ditolak, benar berhasil), uninstall, upgrade 1.21.0 -> 1.22.0 |
| Uji upgrade UI wizard 1.21.0 -> 1.22.0 (`tests/ui/Start-UiSandbox.ps1`) | Advanced 118, OpenApp 113, Clean 94 pemeriksaan lulus (data akun/produk/transaksi/kas tetap ada); ketiganya bagian QA rilis otomatis |
| Update dalam aplikasi 1.21.0 -> 1.22.0 (`tests/ui/Start-AppUpdateSandbox.ps1`) | Mode folder lokal/USB 35 pemeriksaan lulus: manifest/checksum, unduh/salin lokal, pasang senyap, buka ulang, login, data akun utuh. Mode GitHub pasca-rilis belum dapat dijalankan ulang pada host ini karena proses Windows Sandbox macet setelah rilis |
| Uji UI PIN step-up + kunci idle (`tests/ui/Start-AuditUxSandbox.ps1`) | 48 pemeriksaan lulus pada 1.22.0: aktivasi PIN + authenticator, PIN salah ditolak tanpa menutup dialog, Batal tidak menyimpan, PIN benar melanjutkan aksi, kunci otomatis 1 menit menutup dialog Voucher lalu menampilkan login, login ulang mengaktifkan kembali jendela utama |
| Uji UI dasbor web LAN (`tests/ui/Start-DashboardSandbox.ps1`) | 51 pemeriksaan lulus pada 1.22.0: token dasbor 20 karakter terpisah dari kode pasangan, kode pasangan ditolak 401 di dasbor, HTTP/HTTPS, `/api/summary`, HTML ringkasan + stok menipis, kode benar/salah/401, rate limit 429, outlet `CBG` database terpisah + 404 outlet tidak dikenal, nonaktifkan dasbor menghentikan layanan |
| Uji UI ekspor laporan terjadwal (`tests/ui/Start-ReportExportSandbox.ps1`) | 34 pemeriksaan lulus pada 1.22.0: aktifkan, folder, interval/periode/retensi, simpan, ekspor manual Excel + PDF valid, retensi menghapus 2 laporan lama, folder tidak valid gagal dengan pesan jelas tanpa mengubah laporan terbaru |
| Uji UI backup + kunci + backup lama + restore (`tests/ui/Start-BackupRestoreSandbox.ps1`) | 101 pemeriksaan lulus pada 1.22.0: ekspor `backup.key` mentah 32 byte terverifikasi, ekspor kunci terenkripsi kata sandi (dialog sandi, header `HEEPOS-BACKUP-KEY-AESGCM-1`, 103 byte) terverifikasi, kunci lokal terlindungi DPAPI, enkripsi backup lama plaintext, atur folder backup + tujuan valid/tidak valid, salin otomatis terverifikasi hash + status `GAGAL`, retensi menghapus backup lama, ubah data, restore lewat file picker, login ulang, data kembali; instance komputer baru tanpa kunci lokal memulihkan backup dengan kunci terenkripsi (kata sandi salah ditolak, benar berhasil) |
| Uji UI wizard restore installer (`tests/ui/Start-InstallerRestoreSandbox.ps1`) | 55 pemeriksaan lulus pada 1.22.0: fresh install interaktif, backup rusak ditolak di halaman Backup Key, backup `.db` terenkripsi + `backup.key` lintas komputer, kunci salah ditolak, halaman **Kata Sandi Kunci Backup** muncul untuk kunci terenkripsi (sandi salah ditolak, sandi benar melanjutkan restore), kunci impor dimigrasikan ke DPAPI saat aplikasi dibuka, nama toko + produk kembali di aplikasi |
| Uji UI LAN host + terminal (`tests/ui/Start-LanSyncSandbox.ps1`) | 133 pemeriksaan lulus pada 1.22.0: dua instance data terpisah, field rahasia per outlet terisi dan rahasia salah ditolak di lapisan enkripsi, opsi mode ketat kode pasangan lama sudah hilang, kode pasangan salah ditolak, TLS + pin, sinkron katalog dua arah, penjualan terminal tersinkron ke host, void dan retur parsial dari UI terminal tercermin di host (status dan stok), rotasi sertifikat + tolak pin lama + hapus pin, sinkron otomatis |
| Verifikasi paket (`tools/VerifyRelease.ps1`) | 22 pemeriksaan; manifest bertanda tangan; Authenticode `NotSigned` |
| Pipeline code signing `-RequireSigned` (sertifikat self-signed sementara) | 25 pemeriksaan; Authenticode `Valid` untuk installer/app/helper; artefak uji dihapus |

Hal-hal di bawah ini **belum bisa dibuktikan** oleh QA otomatis dan wajib diuji manual di perangkat/PC nyata.

## 1. Persiapan

- [ ] Gunakan PC/VM bersih dengan akun Windows standar (bukan administrator) untuk instalasi per pengguna.
- [ ] Siapkan salinan installer rilis, `SHA256SUMS.txt`, dan `backup.key` di media terpisah.
- [ ] Catat versi rilis, hash installer, versi Windows, dan nama penguji.

## 2. Printer thermal dan A4

| No | Skenario | Hasil diharapkan | Status | Bukti |
| --- | --- | --- | --- | --- |
| 2.1 | Cetak struk 58 mm setelah penjualan tunai | Teks tidak terpotong, total/kembalian benar, logo/QRIS (bila ada) terbaca | | foto struk |
| 2.2 | Cetak struk 80 mm dengan item banyak (minimal 20 baris) | Halaman lanjut rapi, footer tidak terpotong | | foto struk |
| 2.3 | Cetak ulang struk | Bertanda SALINAN, nomor invoice sama, tidak mengubah data | | foto struk |
| 2.4 | Cetak laporan penjualan PDF/A4 | Angka sama dengan layar, tidak ada kolom terpotong | | file PDF/foto |
| 2.5 | Cetak PO dan dokumen opname A4 panjang | Multi-halaman rapi, total dan status benar | | file PDF/foto |

## 3. Scanner barcode USB

- [ ] Mode keyboard wedge + Enter: scan produk langsung menambah keranjang tanpa klik kolom scan.
- [ ] Scan satuan tambahan (dus/pack) memotong stok dasar sesuai faktor konversi.
- [ ] Scan barcode tidak dikenal menampilkan pesan jelas tanpa merusak keranjang.
- [ ] Scan cepat beberapa produk berurutan tidak ada item hilang/tertukar; scanner dengan suffix Tab/Enter didukung.
- [ ] Barcode duplikat/barang nonaktif ditolak dengan pesan yang bisa ditindaklanjuti.

Bukti: catat merek/model scanner, jenis suffix, dan video singkat/log bila gagal.

## 4. Timbangan dan barcode EAN-13

- [ ] Barcode timbangan mode harga (prefix 2, digit nilai 5) menghitung harga dan jumlah sesuai label.
- [ ] Barcode timbangan mode berat (gram) menghitung berat; uji juga harga per kg.
- [ ] Produk non-timbangan dengan prefix berbeda tetap diproses sebagai barcode biasa.
- [ ] Retur/void produk timbangan mengembalikan stok dan batch dengan benar.
- [ ] Label timbangan yang rusak/prefix salah ditolak dengan pesan jelas.

Bukti: foto label timbangan dan struk hasil scan.

## 5. Laci kas

- [ ] Pin laci 2 (umum) membuka laci saat pembayaran tunai; pin 5 diuji bila printer mendukung.
- [ ] Pembayaran QRIS/transfer/kasbon tidak membuka laci.
- [ ] Pembayaran campuran dengan komponen tunai membuka laci sekali.
- [ ] Setelah restart aplikasi, printer laci yang dipilih tetap diingat.

Bukti: video singkat atau catatan model printer/adaptor laci.

## 6. QRIS dan pembayaran

- [ ] QRIS statis toko valid, tampil di dialog pembayaran, dan dapat dipindai aplikasi bank/e-wallet.
- [ ] Nominal kecil nyata (mis. Rp1.000) dibayar dan dikonfirmasi manual; status transaksi benar.
- [ ] QRIS dinamis ditolak/diperingatkan; gambar QRIS kustom yang salah ditolak validasi.
- [ ] Pembayaran campuran tunai + QRIS + transfer + kasbon + gift card tersimpan dan laporan pembayaran cocok.
- [ ] Void dan retur mengembalikan stok, kas, poin, voucher, dan saldo gift card dengan benar.

Bukti: screenshot QRIS (tutup data merchant sensitif) dan struk.

## 7. Backup, restore, dan ekspor laporan

- [ ] Backup otomatis/manual membuat file `.db` terenkripsi dan `backup.key` dapat diekspor.
- [ ] Salin otomatis ke USB/network share berhasil; lepas USB saat backup berikutnya tetap menghasilkan backup lokal sukses dengan status `GAGAL` untuk tujuan USB.
- [ ] Restore dari backup di PC lain (dengan `backup.key`) membuka data, akun, dan pengaturan yang sama.
- [ ] Restore fixture lama/jarang valid dan backup invalid ditolak tanpa merusak data aktif.
- [ ] Ekspor laporan terjadwal ke folder lokal/USB/network menghasilkan workbook Excel yang benar dan dapat dibuka; folder offline dilaporkan gagal tanpa menghapus laporan lama.
- [ ] Ekspor laporan manual "Ekspor Laporan Sekarang" cocok dengan laporan layar.

Bukti: nama file backup/laporan, lokasi tujuan, hash, dan hasil restore.

## 8. Multi-PC LAN dan firewall

- [ ] Host mode LAN di PC A, terminal di PC B pada Wi-Fi/LAN yang sama; port host dan dasbor diizinkan di Windows Firewall jaringan privat saja.
- [ ] Terminal dapat menjual saat host mati, lalu antrean outbox terkirim otomatis saat host hidup.
- [ ] Sinkronisasi penjualan, shift kas, produk, member, voucher, gift card, transfer stok, PO, faktur/pembayaran/retur/refund pemasok berjalan idempoten (kirim ulang tidak menggandakan data).
- [ ] Mode TLS: fingerprint host dipin terminal; rotasi sertifikat host membuat terminal menolak sampai **Hapus Pin Sertifikat Host** ditekan.
- [ ] Kode pasangan baru 12 karakter; kode lama 4-7 karakter tetap diterima dengan peringatan; percobaan kode/token salah berulang ditahan sementara lalu pulih setelah jeda.
- [ ] Dasbor web pemilik (`http`/`https`) menampilkan ringkasan benar dan menolak kode salah berulang.
- [ ] Host multi-outlet dengan database terpisah: terminal dirutekan ke `OutletCode` benar; **Laporan per Outlet** mengonsolidasikan outlet pusat + cabang dan menandai database hilang/rusak sebagai `GAGAL` tanpa menghentikan baris lain.

Bukti: dua PC/VM, IP, port, log firewall, screenshot laporan konsolidasi.

## 9. Pembaruan aplikasi

- [ ] Update dalam aplikasi dari rilis sebelumnya ke rilis kandidat melalui GitHub Releases (Pengaturan -> Tentang -> Periksa Pembaruan -> Pasang Pembaruan) berhasil, aplikasi terbuka kembali, dan data utuh.
- [ ] Mode folder lokal/USB untuk `update.json` + `update.json.sig` + installer berhasil (dan `.sig2` bila rilis transisi rotasi kunci).
- [ ] Prosedur rotasi kunci manifest (rilis transisi dual-sign, lalu rilis kunci baru) diuji di lingkungan terpisah sebelum dipakai produksi.
- [ ] Manifest tanpa tanda tangan, signature salah, atau checksum salah ditolak.
- [ ] Installer wizard interaktif (Advanced/OpenApp/Clean) sesuai hasil uji otomatis; data akun/produk/transaksi/kas tetap ada.

Bukti: versi sebelum/sesudah, hash installer, dan screenshot.

## 10. Windows dan keandalan

- [ ] Smart App Control aktif di PC bersih: installer unsigned saat ini dapat diblokir (dokumentasikan); bila sertifikat produksi tersedia, lakukan uji ulang dan pastikan SmartScreen menerima.
- [ ] Matikan paksa listrik/proses saat transaksi belum commit dan sesudah commit: database lolos `integrity_check`, transaksi sesuai status.
- [ ] Matikan paksa saat backup/ekspor laporan: tidak ada file parsial yang dianggap valid, backup/laporan terakhir tetap dapat dibuka.
- [ ] Aplikasi tertutup saat backup/ekspor laporan terjadwal jatuh tempo: pengecekan saat keluar berjalan sesuai interval tanpa menggandakan file.
- [ ] Penyimpanan penuh/hampir penuh: backup dan ekspor laporan gagal dengan pesan jelas dan tidak menimpa file valid terakhir.

Bukti: hasil `PRAGMA integrity_check`, daftar file sebelum/sesudah, screenshot pesan.

## 11. Tanda tangan rilis

- [ ] Sertifikat code signing produksi (OV/EV atau Azure Trusted Signing) tersedia di secret store; kunci privat pembaruan tersedia di mesin build tepercaya.
- [ ] `pwsh -NoProfile -File build-installer.ps1 -RequireSigned` lulus 25 pemeriksaan; Authenticode installer, aplikasi, dan mesin restore semuanya `Valid`.
- [ ] Installer ditandatangani diuji di PC bersih dengan SmartScreen/Smart App Control dan tidak memicu peringatan tidak dikenal.
- [ ] `SHA256SUMS.txt`, `update.json`, dan `update.json.sig` (beserta `update.json.sig2` bila rilis transisi) diunggah bersama installer; verifikasi unduhan publik cocok.

Bukti: `verification-<versi>.json`, sidik sertifikat, tautan rilis.

## Catatan keputusan

- Rilis 1.13.0 tetap **unsigned** (Authenticode `NotSigned`) karena sertifikat CA publik belum tersedia; pipeline `-RequireSigned` sudah diverifikasi dengan sertifikat self-signed sementara yang sudah dihapus.
- Uji otomatis tidak menggantikan uji perangkat fisik, jaringan toko nyata, atau SmartScreen di PC bersih.
- Rilis 1.14.0 tetap unsigned (Authenticode `NotSigned`); sertifikat CA produksi belum tersedia.
- Rilis 1.16.0 tetap unsigned (Authenticode `NotSigned`); QA sandbox 7 blok lulus dan diarsipkan sebagai `qa-summary-1.16.0.json/.md`.
- Rilis 1.17.0 tetap unsigned (Authenticode `NotSigned`), memakai manifest transisi dual-sign (`update.json.sig` kunci lama + `update.json.sig2` kunci baru), 8 blok QA sandbox lulus (`qa-summary-1.17.0.json/.md`), dan melampirkan SBOM `sbom-1.17.0.cdx.json`. Uji perangkat fisik dan SmartScreen PC bersih tetap wajib dilakukan manual sebelum rilis produksi.
- Rilis 1.18.0 tetap unsigned (Authenticode `NotSigned`), manifest `update.json.sig` ditandatangani hanya dengan kunci rotasi baru (public key lama sudah dihapus, tanpa `.sig2`), 8 blok QA sandbox lulus (`qa-summary-1.18.0.json/.md`: installer-upgrade 79, installer-restore 47, backup-restore-key 62, lan-sync 68, audit-ux 48, dashboard 51, report-export 34, app-update-folder 35), melampirkan SBOM `sbom-1.18.0.cdx.json`, dan QA pasca-rilis 1.17.0 -> 1.18.0 lulus (update GitHub 32, wizard upgrade Advanced 118/OpenApp 113/Clean 94). Uji perangkat fisik dan SmartScreen PC bersih tetap wajib dilakukan manual sebelum rilis produksi.
- Rilis 1.19.0 tetap unsigned (Authenticode `NotSigned`), manifest bertanda tangan kunci rotasi baru tanpa `.sig2`, 11 blok QA sandbox lulus (`qa-summary-1.19.0.json/.md`: installer-upgrade 79, installer-restore 47, backup-restore-key 62, lan-sync 68, audit-ux 48, dashboard 51, report-export 34, app-update-folder 35, upgrade-advanced 118, upgrade-openapp 113, upgrade-clean 94), SBOM `sbom-1.19.0.cdx.json`, QA pasca-rilis update GitHub 32/32 lulus, xUnit 416 lulus (baris 54,75%, cabang 41,1%). Keterbatasan code signing produksi dan uji perangkat fisik diinformasikan publik di README/SECURITY beserta ajakan kolaborasi (issue #28 dan templat Kolaborasi / uji perangkat).
- Rilis 1.20.0 tetap unsigned (Authenticode `NotSigned`), manifest bertanda tangan kunci rotasi baru tanpa `.sig2`, 11 blok QA sandbox lulus (`qa-summary-1.20.0.json/.md`, termasuk retry otomatis Sandbox timeout), SBOM `sbom-1.20.0.cdx.json`, QA pasca-rilis update GitHub 32/32 lulus, xUnit 419 lulus (baris 55,05%, cabang 41,27%), verifikasi rilis publik `tests/VerifyPublishedRelease.ps1` lulus di job workflow tag `published-release-qa`, dan workflow OpenSSF Scorecard sukses.
- Rilis 1.21.0 tetap unsigned (Authenticode `NotSigned`), manifest bertanda tangan kunci rotasi baru tanpa `.sig2`, 11 blok QA sandbox lulus (`qa-summary-1.21.0.json/.md`: installer-upgrade 82, installer-restore 55, backup-restore-key 72, lan-sync 74, audit-ux 48, dashboard 51, report-export 34, app-update-folder 35, upgrade-advanced 118, upgrade-openapp 113, upgrade-clean 94), SBOM 34 komponen, QA pasca-rilis update GitHub 1.20.0 -> 1.21.0 32/32 lulus, xUnit 426 lulus (baris 55,53%, cabang 41,73%), verifikasi rilis publik `tests/VerifyPublishedRelease.ps1` dan `published-release-qa` lulus termasuk attestation provenance installer (`gh attestation verify`), serta OpenSSF Scorecard sukses. Installer SHA256 `55fce76dff7ddf76beedda1b0d2289c9060806af0b217ea7d32a2efcd66f75b3` (76.735.832 byte, fileVersion 1.21.0.0).
- Rilis 1.22.0 tetap unsigned (Authenticode `NotSigned`), manifest bertanda tangan kunci rotasi baru tanpa `.sig2`, 11 blok QA sandbox lulus (`qa-summary-1.22.0.json/.md`: installer-upgrade 82, installer-restore 55, backup-restore-key 101, lan-sync 133, audit-ux 48, dashboard 51, report-export 34, app-update-folder 35, upgrade-advanced 118, upgrade-openapp 113, upgrade-clean 94), SBOM 37 komponen, xUnit 433 lulus (baris 55,83%, cabang 41,96%), verifikasi rilis publik `tests/VerifyPublishedRelease.ps1` dan `published-release-qa` lulus, `provenance-1.22.0.intoto.jsonl` terbit otomatis dan terverifikasi offline (`gh attestation verify --bundle`), OpenSSF Scorecard publik 7,8 (Fuzzing 10). Installer SHA256 `798e43ede19a944fd7304a06620b1a0bf15e0d48652fee2adb7aacc92d2629b4` (76.732.486 byte, fileVersion 1.22.0.0). QA pasca-rilis update GitHub 1.21.0 -> 1.22.0 belum dapat dijalankan ulang pada host ini karena proses Windows Sandbox macet setelah rilis.
