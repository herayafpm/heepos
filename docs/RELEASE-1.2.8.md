# Kandidat HeePOS 1.2.8 / skema 12

Tanggal: 11 November 2026.

Kandidat uji, bukan rilis produksi. Menambahkan enkripsi database utama,
barcode timbangan EAN-13, dan ekspor PDF langsung.

## Paket

- `installer/output/HeePOS-Setup-1.2.8.exe`
- Ukuran: 76.471.458 byte (72,9 MiB)
- SHA256: `c2fc5c95687a0f7740dd6dafe27fd48dd617404cdb9058c977b2f52ec61a8483`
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
  Ekspor kunci tersedia di Pengaturan → Backup. Saat dibuat/disalin, ACL kunci dibatasi ke
  pengguna aktif (pewarisan dimatikan). Untuk rollback ke 1.2.7, gunakan
  **Pengaturan → Data → Ekspor Plaintext (rollback)**; file hasil ekspor tidak terenkripsi.

### Barcode timbangan

- Format EAN-13: prefix + PLU + 5 digit nilai + check digit.
- Prefix (1–3 digit), digit nilai (4–6), aktif/nonaktif, dan mode **Harga** atau
  **Berat (gram)** diatur di Pengaturan → Toko.
- PLU unik per produk di editor produk (skema 12) dan kolom `PLU` pada impor Excel. Barcode
  yang tidak cocok dengan PLU tetap diproses sebagai barcode biasa.
- Mode Berat memakai satuan dasar gram dan harga jual per gram; mode Harga menambahkan satu
  unit dengan harga dari barcode.

### PDF langsung

- `PdfExportService` merender FlowDocument terpaginasikan menjadi halaman gambar dan PDF
  memakai PDFsharp 6.1.1 (MIT), tanpa dialog printer Windows.
- Tombol **Simpan PDF** tersedia di laporan penjualan, jendela laporan teks (PO, opname,
  kerugian stok, keuangan pemasok), tombol PO/opname/X-Z, struk dari Riwayat, dan dialog
  pembayaran. Helper `SaveReceiptPdf`/`SaveReportPdf` dipakai bersama.
- Laporan teks memakai PDF teks yang dapat dipilih/dicari. Struk tetap PDF berbasis gambar
  agar layout termal konsisten.

## Verifikasi lokal

- Locked restore dan build Release: 0 warning, 0 error.
- 67 unit test xUnit lulus (termasuk SQLCipher, rekey, migrasi plaintext, barcode timbangan,
  impor PLU Excel, PDF teks/gambar, ekspor plaintext rollback, backup berlapis); coverage
  line 24,42% / branch 16,56%.
- 578 pemeriksaan smoke lulus dengan database SQLCipher, termasuk runner STA FromMemory.
- PowerLossTest: 6 pemeriksaan lulus (transaksi belum commit dibatalkan, transaksi commit
  bertahan, integritas database ok) memakai PowerShell 7.
- 102 pemeriksaan matriks restore skema 2–12 lulus.
- VM Windows 10 Pro 19045 bersih: install 1.2.7, upgrade 1.2.8, enkripsi SQLCipher,
  snapshot pra-migrasi, `backup.key` 32 byte, dan uninstall lulus
  (detail: `docs/VM-TEST-1.2.8.md`).
- `PosRestoreTool.exe` self-contained: validasi kunci benar/salah/hilang, restore ke
  target kosong, restore dengan kunci lokal berbeda (rekey), restore di atas database
  lama dengan cadangan `sebelum-restore-*`, dan penolakan tanpa meninggalkan database
  target lulus (detail: `docs/RESTORE-TEST-1.2.8.md`).
- Integrasi installer `/RESTOREFILE` + `/RESTOREKEY` non-elevated: kunci benar berhasil;
  kunci salah exit 1 tanpa membuat folder aplikasi/data.
- Helper `PosRestoreTool` 1.2.8.0 dan aplikasi 1.2.8.0 memuat `e_sqlcipher.dll`.
- Pipeline signing diuji dengan sertifikat uji self-signed; paket standar `NotSigned`.
- Manifest pembaruan `update.json`/`update.json.sig` tidak dibuat karena kunci privat
  `tools/UpdateKey/update-key.private.pem` tidak tersedia.

## Keterbatasan

- Instalasi, upgrade 1.2.7 → 1.2.8, migrasi SQLCipher, snapshot, dan uninstall sudah
  diuji pada VM Windows 10 Pro 19045 bersih (lihat `docs/VM-TEST-1.2.8.md`).
  Restore lintas mesin, printer/scanner fisik, QRIS dua bank, simulasi listrik mati
  hardware, dan volume >100.000 transaksi belum dijalankan.
- Halaman Kunci Backup installer dan tombol PDF belum diuji klik-through pada mesin bersih.
- Installer/uninstaller per-user non-elevated diuji di host: exit 0, folder dan shortcut
  terhapus tanpa UAC. Prompt UAC di VM berasal dari harness `FirstLogonCommands` yang
  berjalan elevated; code signing produksi tetap diperlukan untuk publisher “Unknown”.
- ACL kunci sudah diperketat saat dibuat/disalin, tetapi rotasi/escrow belum diterapkan;
  kunci hilang bersifat permanen.
- Mode Berat mengasumsikan stok/harga produk dalam gram. Mode Harga mengurangi stok satu unit.
- Backup lama tetap plaintext sampai aksi **Enkripsi Backup Lama** dijalankan.
