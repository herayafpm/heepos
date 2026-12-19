# HeePOS

Kandidat installer terbaru: **1.3.0 / skema 13** ([RELEASE-1.3.0.md](docs/RELEASE-1.3.0.md)), 19 Desember 2026 (`HeePOS-Setup-1.3.0.exe`, 76.499.850 byte, SHA256 `5faa33b337ba6789c090b23c17501847981beda19f091fce1f8aef4b6e9c9376`; `NotSigned`, lulus uji installer di Windows Sandbox). Riwayat 1.2.8: 11 November 2026. Paket 1.2.8 (`HeePOS-Setup-1.2.8.exe`, 76.471.458 byte, SHA256 `c2fc5c95687a0f7740dd6dafe27fd48dd617404cdb9058c977b2f52ec61a8483`) memuat enkripsi database SQLCipher, barcode timbangan EAN-13, ekspor PDF langsung, otorisasi repository, enkripsi backup, dan pipeline code signing. Build Release 0 warning/error; 67 unit test, 578 smoke, 102 matriks restore, uji VM Windows 10 (install 1.2.7 → upgrade 1.2.8 → uninstall), dan uji `PosRestoreTool` self-contained serta restore lewat installer lulus. Authenticode paket standar `NotSigned`; pipeline signing sudah diuji dengan sertifikat uji. Belum dinyatakan siap produksi; uji perangkat toko fisik, restore lintas mesin, dan sertifikat signing produksi tetap diperlukan. Detail: [RELEASE-1.2.8.md](docs/RELEASE-1.2.8.md).

**Skema 13** menambahkan kasbon pelanggan. **Skema 12** menambahkan PLU timbangan di atas fitur perdagangan, akun operator, label, promo, refund tertunda, persetujuan pemilik, biaya operasional serta pembatalannya, kerugian stok per batch dan saran belanja menjadi draf PO. Database utama dienkripsi SQLCipher; backup memakai AES-256-GCM. Uji otomatis (20 Desember 2026) lulus: **258 unit test xUnit + coverage**, **578 pemeriksaan smoke** (termasuk perilaku skema 8–12, navigasi per peran, opname bertahap, pencarian PO, command sidebar, dan structured log) dan **102 pemeriksaan matriks restore skema 2–12** (hasil 1.2.8); uji VM Windows 10 (install/upgrade/uninstall) lulus, uji printer/scanner fisik dan restore lintas mesin belum dijalankan. Panduan: [fitur perdagangan](docs/TRADING-FEATURES.md), [akun, label, harga](docs/RETAIL-FEATURES.md), [fitur bisnis](docs/BUSINESS-FEATURES.md) dan [operasional stok/biaya/belanja](docs/OPERATIONS-FEATURES.md).

Aplikasi kasir (POS) offline untuk minimarket kecil, dibuat dengan **C# + .NET 10 + WPF + SQLite**.
Aplikasi berjalan di satu komputer Windows tanpa koneksi internet.

Panduan terbaru: [refund tertunda, persetujuan pemilik dan biaya operasional](docs/BUSINESS-FEATURES.md).

## Fitur

- **Beranda** (pemilik): ringkasan hari ini, perbandingan kemarin, grafik 7 hari, stok menipis, kedaluwarsa, utang pemasok, dan kas shift.
- **Kasir**: scan barcode, cari nama barang, ubah jumlah, diskon per barang dan per transaksi, pajak opsional (termasuk/eksklusif), pembayaran tunai, QRIS, dan transfer bank dengan konfirmasi manual.
- **Barcode timbangan**: EAN-13 prefix + PLU + 5 digit nilai + check digit, mode harga atau berat gram, prefix dan aktif/nonaktif diatur di Pengaturan → Toko; PLU dapat diisi di editor produk atau kolom `PLU` pada impor Excel. Mode Berat dapat memakai harga jual per kg (mis. 92.500/kg): tiap label menjadi satu baris dengan harga dibulatkan ke rupiah terdekat dan stok berkurang sebesar gram; harga beli tetap per gram bulat (editor produk menampilkan peringatan pembulatan, selisih maksimum Rp500/kg).
- **Produk**: tambah/ubah/nonaktifkan produk, barcode, kategori, satuan, harga beli/jual, stok minimum, opsi pelacakan kedaluwarsa.
- **Stok**: stok masuk dengan pemasok dan tanggal kedaluwarsa opsional, koreksi stok fisik, riwayat pergerakan, daftar batch mendekati kedaluwarsa.
- **Pembelian**: data pemasok dan purchase order, status PO, penerimaan barang, penambahan stok, dan pembaruan harga rata-rata.
- **Stok opname**: input stok fisik, selisih otomatis, penyesuaian stok, dan riwayat sesi opname.
- **Member**: pelanggan dengan kode otomatis, poin belanja (1 poin per Rp10.000), penukaran poin (1 poin = Rp100), dan total belanja.
- **Pembayaran terpisah**: satu transaksi dapat dibayar dengan kombinasi tunai, QRIS, dan transfer.
- **Kas/drawer**: shift buka-tutup, kas masuk/keluar, kas seharusnya, dan selisih kas. Penjualan yang memuat tunai wajib memakai shift terbuka dan langsung tercatat ke drawer; QRIS/transfer tetap dapat dibayar tanpa shift. Laci kas dapat dibuka otomatis lewat printer struk thermal (ESC/POS, pin 2/5) saat pembayaran mengandung tunai; tombol Buka Laci manual di menu Kas tercatat di audit; diatur di Pengaturan → Struk.
- **Riwayat**: cari transaksi, cetak ulang struk, retur sebagian dengan pilihan barang kembali ke stok, dan pembatalan transaksi.
- **Laporan**: penjualan harian, laba kotor, metode pembayaran, produk terlaris, retur; dapat dicetak atau disimpan langsung sebagai PDF tanpa dialog printer. Teks laporan dapat dipilih/dicari; struk memakai PDF gambar. Tombol PDF juga tersedia untuk PO, opname, X/Z kas, dan struk.
- **Pembayaran QRIS**: unggah QRIS statis, aplikasi membuat QR bernominal sesuai total transaksi, konfirmasi pembayaran manual.
- **Struk**: profil 58 mm, 80 mm, kertas kustom, dan A4.
- **Wizard kunci backup**: setelah masuk, pemilik diingatkan mengekspor `backup.key` (langkah, verifikasi salinan byte-per-byte, peringatan bila satu drive dengan data) sampai kunci saat ini diekspor; status tampil di Pengaturan → Backup.
- **Backup**: interval otomatis 15–1440 menit (default 24 jam), dicek setiap menit saat aplikasi terbuka serta saat mulai/keluar, dengan batas kuota dan peringatan.
- **Pulihkan data**: pemulihan langsung dari dalam aplikasi memakai file backup `.db`, dengan validasi, pencadangan data lama, dan penutupan aplikasi otomatis.
- **Migrasi database**: skema data berversi; pembaruan aplikasi menjalankan migrasi otomatis dan mencadangkan database lama terlebih dahulu.
- **Enkripsi database**: database utama dienkripsi SQLCipher 4 (AES-256) memakai kunci `backup.key`; database plaintext lama dimigrasikan otomatis. Tanpa kunci, database tidak dapat dibuka.
- **Ekspor laporan**: ringkasan, rincian harian, produk terlaris, dan metode pembayaran ke file Excel `.xlsx`; laporan dapat dicetak atau disimpan langsung sebagai PDF tanpa dialog printer Windows.
- **Audit aktivitas**: riwayat perubahan produk/harga, stok, retur, pembatalan, backup, pemulihan, pengaturan, dan keamanan.
- **Retensi backup**: backup lama otomatis dihapus setelah melewati batas hari yang dipilih.
- **Salin backup ke USB**: tombol di Pengaturan → Backup menyalin backup terbaru ke USB/komputer lain dengan verifikasi hash; pemilik diingatkan saat masuk bila belum disalin dalam N hari (default 7, 0 = nonaktif, dapat ditunda sehari).
- **Pemeliharaan data**: pemeriksaan integritas database dan log aplikasi harian dari Pengaturan → Data.
- **Akun operator**: akun Pemilik wajib dibuat saat aplikasi pertama dibuka; akun Kasir dapat ditambahkan dengan pembatasan halaman dan tindakan.
- **Keamanan PIN**: setelah 5 kali PIN salah, PIN dikunci sementara dan percobaan dicatat.
- **Struk**: logo toko opsional dan tanda SALINAN pada cetak ulang dari Riwayat.
- **Pembaruan aplikasi**: pemeriksaan versi dari folder lokal/USB/network share, verifikasi checksum, pemasangan senyap, dan pembukaan ulang otomatis. Halaman Tentang menampilkan versi dan changelog.
- **Keamanan opsional**: PIN + aplikasi authenticator (TOTP), reset PIN dengan authenticator, dan token bantuan sekali pakai dari pembuat aplikasi.
- **Impor produk**: file Excel `.xlsx`, lengkap dengan template.

## Tampilan dan alur kerja

- Tema **ungu** dengan sidebar gelap, kartu, dan dialog yang konsisten.
- CRUD produk memakai **modal dialog**; kategori dikelola di dialog terpisah.
- Stok masuk dan koreksi stok memakai **modal dialog**, bukan formulir bercampur di halaman.
- Navigasi utama mencakup Kasir, Produk, Stok, Pembelian, Opname, Member, Riwayat, Laporan, Kas, dan Pengaturan.
- Pengaturan dipecah menjadi **tab**: Toko, Pajak, Struk, Bayar, QRIS, Backup, Keamanan, Aktivitas, Data, dan Tentang.
- Ukuran teks, input, tombol, dan label diseragamkan. DatePicker, kalender, ComboBox, checkbox,
  radio button, dan scrollbar memakai tema ungu yang sama.
- Semua kolom input memiliki **placeholder** yang hilang saat field diisi.
- Input nominal (harga, stok masuk, uang diterima, diskon, uji QRIS) otomatis memakai
  **pemisah ribuan**, misalnya `1.500`, `100.000`.

## Persyaratan

- Windows 10/11 (64-bit).
- .NET 10 SDK untuk membangun, atau gunakan hasil *publish* self-contained.
- Printer struk/nota yang terpasang di Windows (pilihan printer diingat setelah cetak pertama).
- Scanner barcode USB yang bekerja sebagai keyboard (umumnya langsung berfungsi).

## Menjalankan dari source

```powershell
dotnet build src/HeePOS/HeePOS.csproj
dotnet run --project src/HeePOS/HeePOS.csproj
```

Data aplikasi disimpan di:

```
%LOCALAPPDATA%\HeePOS\pos.db
```

Folder data dapat dibuka dari menu **Pengaturan → Data Aplikasi**.

Jika sebelumnya memakai nama aplikasi lama, data di `%LOCALAPPDATA%\MinimarketPos` disalin
otomatis ke `%LOCALAPPDATA%\HeePOS` saat aplikasi pertama kali dibuka. Folder lama tidak dihapus.

## Membuat paket aplikasi

**Satu-satunya paket distribusi adalah installer Windows.** Folder `publish\` hanya dipakai sebagai
bahan pembuatan installer dan tidak untuk dibagikan sebagai versi portable.

Self-contained (komputer toko tidak perlu memasang .NET):

```powershell
powershell -ExecutionPolicy Bypass -File publish.ps1
```

Hasil publish ada di `publish\`, lalu dikemas menjadi installer.

### Installer Windows

Installer per pengguna (tanpa hak administrator) dihasilkan oleh `build-installer.ps1` di:

```
installer\output\HeePOS-Setup-1.3.0.exe
```

Installer membuat shortcut Start Menu/Desktop, menyediakan uninstaller, dan memiliki halaman
**Pulihkan Data** untuk memulihkan transaksi dari file backup `.db` saat instalasi. Data lama
dicadangkan otomatis ke `%LOCALAPPDATA%\HeePOS\sebelum-restore-*` sebelum diganti.

Instalasi senyap dengan restore:

```powershell
.\HeePOS-Setup-1.3.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART `
  /RESTOREFILE="D:\Backup\pos-20261106-120000.db"
```

Membangun installer:

```powershell
pwsh -NoProfile -File build-installer.ps1
```

Detail model instalasi, upgrade, uninstall, dan restore ada di `installer\README.md`.

## Pembaruan aplikasi (auto-update)

**Perubahan keamanan source pengembangan:** updater kini hanya menerima `update.json`
yang memiliki `update.json.sig` valid dan SHA256 wajib. Gunakan PowerShell 7:
`pwsh -File tools/SignUpdate.ps1 -Installer <path-installer.exe> -Version <versi>`.
Bagikan installer, manifest, dan signature dalam satu folder; jangan mengedit manifest
setelah ditandatangani. Kunci privat pembaruan disimpan di `tools/UpdateKey/` (diabaikan
Git), sedangkan kunci publik tertanam dalam aplikasi. Format lama tanpa signature
tidak lagi diterima. Penandatanganan manifest tidak menggantikan code signing Windows.
Petunjuk checksum opsional di bagian lama di bawah hanya berlaku untuk binary lama.

Versi aplikasi saat ini **1.3.0** (kandidat rilis). Pembaruan diperiksa dari folder lokal, USB, atau network share
yang berisi file installer dan `update.json`:

```json
{
  "version": "1.3.0",
  "file": "HeePOS-Setup-1.3.0.exe",
  "sha256": "isi-dengan-hash-sha256-file-installer",
  "notes": "Ringkasan perubahan versi ini."
}
```

Langkah pemakaian:

1. Salin installer versi baru dan `update.json` ke folder sumber.
2. Di aplikasi buka **Pengaturan → Tentang**, pilih folder sumber, lalu klik **Periksa Pembaruan**.
3. Jika versi baru dan checksum cocok, klik **Pasang Pembaruan**.
4. Aplikasi menutup, installer berjalan senyap, lalu aplikasi dibuka kembali otomatis.
5. Data toko tidak dihapus. Backup tetap disarankan sebelum memasang pembaruan.

Catatan:

- `sha256` dan `update.json.sig` wajib; checksum/signature yang tidak cocok ditolak.
- Versi baru harus lebih tinggi daripada versi terpasang (misalnya `1.2.0` menjadi `1.2.2`).
- Pemeriksaan otomatis saat aplikasi dibuka dapat dimatikan di tab Tentang.
- Paket bawaan belum ditandatangani. Pipeline Authenticode tersedia di `tools/SignArtifact.ps1`
  (lihat **Keamanan operasional**). Jika **Smart App Control** aktif, Windows dapat memblokir
  installer pembaruan yang belum ditandatangani; lihat bagian Smart App Control di bawah.

## Langkah pertama

Jika baru memindahkan data dari komputer lain, jalankan installer dan pilih file backup `.db` pada
halaman **Pulihkan Data** sebelum membuka aplikasi.

Saat aplikasi pertama dibuka tanpa akun operator, aplikasi meminta pembuatan akun **Pemilik**
(username, nama, dan kata sandi minimal 8 karakter). Akun **Kasir** dapat ditambahkan kemudian
melalui **Kelola Akun**. Setelah akun tersedia, setiap pembukaan aplikasi meminta login operator.

1. Buat **akun Pemilik** saat diminta, lalu masuk.
2. Buka **Pengaturan → Identitas Toko**, isi nama, alamat, dan telepon.
3. Atur **Pajak** jika diperlukan (nonaktif secara default).
4. Pilih **Ukuran kertas** struk. Printer dipilih saat pencetakan pertama.
5. Isi **Rekening transfer** dan aktifkan metode pembayaran yang dipakai.
6. Unggah **QRIS** dan lakukan uji nominal kecil dengan aplikasi bank/e-wallet sebelum dipakai.
7. Atur **Folder Backup** dan batas ruangnya.
8. Opsional: aktifkan **PIN + Authenticator**.
9. Tambahkan produk satu per satu, atau gunakan **Template Excel** lalu **Impor Excel**.
10. Catat stok awal lewat menu **Stok** (stok masuk) agar biaya dan batch tercatat.
11. Tambahkan **pemasok** dan buat **Purchase Order** dari menu Pembelian jika barang dipasok rutin.
12. Buka **Kas** sebelum mulai menerima tunai, lalu tutup saat pergantian shift.
13. Daftarkan **Member** jika toko memakai poin pelanggan.
14. Gunakan **Opname** secara berkala untuk mencocokkan stok fisik dengan sistem.

### Format Excel

Kolom yang dikenali (urutan bebas): `Barcode`, `Nama`, `Kategori`, `Satuan`, `HargaBeli`,
`HargaJual`, `Stok`, `StokMinimum`, `LacakKadaluwarsa`.

- `Barcode`, `Nama`, dan `HargaJual` wajib.
- `LacakKadaluwarsa` diisi `Ya`/`Tidak`.
- Baris berawalan `#` diabaikan.
- Produk yang sudah ada hanya diperbarui data utamanya; **stok tidak diubah** dari file impor.
- Tanggal kedaluwarsa dicatat lewat menu **Stok → Stok Masuk**.

## Pintasan kasir

| Tombol | Fungsi |
| --- | --- |
| `F2` | Fokus ke kolom scan |
| `F4` | Fokus ke daftar belanja |
| `F6` | Diskon transaksi |
| `F9` | Bayar |
| `Esc` | Bersihkan kolom scan |
| `Delete` | Hapus barang terpilih (saat fokus bukan di kotak teks) |

Pada kandidat 1.2.2, Produk/Stok/Riwayat memakai
halaman berisi maksimal 100 baris dengan tombol Sebelumnya/Berikutnya. Pencarian
produk dan stok menggunakan filter SQL; pencarian kasir diberi jeda 200 ms,
sedangkan Enter scanner tetap langsung diproses. Gunakan Muat Ulang/Cari untuk
memuat perubahan data baru; navigasi halaman tidak mengunci snapshot database.

## PIN, authenticator, dan bantuan reset

Akun operator terpisah dari PIN. Akun Pemilik wajib dibuat saat aplikasi pertama dibuka; setelah
itu setiap pembukaan aplikasi meminta login operator. PIN tetap opsional dan berfungsi sebagai
konfirmasi tambahan untuk tindakan sensitif. Halaman yang tidak diizinkan untuk kasir tidak
ditampilkan pada navigasi.

Pada kandidat 1.2.2, lima percobaan TOTP gagal mengunci verifikasi
selama dua menit. Batas ini tersimpan di database dan tetap berlaku setelah dialog
atau aplikasi dibuka ulang. Reset PIN dan konsumsi kode disimpan bersama; kode yang
sama tidak dapat dipakai dua kali, termasuk lewat permintaan bersamaan.


PIN bersifat opsional dan hanya diminta untuk tindakan sensitif (ubah produk/harga, koreksi stok,
retur, pembatalan, dan pengaturan). Penjualan sehari-hari tidak meminta PIN.

Saat PIN diaktifkan, aplikasi menampilkan QR untuk didaftarkan ke aplikasi authenticator
(Google Authenticator, Microsoft Authenticator, Aegis, dan sejenisnya). Kode TOTP dapat dibuat
tanpa internet. Jika PIN lupa, gunakan **Reset PIN dengan Authenticator**.

Jika authenticator hilang, pemilik meminta bantuan kepada pembuat aplikasi:

1. Di aplikasi: **Pengaturan → Keamanan → Bantuan Reset**. Salin kode permintaan.
2. Pembuat aplikasi menjalankan alat bantuan:

   ```powershell
   dotnet run --project tools/PosSupportTool -- issue --key tools/SupportKey --request "<kode permintaan>"
   ```

   Alternatif yang tidak memerlukan build dan berguna jika Smart App Control memblokir alat .NET
   yang belum ditandatangani (PowerShell 7):

   ```powershell
   pwsh -File tools/SupportTool.ps1 -Command issue -KeyDir tools/SupportKey -Request "<kode permintaan>"
   ```

3. Kirim token yang dihasilkan. Token berlaku 24 jam dan hanya bisa dipakai sekali.
4. Pemilik memasukkan token, lalu membuat PIN baru dan mendaftarkan authenticator baru.

Pada kandidat 1.2.2, membatalkan setup tidak menghabiskan izin pemulihan.
Gunakan **Lanjutkan Pemulihan PIN** di Pengaturan, termasuk setelah aplikasi dibuka ulang,
sebelum token asli kedaluwarsa. PIN lama tetap berlaku selama setup belum selesai.
Permintaan bantuan yang dibuka ulang dalam 24 jam mempertahankan kode permintaan yang sama.
Jika izin kedaluwarsa, buat permintaan baru dan minta token baru.

Untuk mengganti ponsel ketika PIN masih diketahui, buka **Ganti Authenticator**, daftarkan
QR pada perangkat baru, lalu konfirmasi kode dari perangkat baru sebelum menghapus akun
lama. Secret authenticator dan izin pemulihan lokal dilindungi DPAPI untuk akun Windows
saat ini. Memindahkan database ke akun Windows/PC lain tidak otomatis memindahkan kunci
DPAPI; gunakan PIN pemilik untuk mendaftarkan authenticator baru. Jika PIN juga hilang,
gunakan Bantuan Reset pada perangkat tujuan. Setelah restore backup lama, periksa kembali
status keamanan karena backup juga membawa pengaturan keamanan pada waktu snapshot.

**Penting:** file `tools/SupportKey/support-key.private.pem` adalah kunci privat pembuat aplikasi.
Jangan pernah membagikannya atau menyertakannya dalam paket aplikasi. Cadangkan file tersebut di
tempat aman. Aplikasi hanya membawa kunci publik `Resources/support-public.pem`, yang ditanam (embedded) ke dalam HeePOS.dll saat build; override lewat variabel lingkungan/file sudah dihapus.

## Catatan QRIS

Aplikasi membaca payload QRIS (EMVCo TLV), mengganti nominal transaksi, menghitung ulang CRC16,
lalu menampilkan QR baru. Dua jenis QR dapat diunggah:

- **QRIS statis** (`tag 01 = 11`, tanpa `tag 54`): paling aman untuk pembuatan nominal otomatis.
- **QRIS dinamis** (`tag 01 = 12`, sudah memuat nominal/timestamp): aplikasi mengganti `tag 54`
  dan menghitung ulang CRC, tetapi tag lain—termasuk metadata/timestamp—tidak diubah.

**Hasil pengujian:**

- QR dinamis milik merchant diuji: nominal diubah dari Rp 50.000 menjadi Rp 100.000, CRC dihitung
  ulang, QR dapat dipindai, dan aplikasi bank menampilkan nominal hasil perubahan.
- Pemilik toko juga memiliki pengalaman pembayaran nyata berhasil dengan metode serupa di
  aplikasi lain.
- Ini menunjukkan bahwa pada penyedia/aplikasi bank tertentu, nominal hasil perubahan dibaca dan
  dapat diproses. Perilaku ini **tidak otomatis berlaku untuk semua penyedia**.
- Keberhasilan tampil saat scan belum sepenuhnya membuktikan settlement. Uji dengan nominal kecil,
  pastikan dana masuk sesuai nominal, dan cek apakah QR dapat dipakai berulang.

Peringatan di aplikasi bersifat **informasi dan konfirmasi**, bukan blokir. QR dinamis tetap dapat
disimpan dan digunakan. Jika suatu saat penyedia menolak QR hasil modifikasi, gunakan QRIS statis
atau QRIS asli dan minta pelanggan memasukkan nominal sendiri; pembayaran tetap dikonfirmasi manual
oleh kasir.

## Backup dan data

Kandidat **1.3.0** memakai **skema 13**. Skema 13 menambah kasbon pelanggan (batas kasbon member dan ledger `member_credit_entries`); skema 12 menambah PLU timbangan;
skema 11 membatasi satu shift terbuka dan menolak migrasi jika data lama memiliki
beberapa shift terbuka; rekonsiliasi perlu dilakukan pada salinan data terlebih dahulu.
Setiap mutasi stok mencatat batch;
penjualan mengambil batch FEFO dan menyimpan asalnya untuk retur/void. Tanggal yang
tidak tersedia ditampilkan sebagai **Belum diketahui**, termasuk batch lama dan
penerimaan PO tanpa tanggal. Migrasi menyelaraskan jumlah batch dengan stok
produk dan membuat backup lebih dulu; tanggal historis yang hilang tetap perlu
diperiksa dari barang fisik. Binary skema 12 atau lebih lama tidak dapat membuka database skema 13; rollback memerlukan backup pra-migrasi.

- Backup otomatis memakai interval 15–1440 menit (default 24 jam), diperiksa setiap menit
  selama aplikasi terbuka, saat mulai, dan saat keluar. Simpan interval melalui
  **Simpan Pengaturan Backup**; tindakan ini tidak memaksa snapshot manual.
- Backup manual tersedia di **Pengaturan → Backup → Backup Sekarang**. Gunakan
  **Enkripsi Backup Lama** untuk mengenkripsi backup plaintext yang dibuat versi sebelumnya.
  **Ekspor Kunci Backup** menyimpan salinan `backup.key`; kunci yang sama membuka database
  utama dan backup. Cadangkan kunci ini di tempat aman dan terpisah dari folder data.
- Backup lama dapat dihapus otomatis jika **retensi backup** diaktifkan. Retensi dapat dijalankan sebelum pemeriksaan kuota dengan melindungi backup valid terakhir dan file backup terbaru. Setelah pengganti valid tersedia, backup kedaluwarsa lainnya dapat dihapus. File di luar pola nama backup tidak dihapus.
- Snapshot divalidasi sebelum diterbitkan; file backup yang sudah ada tidak ditimpa. Jadwal dihitung dari snapshot sukses terakhir; backup manual memperbarui jadwal dan kegagalan tidak menunda percobaan berikutnya. Interval, durasi backup, aplikasi yang tidak berjalan, dan kegagalan dapat memperpanjang jeda perlindungan data.
- Peringatan muncul ketika ruang backup mencapai 80% dari batas atau tidak cukup untuk backup berikutnya.
- Arahkan folder backup ke drive/disk terpisah bila memungkinkan.
- **Pulihkan dari aplikasi:** buka **Pengaturan → Backup → Pulihkan dari Backup**, pilih file `.db`.
  Aplikasi memeriksa integritas dan isi backup, menampilkan ringkasan toko/produk/transaksi, lalu
  mencadangkan data lama ke `sebelum-restore-*` sebelum mengganti database. Setelah berhasil,
  aplikasi menutup diri; buka kembali untuk memakai data hasil pemulihan.
- **Restore lewat installer:** jalankan `HeePOS-Setup-1.3.0.exe`, pilih file backup `.db` pada
  halaman **Pulihkan Data**. Untuk backup terenkripsi dari komputer lain, pilih juga `backup.key`
  pada halaman **Kunci Backup**; data lama dicadangkan otomatis ke `sebelum-restore-*`.
- **Restore manual:** tutup aplikasi, ganti `pos.db` di folder data dengan file backup, hapus
  `pos.db-wal`/`pos.db-shm` lama, lalu buka aplikasi.
- **Migrasi skema:** saat aplikasi baru membuka database versi lama, migrasi dijalankan otomatis
  dan database lama dicadangkan menjadi `pos-sebelum-update-YYYYMMDD-HHMMSS.db` di folder data.
  Backup pra-migrasi terenkripsi; untuk memulihkannya di komputer lain sertakan `backup.key`.
  Backup dengan skema lebih baru daripada aplikasi ditolak agar data tidak rusak.

## Catatan penting: Smart App Control

Paket bawaan belum ditandatangani secara digital. Build dapat ditandatangani Authenticode melalui
`tools/SignArtifact.ps1` dengan sertifikat yang dikonfigurasi (lihat **Keamanan operasional**).
Jika Windows di komputer toko mengaktifkan **Smart App Control**, aplikasi yang belum ditandatangani
dapat diblokir saat dijalankan. Pilihannya:

- gunakan komputer yang Smart App Control-nya tidak aktif, atau
- tanda tangani aplikasi dengan sertifikat code signing yang dipercaya, atau
- distribusikan lewat mekanisme pemasangan yang didukung (misalnya Microsoft Store/MSIX yang ditandatangani).

Menonaktifkan Smart App Control bukan tindakan yang disarankan dan dapat memerlukan reset Windows.
Pada pengujian, installer dan aplikasi berhasil dipasang serta dibuka di PC dengan **SAC nonaktif**.
Perlu diketahui, SAC yang sudah dimatikan tidak dapat diaktifkan kembali tanpa reset Windows; ini
adalah keputusan keamanan yang perlu disadari.

## Keamanan operasional

- **Satu instance:** aplikasi memakai named mutex per folder data (`Local\HeePOS.SingleInstance.<hash>`).
  Membuka HeePOS kedua pada folder data yang sama menampilkan pesan dan langsung ditutup; instance
  QA/dev dengan `HEEPOS_DATA` berbeda tidak saling memblokir.
- **Otorisasi di repository:** tindakan pemilik (produk, stok, kategori, pemasok, PO, opname,
  member, keuangan pemasok, kas masuk/keluar, dan pengaturan yang diaudit) divalidasi ulang di
  lapisan data, bukan hanya disembunyikan di UI. Pembacaan laporan penjualan, laporan operasional,
  riwayat harga, dan keuangan pemasok juga memerlukan sesi pemilik. Sesi yang tidak aktif, akun
  nonaktif, atau kasir yang mencoba tindakan pemilik ditolak sebelum transaksi database berubah.
- **Verifikasi total:** repository menghitung ulang subtotal, diskon, pajak, dan total dari rincian
  barang. Nilai total yang tidak konsisten ditolak, termasuk bila pemanggil melewati UI.
- **Enkripsi database:** `pos.db` memakai SQLCipher 4 (AES-256) dengan raw key dari
  `backup.key`. Database plaintext lama dienkripsi otomatis saat pertama dibuka, dengan
  cadangan `pos-sebelum-enkripsi-*`; restore dari komputer lain melakukan rekey ke kunci lokal.
  **Kehilangan `backup.key` berarti database dan backup terenkripsi tidak dapat dibuka.**
  Saat dibuat/disalin, izin file kunci dibatasi ke pengguna aktif dan pewarisan ACL dimatikan.
  **Pengaturan → Data → Ekspor Plaintext (rollback)** membuat salinan skema 11 tanpa enkripsi
  yang dapat dibuka HeePOS 1.2.7; file itu harus dijaga dan dihapus setelah digunakan.
- **Enkripsi backup:** snapshot baru dan backup pra-migrasi ditulis sebagai kontainer AES-256-GCM
  bertanda `HEEPOS-BACKUP-1`. File `.db` lama tanpa enkripsi tetap dapat divalidasi dan dipulihkan.
  **Pengaturan → Backup → Enkripsi Backup Lama** mengenkripsi backup plaintext lama; setiap file
  divalidasi sebelum/sesudah penggantian dan file tidak valid tidak diubah. Kunci 256-bit dibuat
  otomatis di `%LOCALAPPDATA%\HeePOS\backup.key`; salin file itu bersama backup saat memulihkan di
  komputer lain. Tanpa kunci, backup terenkripsi tidak dapat dibuka. Enkripsi dapat dimatikan
  dengan pengaturan `backup.encrypt=false` untuk kompatibilitas.
- **Code signing:** `tools/SignArtifact.ps1` menandatangani aplikasi, mesin restore, dan installer
  dengan Authenticode (memakai `signtool.exe` bila tersedia, atau fallback
  `Set-AuthenticodeSignature`). Isi salah satu konfigurasi berikut sebelum membangun:
  `HEEPOS_SIGN_PFX` + `HEEPOS_SIGN_PFX_PASSWORD`, atau `HEEPOS_SIGN_CERT_SHA1` (thumbprint di
  certificate store). Opsional: `HEEPOS_SIGNTOOL`, `HEEPOS_SIGN_STORE`, `HEEPOS_SIGN_MACHINE=true`,
  `HEEPOS_SIGN_TIMESTAMP` (isi `none` untuk melewati timestamp), dan `HEEPOS_SIGN_VERIFY=true`.
  Tanpa sertifikat, build tetap berjalan dengan peringatan bahwa signing dilewati.

## Status pengujian

**Cakupan pengujian otomatis (jumlah aktual dicetak smoke runner):** format tanggal dan versi skema database, produk, kategori,
stok masuk, biaya rata-rata, batch kedaluwarsa, penjualan, pengurangan stok, retur, void, laporan,
ekspor/impor Excel, PIN dan penguncian PIN, TOTP, token bantuan, QRIS (validasi, nominal, CRC, decode
gambar), backup dan retensi backup, audit aktivitas, validasi/pemulihan database, penjadwalan backup,
pemeriksaan integritas, log aplikasi, logo/SALINAN struk, ekspor laporan Excel, serta pemeriksaan
pembaruan dan checksum.

**Sudah diuji di UI dan alur nyata:**

- Produk: tambah produk, ubah harga, nonaktifkan/aktifkan, serta impor Excel melalui dialog file.
- Stok: stok masuk, koreksi stok, dan batch tanggal kedaluwarsa.
- Kasir: scan barcode (input keyboard), keranjang, diskon barang 10%, diskon transaksi,
  pajak termasuk dan eksklusif, pembayaran tunai, transfer, dan QRIS.
- Riwayat: retur sebagian dengan stok kembali, serta pembatalan/void.
- Laporan: cetak laporan ke PDF.
- Backup: backup manual dan file backup terbentuk.
- Ekspor laporan Excel dari halaman Laporan (dialog simpan file dan file `.xlsx` terbentuk).
- Tab Aktivitas menampilkan audit backup/PIN; tab Tentang menampilkan versi, changelog, dan pemeriksaan pembaruan.
- Pemeriksaan integritas database menampilkan "Database sehat" dan log aplikasi dibuat di folder data.
- Struk: pengaturan logo tampil dan cetak ulang diberi tanda SALINAN (dokumen diuji otomatis).
- Pulihkan data dari dalam aplikasi: validasi backup, konfirmasi ringkasan data, data lama
  dicadangkan ke `sebelum-restore-*`, produk penanda hilang, dan aplikasi menutup otomatis.
- Migrasi database pada data lama: backup `pos-sebelum-update-*` terbentuk dan versi skema naik.
- PIN: aktivasi + authenticator (diuji pengguna di ponsel), reset PIN (diuji pengguna),
  proteksi penyimpanan pengaturan, penonaktifan PIN, dan verifikasi token bantuan.
- Struk: cetak ke PDF dan render; diskon, pajak, serta detail transfer tampil.
- Installer: instalasi di PC lain dengan SAC nonaktif, restore backup valid, penolakan file tidak
  valid, instalasi senyap, dan uninstall yang tidak menghapus data.
- Backup/restore dan QRIS juga telah diuji berhasil oleh pengguna pada komputer toko.
- Volume data besar: 20.000 produk dan 100.000 transaksi (database ±40 MB) diuji otomatis dan
  dibuka di aplikasi. Startup ±2,8 detik, impor Excel 20.000 produk ±3 detik, laporan tahunan
  < 300 ms, backup ±0,3 detik, dan validasi backup ±1 detik. Pencarian riwayat dengan kata kunci
  langka pada 100.000 transaksi ±1,6 detik.
- Impor Excel: 10.000 dan 20.000 baris diuji, termasuk impor ulang untuk memperbarui produk.
- Pembelian: pemasok, PO, penerimaan barang, stok bertambah, dan harga rata-rata diperbarui.
- Opname: sesi hitung fisik, selisih, penyesuaian stok, dan riwayat.
- Member: kode otomatis, poin dari transaksi, dan total belanja.
- Split payment: satu transaksi dengan tunai + QRIS, tersimpan sebagai pembayaran campuran.
- Kas: shift buka/tutup, kas masuk/keluar, kas seharusnya, dan selisih kas.
- Simulasi listrik mati: proses dibunuh paksa saat transaksi belum commit dan setelah commit;
  transaksi yang belum commit dibatalkan, transaksi commit tetap ada, stok konsisten, dan
  `PRAGMA integrity_check` tetap `ok`.
- Upgrade installer lama `MinimarketPos` menjadi `HeePOS`: folder dan shortcut lama dibersihkan,
  registry menunjuk HeePOS, dan data toko dipertahankan.
- Auto-update: deteksi versi, verifikasi checksum, pemasangan senyap, dan pembukaan ulang otomatis.

**Belum diuji dengan perangkat/lingkungan nyata:**

- Printer thermal 58/80 mm dan A4 fisik (driver, ukuran kertas, auto-cut, cetak ulang).
- Scanner barcode USB fisik dan perilaku input scanner berkecepatan tinggi.
- QRIS di beberapa bank/e-wallet sekaligus, settlement, dan pemakaian berulang.
- Instalasi di PC dengan Smart App Control aktif, pengujian SmartScreen, dan penerbitan sertifikat code signing produksi.
- Backup/restore saat drive eksternal terputus dan ruang disk penuh.
- Pemutusan listrik fisik/hardware saat transaksi (simulasi proses dibunuh paksa sudah lulus).
- Impor Excel dengan barcode duplikat, kolom tidak lengkap, file terkunci, dan produk nonaktif.
- Penggunaan harian jangka panjang (>1 tahun) dan volume di atas 100.000 transaksi.
- Pemasangan pembaruan end-to-end dengan installer versi lebih baru di PC toko (pemeriksaan versi, checksum, dan skrip pembaruan sudah diuji otomatis).

## Perbaikan dari pengujian langsung

- Struk diperbaiki: baris barang kini memakai harga bruto, subtotal bruto, lalu diskon item
  dipotong satu kali di bagian total. Sebelumnya diskon item tampil membingungkan karena barang
  sudah ditampilkan dengan harga neto sekaligus menampilkan baris diskon.
- Impor Excel dipercepat dengan menyimpan semua baris dalam satu koneksi/transaksi: 10.000 produk
  turun dari ±140 detik menjadi ±2,5 detik, dan impor ulang dari ±119 detik menjadi ±0,8 detik.

## Yang belum dikerjakan

- Penerbitan dan pengujian sertifikat code signing produksi (pipeline signing sudah tersedia).
- Versi LAN/multi-user dan multi-outlet/cloud sebagai aplikasi terpisah.
- Integrasi payment gateway otomatis (QRIS saat ini dikonfirmasi manual).

## Prioritas sebelum dipakai produksi

1. Instalasi di PC toko bersih dan kebijakan keamanan Windows.
2. Uji printer dan scanner yang akan dibeli.
3. Uji QRIS nominal kecil di minimal dua aplikasi bank/e-wallet; pastikan dana masuk.
4. Uji backup/restore dan simulasi listrik mati saat transaksi.
5. Uji impor Excel dan alur stok dengan data nyata.
6. Uji PIN/authenticator di ponsel pemilik dan prosedur bantuan reset.

## Struktur proyek

```
src/HeePOS        Aplikasi WPF
  Data                   SQLite, repository
  Models                 Model data
  Infrastructure         Perilaku input nominal dan konverter
  Services               QRIS, TOTP, backup, struk, Excel
  ViewModels             Logika tampilan
  Views                  Tampilan dan dialog
tests/SmokeTest          Tes fungsional inti + uji beban data besar (mode --perf)
tests/HeePOS.Tests       Unit test xUnit + coverage (coverlet)
tools/PosSupportTool     Alat pembuat token reset PIN
tools/SupportKey         Kunci privat/publik bantuan (PRIVAT - jangan dibagikan)
```

## Tes

Unit test xUnit beserta coverage:

```powershell
pwsh -File tests/RunUnitTests.ps1 -Configuration Release
```

Hasil coverage (format Cobertura/XML dari coverlet) ditulis ke `tests/TestResults/`. Untuk
menjalankan langsung:

```powershell
dotnet test tests/HeePOS.Tests/HeePOS.Tests.csproj `
  --collect:"XPlat Code Coverage" --results-directory tests/TestResults
```

Smoke suite (integrasi end-to-end):

```powershell
dotnet run --project tests/SmokeTest/SmokeTest.csproj
```

Smoke suite mencakup pemeriksaan untuk logika inti, QRIS, PIN/TOTP dan penguncian PIN, penjualan,
retur, laporan, ekspor/impor Excel (termasuk kasus tepi), pemasok/purchase order, stok opname,
member/poin, split payment, kas/drawer, backup dan retensi, audit aktivitas, migrasi/versi skema,
validasi/pemulihan database, integritas, log aplikasi, pembaruan/checksum, penjadwalan backup,
dan struk. Tes memakai folder data sementara dan tidak menyentuh data toko.

### Uji beban data besar (opsional)

```powershell
# Default: 10.000 produk + 50.000 transaksi
dotnet run --project tests/SmokeTest/SmokeTest.csproj -- --perf

# Ukuran khusus
dotnet run --project tests/SmokeTest/SmokeTest.csproj -- --perf 20000 100000
```

Uji beban membuat Excel besar, mengimpor produk, mengisi transaksi, lalu mengukur impor, pencarian,
laporan tahunan, riwayat, backup, dan validasi restore. Batas waktu yang terlalu lama dianggap gagal.
Tes ini memakai folder data sementara sendiri dan tidak menyentuh data toko.

### Simulasi listrik mati

```powershell
pwsh -File tests/PowerLossTest.ps1
```

Skrip ini membuka transaksi, membunuh proses secara paksa, lalu memeriksa database:
transaksi yang belum commit harus dibatalkan, transaksi yang sudah commit harus tetap ada,
stok harus konsisten, dan `PRAGMA integrity_check` harus `ok`. Ini mensimulasikan aplikasi
mati mendadak, bukan pemutusan listrik fisik pada hardware/drive.

Jika Smart App Control memblokir hasil build yang belum ditandatangani, tes dapat dijalankan
melalui host PowerShell 7 yang memuat assembly dari memori; prosedur internal ini tidak diperlukan
di komputer toko yang Smart App Control-nya tidak aktif.

### Perubahan kandidat 1.2.2

Impor Excel menampilkan progres dan berjalan di latar. Tombol Batalkan meminta
pembatalan kooperatif; saat pembacaan awal workbook oleh pustaka Excel, aplikasi
menunggu tahap tersebut selesai sebelum membatalkan. Pembatalan sebelum commit
membatalkan seluruh perubahan impor; jika commit sudah selesai, hasil tetap dilaporkan
berhasil. Dialog modal menahan pengeditan lewat jendela utama selama impor.

Pada draf PO, memilih produk lain memuat ulang harga beli dan qty. Jika produk yang
sama ditambahkan dengan harga berbeda, ubah harga baris yang sudah ada terlebih dahulu;
harga tidak diganti diam-diam. Nilai grid yang tidak valid harus diperbaiki sebelum simpan.

Backup manual menampilkan progres di worker tanpa tombol pembatalan. Backup otomatis
saat mulai/timer juga berjalan di worker; kegagalan ditampilkan pada status aplikasi.
Saat aplikasi ditutup, backup yang masih aktif ditunggu sampai selesai. Restore akan
ditolak selama backup memegang akses database; tunggu backup selesai lalu coba lagi.

Laporan dibaca sebagai satu snapshot konsisten. Memuat dan mengekspor laporan berjalan
di worker; pembatalan dapat menunggu query SQL atau penulisan workbook aktif selesai.
Laporan sebelumnya tetap ditampilkan bila pemuatan dibatalkan, dengan periode data
yang sebenarnya pada bagian bawah layar. Ekspor yang dibatalkan sebelum publikasi
mempertahankan file tujuan lama. Dialog cetak dan interaksi printer tetap di thread UI.

Total transaksi harus lebih dari nol, termasuk setelah diskon dan penukaran poin.
Transaksi dengan total nol tidak dapat dibayar. Nomor invoice, PO dan opname tetap
memiliki minimal empat digit, lalu meningkat menjadi 10000, 10001, dan seterusnya;
nomor yang melampaui batas integer ditolak agar tidak berulang dari awal.

### Pemeriksaan otomatis dan dependency

Source mematok .NET SDK **10.0.403** lewat `global.json`; pasang versi tersebut untuk
build lokal. NuGet memakai feed nuget.org dan `packages.lock.json` untuk keempat
project. Target `win-x64` aplikasi/mesin restore ikut dikunci. Perubahan dependency
atau target runtime memerlukan regenerasi dan review lock file yang disengaja.
Script publish menolak perubahan graph dependency yang belum diperbarui pada lock.

```powershell
dotnet restore HeePOS.slnx --locked-mode
dotnet build HeePOS.slnx -c Release --no-restore -warnaserror
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -Configuration Release -NoBuild
```

Untuk host pengembangan yang memerlukan loader memori, tambahkan `-FromMemory` pada
perintah tes. Workflow `.github/workflows/ci.yml` menjalankan restore/build/tes pada
Windows untuk push kode dan pull request. Load test 10.000 produk/50.000 transaksi
tersedia melalui **Run workflow** dengan opsi `run_load_test`. CI tidak menerbitkan
installer dan tidak memerlukan kunci signing privat. SDK/dependency dipatok; hasil
installer bertanda tangan belum dijamin identik byte per byte.

Tombol **Tambah** pada kasir sekarang memproses barcode yang tepat maupun hasil
pencarian yang dipilih, sama seperti Enter. Tombol dinonaktifkan saat input kosong.
Audit perubahan bisnis utama disimpan dalam transaksi yang sama; bila pencatatan
tersebut gagal, perubahan data ikut dibatalkan. Audit operasional backup/auth dan
aksi lain yang belum dipindahkan tetap memiliki kebijakan masing-masing.

### Perubahan kandidat 1.2.3

Pengaturan Backup menyediakan **Interval backup otomatis (menit)**, 15-1440 menit,
default **1440 menit / 24 jam**. Gunakan **Simpan Pengaturan Backup** untuk menerapkan
jadwal tanpa langsung membuat snapshot; **Backup Sekarang** tetap tersedia dan memakai
validasi settings yang sama. Kedua tindakan memerlukan PIN pemilik bila PIN aktif.

Jadwal dihitung dari waktu snapshot sukses dalam UTC, diperiksa setiap menit selama
aplikasi terbuka, saat mulai dan saat keluar. Backup manual menetapkan baseline baru.
Perubahan interval dibaca dari database; kegagalan tidak memajukan waktu sukses,
sehingga jadwal yang sudah due dapat dicoba ulang. Perubahan folder mereset penanda
lama dan memicu backup ke lokasi baru. Untuk data lama yang hanya menyimpan tanggal,
mode default mempertahankan perilaku harian sampai snapshot presisi pertama tersedia;
interval yang lebih pendek membuat baseline segera. Jam mundur/timestamp rusak juga
membuat baseline baru. Interval, durasi pekerjaan, aplikasi yang tidak berjalan dan
kegagalan backup perlu diperhitungkan dalam target kehilangan data toko.

Audit kategori mencakup tambah/rename/hapus serta kategori yang dibuat melalui
produk/impor. Settings konfigurasi individual diaudit atomik; audit otomatis hanya
menyimpan nama pengaturan, bukan nilainya. Metadata operasional dan secret tidak
masuk audit konfigurasi otomatis. Perubahan ini tersedia pada kandidat installer 1.2.3; paket 1.2.2 tetap memiliki perilaku sebelumnya.

### Kandidat 1.2.4: penerimaan PO bertahap

Kandidat 1.2.4 menyediakan penerimaan PO parsial melalui Pembelian → pilih PO →
Terima. Isi qty yang benar-benar datang per barang (0 dilewati) dan kedaluwarsa
opsional dalam format `yyyy-MM-dd`. Tanggal kosong tetap berarti Belum diketahui.
Untuk satu produk dengan beberapa tanggal kedaluwarsa, simpan penerimaan terpisah.
Status Diterima sebagian tersedia sebagai filter; PO selesai hanya setelah semua
sisa nol. PO yang telah diterima sebagian tidak dapat diedit atau dibatalkan.
Stok, harga rata-rata, batch FEFO, qty penerimaan, status dan audit disimpan atomik.
Qty melebihi sisa, baris ganda atau baris dari PO lain ditolak.

Perubahan ini tersedia di installer kandidat 1.2.4; installer 1.2.3 tetap tidak berubah.
Tampilan baru belum diuji manual di perangkat toko.

### Kandidat 1.2.4: cetak PO, riwayat harga, dan draf opname

- **Pembelian → Purchase Order → pilih PO → Cetak PO**: dokumen A4 melalui dialog printer Windows, termasuk opsi Microsoft Print to PDF. Status, pemasok, qty pesanan/diterima/sisa, harga dan total ikut dicetak.
- **Produk → pilih produk → Riwayat Harga**: harga beli rata-rata dan harga jual sebelum/sesudah perubahan, 100 catatan per halaman. Editor, impor, stok masuk dan penerimaan PO dicatat atomik. Produk lama mendapat Saldo awal migrasi; riwayat sebelum migrasi tidak dibuat-buat.
- **Opname → Mulai Opname**: isi stok fisik hanya untuk barang yang sudah dihitung. Kosong berarti belum dihitung, 0 berarti stok fisik nol. Hasil tanpa selisih tetap dicatat.
- **Simpan Draf** menyimpan hasil dan catatan tanpa mengubah stok. Tutup aplikasi, buka kembali lalu pilih sesi berstatus Draf → **Lanjutkan Draf**. **Selesaikan** menerapkan stok/batch/pergerakan/audit dalam satu transaksi.
- Bila stok berubah sejak hitung, penyelesaian ditolak. **Hitung Ulang** memuat stok terbaru dan mengosongkan seluruh hasil di dialog; hitung fisik kembali, lalu simpan/selesaikan. Edit draf dari revisi lama juga ditolak.
- Daftar sesi opname menyediakan filter Draf/Selesai, halaman 100 sesi dan cetak A4/PDF. Dokumen draf diberi penanda stok belum disesuaikan.

Skema database naik menjadi **6** dengan backup pra-migrasi otomatis. Aplikasi lama
skema 5 tidak dapat membuka database skema 6; rollback memerlukan backup pra-migrasi.
Definisi trigger pencatatan harga diverifikasi sesuai skema saat validasi restore;
trigger tambahan atau yang isinya diubah tetap ditolak.
