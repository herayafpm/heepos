# Log uji lapangan fisik & rilis HeePOS

Salin templat ini untuk setiap rilis/perangkat, isi semua kolom, dan lampirkan
bukti (foto, PDF, hash, screenshot yang sudah disensor dari data sensitif).
Satu baris tanpa bukti dianggap **belum diuji**.

## Identitas pengujian

| Item | Isi |
|---|---|
| Versi HeePOS | |
| Commit/tag | |
| SHA256 installer | |
| Skema database | |
| Tanggal/jam pengujian | |
| Nama penguji | |
| Perangkat/PC & Windows | |
| Jenis instalasi (baru/upgrade) | |
| Status signing | `NotSigned` / `Valid` |
| Lokasi bukti (folder/tautan) | |

## Ringkasan hasil

| Area | Lulus | Gagal | Belum diuji | Catatan |
|---|---:|---:|---:|---|
| Printer thermal 58/80 mm | | | | |
| Printer A4 / PDF laporan | | | | |
| Scanner barcode USB | | | | |
| Timbangan & EAN-13 | | | | |
| Laci kas | | | | |
| QRIS & pembayaran | | | | |
| Backup/restore/ekspor laporan | | | | |
| LAN multi-PC & firewall | | | | |
| Smart App Control/SmartScreen | | | | |
| Power loss & disk penuh | | | | |

## 1. Lingkungan dan persiapan

- [ ] PC/VM bersih dengan akun Windows standar untuk instalasi per pengguna.
- [ ] Media berisi installer, `SHA256SUMS.txt`, dan `backup.key`.
- [ ] Versi Windows, arsitektur, ruang disk, dan kondisi jaringan dicatat.
- [ ] Data uji sintetis digunakan (bukan data toko asli).

Catatan:

## 2. Printer thermal dan A4

| No | Skenario | Hasil diharapkan | Status | Bukti | Catatan |
|---|---|---|---|---|---|
| 2.1 | Struk 58 mm penjualan tunai | Teks tidak terpotong, total/kembalian benar | | | |
| 2.2 | Struk 80 mm minimal 20 item | Halaman lanjut rapi, footer utuh | | | |
| 2.3 | Cetak ulang struk | Tanda SALINAN, nomor sama, data tidak berubah | | | |
| 2.4 | Laporan penjualan PDF/A4 | Angka sama dengan layar | | | |
| 2.5 | PO dan opname A4 panjang | Multi-halaman rapi, total/status benar | | | |

Model printer/driver:
Bukti:

## 3. Scanner barcode USB

- [ ] Mode keyboard wedge + Enter menambah keranjang tanpa klik kolom scan.
- [ ] Scan satuan tambahan (dus/pack) memotong stok sesuai faktor.
- [ ] Barcode tidak dikenal memberi pesan jelas tanpa merusak keranjang.
- [ ] Scan cepat berurutan tidak kehilangan/menukar item; suffix Tab/Enter didukung.
- [ ] Barcode duplikat/nonaktif ditolak dengan pesan jelas.

Merek/model/scanner & suffix:
Bukti:

## 4. Timbangan dan barcode EAN-13

- [ ] Prefix harga (2, 5 digit) menghitung harga/jumlah sesuai label.
- [ ] Prefix berat (gram) menghitung berat; uji harga per kg.
- [ ] Barcode non-timbangan tetap diproses normal.
- [ ] Retur/void produk timbangan mengembalikan stok dan batch.
- [ ] Label rusak/prefix salah ditolak dengan pesan jelas.

Model timbangan & contoh label:
Bukti:

## 5. Laci kas

- [ ] Pin laci 2 membuka laci saat pembayaran tunai; pin 5 diuji bila didukung.
- [ ] QRIS/transfer/kasbon tidak membuka laci.
- [ ] Pembayaran campuran dengan tunai membuka laci sekali.
- [ ] Pilihan printer laci tersimpan setelah restart.

Model printer/adaptor laci:
Bukti:

## 6. QRIS dan pembayaran

- [ ] QRIS statis valid tampil dan dapat dipindai aplikasi bank/e-wallet.
- [ ] Nominal kecil nyata dibayar dan dikonfirmasi manual; status benar.
- [ ] QRIS dinamis/kustom salah ditolak validasi.
- [ ] Pembayaran campuran tersimpan dan laporan pembayaran cocok.
- [ ] Void/retur mengembalikan stok, kas, poin, voucher, dan gift card.

Bukti (sensor data merchant):

## 7. Backup, restore, dan ekspor laporan

- [ ] Backup manual/terjadwal membuat `.db` terenkripsi; `backup.key` dapat diekspor.
- [ ] Salin otomatis ke USB/network berhasil; USB dilepas -> backup lokal sukses,
      tujuan USB berstatus `GAGAL`.
- [ ] Restore di PC lain dengan `backup.key` membuka data/akun/pengaturan sama.
- [ ] Fixture lama valid diterima; backup rusak ditolak tanpa merusak data aktif.
- [ ] Ekspor laporan terjadwal menghasilkan Excel/PDF valid; folder offline gagal
      tanpa menghapus laporan lama.
- [ ] Ekspor manual "Ekspor Laporan Sekarang" cocok dengan layar.

Nama file/hash/lokasi:
Bukti:

## 8. Multi-PC LAN dan firewall

- [ ] Host di PC A, terminal di PC B; port diizinkan hanya di profil privat.
- [ ] Terminal tetap bisa menjual saat host mati; outbox terkirim saat host hidup.
- [ ] Sinkron penjualan/shift/produk/member/voucher/gift card/transfer/PO/faktur
      idempoten (kirim ulang tidak menggandakan).
- [ ] TLS: fingerprint dipin; rotasi sertifikat ditolak sampai pin dihapus.
- [ ] Kode pasangan 12 karakter; kode lama diberi peringatan; brute force ditahan.
- [ ] Dasbor web menolak kode salah berulang; multi-outlet merutekan `OutletCode`
      dan laporan konsolidasi menandai outlet rusak/hilang sebagai `GAGAL`.

IP/port/topologi:
Bukti:

## 9. Pembaruan aplikasi

- [ ] Update dalam aplikasi dari rilis sebelumnya via GitHub Releases berhasil,
      aplikasi terbuka kembali, data utuh.
- [ ] Update mode folder lokal/USB (`update.json` + sig + installer) berhasil;
      `.sig2` diuji bila rilis transisi.
- [ ] Manifest tanpa signature/signature salah/checksum salah ditolak.
- [ ] Wizard upgrade interaktif Advanced/OpenApp/Clean mempertahankan data.

Versi sebelum/sesudah & hash:
Bukti:

## 10. Windows dan keandalan

- [ ] Smart App Control/SmartScreen diuji di PC bersih; hasil sesuai status signing.
- [ ] Matikan paksa saat transaksi belum/sesudah commit; `integrity_check` lulus.
- [ ] Matikan paksa saat backup/ekspor: tidak ada file parsial dianggap valid.
- [ ] Aplikasi tertutup saat jadwal ekspor jatuh tempo: tidak menggandakan file.
- [ ] Penyimpanan hampir penuh: gagal dengan pesan jelas, file valid lama aman.

Bukti:

## 11. Tanda tangan rilis (bila sertifikat tersedia)

- [ ] Sertifikat produksi tersedia di secret store; kunci privat pembaruan aman.
- [ ] `build-installer.ps1 -RequireSigned` lulus; Authenticode ketiga executable `Valid`.
- [ ] Installer diuji di PC bersih dan tidak memicu peringatan tidak dikenal.
- [ ] Checksum, manifest, signature, SBOM, dan ringkasan QA diunggah/terverifikasi.

Bukti:

## Kesimpulan dan tindak lanjut

| Temuan | Tingkat dampak | Tindakan/perbaikan | Status |
|---|---|---|---|
| | | | |

- [ ] Tidak ada temuan terbuka yang menghalangi rilis.
- [ ] Temuan terbuka dicatat sebagai isu/tindak lanjut dengan pemilik dan tenggat.

Pengesahan: penguji __________________ tanggal __________
