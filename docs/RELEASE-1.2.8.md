# Kandidat HeePOS 1.2.8 / skema 12

Tanggal: 11 November 2026.

Kandidat uji, bukan rilis produksi. Menambahkan enkripsi database utama,
barcode timbangan EAN-13, dan ekspor PDF langsung.

## Paket

- `installer/output/HeePOS-Setup-1.2.8.exe`
- Ukuran: 76.451.008 byte (72,9 MiB)
- SHA256: `12dab0df7797eca8a17ced5c58f53b68abedea45b9397d499567b68386335562`
- Self-contained Windows x64, installer per pengguna.
- Versi aplikasi, helper restore, dan installer: 1.2.8.0.
- Skema database: 12.

`SHA256SUMS.txt` memuat checksum paket di atas.

Checklist validasi eksternal: [RELEASE-CHECKLIST-1.2.8.md](RELEASE-CHECKLIST-1.2.8.md).

## Perubahan utama

### Enkripsi database utama

- `pos.db` memakai SQLCipher 4 (AES-256) dengan raw 256-bit key dari `backup.key`.
- Database plaintext lama dienkripsi otomatis saat pertama dibuka. Sebelum penggantian,
  dibuat cadangan `pos-sebelum-enkripsi-*.db` (terenkripsi) dan `PRAGMA user_version` disalin.
- Restore dari komputer lain melakukan rekey ke kunci lokal; restore backup legacy plaintext
  dienkripsi dengan kunci lokal.
- Raw key menghindari PBKDF2 per koneksi; pengujian 20 open turun dari ±8,9 detik menjadi ±45 ms.
- `PRAGMA synchronous=FULL` tetap dipakai produksi; harness tes memakai `NORMAL` melalui env
  `HEEPOS_SQLITE_SYNCHRONOUS`.
- **Kehilangan `backup.key` berarti database utama dan backup terenkripsi tidak dapat dibuka.**
  Ekspor kunci tersedia di Pengaturan → Backup.

### Barcode timbangan

- Format EAN-13: prefix + PLU + 5 digit nilai + check digit.
- Prefix (1–3 digit), aktif/nonaktif, dan mode **Harga** atau **Berat (gram)** diatur di
  Pengaturan → Toko.
- PLU unik per produk di editor produk (skema 12). Barcode yang tidak cocok dengan PLU tetap
  diproses sebagai barcode biasa.
- Mode Berat memakai satuan dasar gram dan harga jual per gram; mode Harga menambahkan satu
  unit dengan harga dari barcode.

### PDF langsung

- `PdfExportService` merender FlowDocument terpaginasikan menjadi halaman gambar dan PDF
  memakai PDFsharp 6.1.1 (MIT), tanpa dialog printer Windows.
- Tombol **Simpan PDF** tersedia di laporan penjualan, jendela laporan teks (PO, opname,
  kerugian stok, keuangan pemasok), serta helper `SaveReceiptPdf`/`SaveReportPdf`.
- PDF berbasis gambar: tampilan konsisten, tetapi teks tidak dapat dipilih/dicari.

## Verifikasi lokal

- Locked restore dan build Release: 0 warning, 0 error.
- 61 unit test xUnit lulus (termasuk SQLCipher, rekey, migrasi plaintext, barcode timbangan,
  PDF, backup berlapis); coverage line 21,94% / branch 14,45%.
- 578 pemeriksaan smoke lulus dengan database SQLCipher.
- 102 pemeriksaan matriks restore skema 2–12 lulus.
- Helper `PosRestoreTool` 1.2.8.0 dan aplikasi 1.2.8.0 memuat `e_sqlcipher.dll`.
- Pipeline signing diuji dengan sertifikat uji self-signed; paket standar `NotSigned`.
- Manifest pembaruan `update.json`/`update.json.sig` tidak dibuat karena kunci privat
  `tools/UpdateKey/update-key.private.pem` tidak tersedia.

## Keterbatasan

- Instalasi/upgrade/restore/uninstall VM bersih, printer/scanner fisik, QRIS dua bank,
  simulasi listrik mati hardware, dan volume >100.000 transaksi belum dijalankan.
- Halaman Kunci Backup installer dan tombol PDF belum diuji klik-through pada mesin bersih.
- ACL/rotasi `backup.key` belum diterapkan; kunci hilang bersifat permanen.
- Mode Berat mengasumsikan stok/harga produk dalam gram. Mode Harga mengurangi stok satu unit.
- Backup lama tetap plaintext sampai aksi **Enkripsi Backup Lama** dijalankan.
