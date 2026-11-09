# Rencana Sesi Berikutnya — HeePOS

Tanggal status: 09 November 2026  
Versi saat ini: **1.2.0**  
Skema database source pengembangan: **4** (paket rilis 1.2.0 sebelumnya memakai skema 2)

## Status saat ini

### Fitur single-store yang sudah ada

- Kasir: barcode, diskon item/transaksi, pajak, tunai, QRIS, transfer.
- Produk, kategori, stok masuk, koreksi stok, batch kedaluwarsa, impor Excel.
- Riwayat, retur sebagian, void.
- Laporan penjualan, laba, produk terlaris, metode pembayaran.
- Struk 58/80/A4, logo, SALINAN.
- Backup otomatis/manual, retensi backup, restore dalam aplikasi, migrasi skema.
- Audit aktivitas, PIN + TOTP, batas percobaan PIN, log aplikasi, cek integritas.
- Auto-update dari folder lokal/USB/network share + checksum.
- **Baru di 1.2.0:**
  - Pemasok dan purchase order (PO) + penerimaan barang.
  - Stok opname.
  - Member dan poin.
  - Split payment (tunai/QRIS/transfer).
  - Kas/drawer: buka/tutup shift, kas masuk/keluar, kas seharusnya, selisih.
- Migrasi data lama `%LOCALAPPDATA%\MinimarketPos` → `%LOCALAPPDATA%\HeePOS`.
- Upgrade installer lama `MinimarketPos` → `HeePOS` membersihkan folder/shortcut lama.

### Verifikasi terakhir

- **133 tes otomatis: SEMUA LULUS.**
- **6 pemeriksaan power-loss (proses dibunuh): SEMUA LULUS.**
- Installer 1.2.0 berhasil dipasang, versi file `1.2.0.0`, data lama dipertahankan.

### Paket baseline sebelum koreksi audit (checksum historis)

```
installer\output\HeePOS-Setup-1.2.0.exe
```

```
56eb945b9a8ba1ea35b0b3f5af9903815267b434f084de73f32a67fe71bd4b95  installer\output\HeePOS-Setup-1.2.0.exe
```

Catatan: pada percobaan pertama installer sempat keluar dengan kode 1 karena kebijakan
Application Control/SAC di PC pengembangan; percobaan berikutnya berhasil. Perlu diuji ulang
di PC bersih.

## Tujuan sesi berikutnya

1. Stabilkan rilis single-store 1.2.x.
2. Selesaikan validasi hardware dan power-loss fisik.
3. Rancang dan mulai versi **HeePOS LAN / Multi-User**.
4. Siapkan rancangan versi **HeePOS Cloud / Multi-Outlet**.
5. Perbarui dokumentasi, screenshot, dan paket rilis.

## Prioritas P0 — sebelum produksi

### Koreksi hasil audit — dikerjakan sebelum perluasan fitur

- [x] Batasi ulang diskon item saat qty turun; tolak item tidak valid di repository.
- [x] Buka pengeditan stok fisik opname, commit input grid sebelum menyimpan, dan minta PIN sebelum commit opname.
- [x] Minta PIN sebelum penyimpanan pengaturan backup dan penerimaan PO yang mengubah stok/harga beli.
- [x] Pisahkan tes token bantuan dari kunci privat operasional menggunakan pasangan RSA sementara dalam memori.
- [x] Tambahkan regresi diskon/qty, penolakan item negatif tanpa perubahan stok, dan properti edit grid opname.
- [x] Rekonsiliasi nominal refund dengan diskon transaksi/potongan poin, pajak, dan sisa pembulatan melalui alokasi kumulatif total akhir ke barang.
- [x] Koreksi kas masuk pembayaran campuran setelah kembalian, laporan pembayaran bersih, dan tunai bersih saat void.
- [x] Validasi pembayaran di repository dan dialog split: tolak pembayaran kurang, nominal negatif, metode tidak dikenal, dan kelebihan nontunai walaupun ada tunai.
- [x] Batasi refund tunai kumulatif pada tunai bersih penjualan; kebijakan tunai lebih dahulu, sisanya nontunai manual ditampilkan di hasil retur.
- [x] Balikkan poin dan total belanja member pada retur; validasi saldo member aktif saat commit, tanpa memakai poin yang baru diperoleh untuk memenuhi penukaran.
- [x] Selaraskan bruto, diskon, pajak, biaya, retur, dan pembayaran pada ringkasan/harian/produk/pembayaran, Excel, dan cetak; muat ulang periode sebelum ekspor/cetak.
- [x] Jalur aplikasi: validasi tabel/kolom/default/primary key/relasi/indeks unik dan foreign key data; uji migrasi pada salinan, lalu validasi file staging yang akan dipasang.
- [x] Jalur installer: ganti pemeriksaan header/substring dengan mesin PosRestoreTool yang memakai source validator aplikasi; validasi sebelum instalasi dan ulangi pada staging saat restore.
- [x] Jalur aplikasi: gunakan staging unik, flush, checkpoint WAL, lease akses eksklusif lintas proses, dan File.Replace dengan backup database lama; hentikan akses sampai restart setelah restore UI.
- [x] Jalur installer memanggil RestoreService yang sama untuk penggantian atomik, lease akses, dan backup database lama.
- [ ] Uji end-to-end installer dengan mesin restore baru pada Windows/VM bersih, termasuk silent mode dan kebijakan Application Control.
- [x] Wajibkan tanda tangan RSA-PSS pada manifest, SHA256 paket, verifikasi ulang saat staging, kunci publik tertanam, nama installer tanpa path/link, dan PIN saat pemasangan.
- [ ] Uji update bertanda tangan end-to-end dengan versi rilis lebih tinggi pada PC/VM bersih; tetapkan versi rilis dan code signing Windows.
- [x] Ledger batch untuk stok awal/impor, masuk, PO, koreksi, opname, penjualan, retur, dan void; alokasi asal per item penjualan serta rekonsiliasi migrasi skema 4.

Verifikasi batch awal: `dotnet build HeePOS.slnx --no-restore --nologo` berhasil
dengan 0 warning/error; seluruh smoke test termasuk regresi baru lulus melalui host
PowerShell 7 STA dengan assembly dimuat dari memori dan resolver native SQLite.
Eksekusi langsung `dotnet run` diblokir Application Control (0x800711C7).
Kebijakan keamanan Windows tidak diubah. Interaksi dialog PIN secara manual dan
pengujian hardware tetap belum diverifikasi pada batch ini. Temuan finansial,
restore, serta updater di atas masih terbuka; batch ini belum menuntaskan seluruh P0.

### Validasi operasional

Batch kedaluwarsa: skema 4 mencatat sale_item_batches agar retur/void penjualan baru
memulihkan batch asal. Penjualan dan pengurangan fisik memakai FEFO (tanggal terdekat
lebih dahulu, tanpa tanggal terakhir). Penambahan stok yang tanggalnya tidak diketahui
(stok awal/impor, PO penuh saat ini, koreksi/opname lebih) masuk batch tanpa tanggal;
UI menandainya "Belum diketahui". Retur rusak tidak menambah batch, dan retur berikutnya
melewati unit rusak yang sudah diproses. Retur penjualan lama tanpa alokasi asal masuk
batch tanpa tanggal; tanggal historis yang tidak pernah dicatat tidak direkonstruksi.
Migrasi mengurangi batch berlebih dengan mempertahankan urutan FEFO, lalu mengisi
kekurangan sebagai batch tanpa tanggal, tanpa mengubah stok produk. Database lama
dibackup sebelum migrasi. Build 0 warning/error dan seluruh smoke test lulus, termasuk
FEFO, asal batch retur/void, stok masuk/PO/koreksi/opname, rollback multi-item, dan
migrasi v3 dengan saldo batch berlebih/kurang. Installer belum dibangun ulang untuk
skema 4 dan keamanan updater. Pemeriksaan tanggal fisik barang tetap diperlukan.

Batch keamanan updater:
Build solusi tanpa warning/error dan seluruh smoke test lulus, termasuk signature
hilang/berubah, kunci tidak dipercaya, path traversal, checksum wajib, staging paket
yang berubah, dan hasil Check palsu. Script signer diuji pada paket uji lokal dan
signature diverifikasi dengan public key. Installer dari batch sebelumnya belum
dibangun ulang untuk memuat updater ini; paket rilis final masih menunggu validasi.

Distribusi pembaruan memerlukan installer, update.json,
dan update.json.sig (Base64 RSA-PSS SHA256 atas byte persis update.json). Kunci
pembaruan terpisah dari kunci bantuan; public key embedded, private key lokal di
tools/UpdateKey/update-key.private.pem diabaikan Git dan harus dicadangkan aman.
tools/SignUpdate.ps1 (PowerShell 7) membuat manifest/hash/signature; build installer
memanggilnya bila kunci tersedia. Jangan mengedit manifest setelah ditandatangani.
Checksum saja atau manifest tanpa signature ditolak. Test menggunakan pasangan kunci
sementara, bukan private key operasional. PIN diperiksa ulang saat pasang; updater
menunggu PID aplikasi keluar alih-alih jeda 4 detik. Ini tidak menggantikan Authenticode
untuk installer/aplikasi/helper, dan belum diuji pemasangan versi lebih tinggi end-to-end.

Batch installer restore: PosRestoreTool adalah helper console self-contained Windows
x64, dibangun dari file source Db/DatabaseAccess/RestoreService yang sama, tanpa WPF.
Installer mengekstrak helper ke folder sementara dan memanggil validate sebelum
instalasi, lalu restore sebelum perubahan file aplikasi. Mode senyap menggunakan
RESTOREFILE tanpa dialog konfirmasi tambahan; helper yang diblokir Windows atau
exit code bukan nol membatalkan proses. Build solusi dan seluruh smoke test lulus,
termasuk kontrak perintah, path dengan spasi, penolakan backup invalid tanpa mutasi,
dan restore valid. Uji pemasangan penuh belum dijalankan pada PC/VM bersih.
Paket yang dibangun selama audit adalah paket uji lokal dengan nomor versi lama;
versi rilis/checksum final harus diperbarui sebelum distribusi, dan skema data sudah 3.

Batch restore atomik aplikasi: koneksi Db memegang shared file lease hingga ditutup;
restore memerlukan exclusive lease yang gagal bila masih ada koneksi aktif. Sebelum
File.Replace, staging dimigrasi/divalidasi, jurnal staging dijadikan DELETE dan di-flush;
database aktif di-checkpoint dan handle eksternal diperiksa. File.Replace sekaligus
menyimpan file database lama di folder cadangan unik. Tidak ada jalur hapus database
sebelum replace atau rollback salinan mentah setelah commit. Error metadata setelah
commit hanya dicatat sebagai peringatan. Restore UI memblokir akses Db sampai restart
dan melewati backup saat exit agar cache pengaturan lama tidak menulis ke data baru.
Build tanpa warning/error; smoke test mencakup koneksi aktif, file terkunci, pengunci
dari proses PowerShell terpisah, backup sebelum replace, cleanup staging, dan restart.
Lease lintas proses berlaku bagi versi aplikasi yang memakai mekanisme ini; tool SQLite
eksternal/binary lama tidak ikut protokol. Pemutusan listrik fisik saat File.Replace
belum diuji. Jalur restore installer masih belum diperbarui dan installer belum dibuat.

Batch validasi restore aplikasi: build tanpa warning/error dan seluruh smoke test
lulus melalui host PowerShell STA, termasuk restore v2 ke skema terkini.
Validator membandingkan struktur sesuai versi dengan
skema referensi dalam memori, menolak view/trigger tak dikenal, dan mencoba migrasi
tanpa mengubah file backup asli atau data aktif. Restore memasang file staging yang
sudah dimigrasi (bukan menyalin ulang sumber setelah validasi). Tes mencakup backup
v2, skema masa depan, tabel/kolom/indeks unik hilang, foreign key yatim, trigger,
versi salah, dan database palsu empat tabel. Penggantian atomik/penguncian lintas
proses dan validasi installer tetap belum selesai; installer baru belum dibuat.

Batch laporan: bruto = subtotal tersimpan + diskon item; diskon mencakup item,
transaksi, dan potongan poin. Penjualan bersih tetap termasuk pajak, setelah refund.
Penjualan dicatat pada tanggal jual, refund pada tanggal retur (dapat negatif pada
periode yang hanya berisi retur). Pajak retur dibalik secara kumulatif terhadap
nilai refund; biaya dibalik hanya untuk barang restock, sehingga barang rusak tetap
menjadi biaya. Produk dikelompokkan berdasarkan ID dan nominalnya dialokasikan dari
total akhir; qty dan omzet dikurangi retur. Pembayaran dialokasikan untuk refund
dengan urutan Tunai, QRIS, Transfer; pengembalian nontunai tetap manual. Transaksi
void dikecualikan berdasarkan status saat laporan dibuka, sehingga void dapat
mengubah laporan periode asal (belum memakai jurnal void berdasarkan tanggal).
Build tanpa warning/error dan seluruh smoke test lulus, termasuk penjualan dengan
diskon/pajak, retur beda hari, restock/rusak, rekonsiliasi harian/pembayaran dan
kesamaan nilai Excel. Data refund historis yang sudah salah belum dikoreksi otomatis.

Verifikasi batch member: build 0 warning/error dan seluruh smoke test lulus melalui
host PowerShell STA, termasuk migrasi v2 ke v3 beserta backup, retur bertahap,
penolakan saldo kurang dengan rollback stok/penjualan, saldo negatif, dan void.
Batch member: skema 3 menambahkan `member_sale_reversals` untuk menyimpan jumlah
poin diperoleh yang dibalik, poin ditukar yang dipulihkan, dan belanja yang dibalik
per penjualan. Retur sebagian memakai alokasi kumulatif per barang; perubahan member,
ledger, refund, dan stok berada dalam satu transaksi. Poin yang sudah terpakai dapat
menyebabkan saldo negatif ketika pembelian asal diretur/void; saldo ini ditutup oleh
poin belanja berikutnya dan tidak dapat ditukar. UI membatasi poin yang bisa ditukar
minimal nol. Data retur sebelum skema 3 tidak direkonsiliasi massal: saat retur
berikutnya untuk penjualan lama, sistem menerapkan target kumulatif termasuk retur
sebelumnya. Riwayat lama yang sudah seluruhnya diretur tetap perlu audit terpisah.
Migrasi otomatis membuat backup sebelum perubahan skema; database skema 3 tidak dapat
dibuka kembali dengan binary lama skema 2. Installer baru belum dibuat.

Verifikasi batch retur: build solusi berhasil tanpa warning/error; seluruh smoke test
lulus melalui host PowerShell STA. Regresi mencakup tiga retur bertahap dengan potongan
transaksi/poin dan pajak, sisa pembulatan Rp1, pratinjau sama dengan hasil tersimpan,
batas refund tunai bersih, pemulihan stok, serta penolakan retur setelah seluruh qty
dikembalikan. Nominal retur lama diperhitungkan untuk membatasi refund berikutnya;
kelebihan refund/gerakan kas historis tidak dikoreksi otomatis. Mutasi saldo poin
member dan koreksi laporan setelah retur masih terbuka. Refund tunai saat tidak ada
shift terbuka belum dicatat ke drawer; prosedur operasional perlu memastikan kas dibuka.

Verifikasi batch pembayaran: build seluruh solusi berhasil dengan 0 warning/error;
seluruh smoke test lulus melalui host PowerShell STA, termasuk split dengan kembalian,
void tunai bersih, pembayaran tunai ganda, dan penolakan pembayaran invalid tanpa mutasi
stok/kas. Nominal diserahkan tetap disimpan untuk struk; laporan mengurangi kembalian
sekali per transaksi. Data gerakan kas historis tidak ditulis ulang otomatis; rekonsiliasi
data lama dan alokasi retur berulang masih perlu dikerjakan. Total laporan pembayaran
saat ini masih sebelum refund retur (koreksi laporan retur tetap terbuka).

1. **Uji printer thermal** 58 mm, 80 mm, A4: driver, ukuran kertas, auto-cut, cetak ulang,
   alignment QR/logo.
2. **Uji scanner barcode USB**: input cepat, prefix/suffix, Enter, barcode ganda.
3. **Power-loss fisik / VM**: transaksi sebelum commit, saat commit, setelah commit;
   pastikan rollback/durability, stok konsisten, `integrity_check=ok`.
4. **QRIS nyata**: nominal kecil di minimal 2 bank/e-wallet, settlement, pemakaian berulang.
5. **PC bersih + Smart App Control/SmartScreen**; putuskan code signing.
6. **Backup/restore**: drive eksternal dicabut, disk penuh, folder OneDrive, file rusak.
7. **Trial data nyata**: impor katalog, stok awal, satu hari penjualan, tutup toko.
8. **Installer 1.2.0 di PC bersih**: install, upgrade dari 1.1.1, restore, uninstall.

## Prioritas P1 — penyempurnaan single-store

- **PO**: penerimaan sebagian, batalkan item, riwayat harga beli per pemasok, cetak PO.
- **Stok opname**: simpan draf, lanjutkan, filter kategori/lokasi, snapshot beku, cetak hasil.
- **Member**: level/tier, konfigurasi poin, riwayat transaksi member, validasi penukaran.
- **Split payment**: akun transfer per baris, edit/hapus baris, validasi kelebihan tunai.
- **Kas**: laporan shift (X/Z), refund/void masuk ke kas, kas per kasir, kategori kas masuk/keluar.
- **Laporan baru**: pembelian, opname, member, shift kas, stok per kategori.
- **UI**: screenshot 1.2.0 untuk halaman baru, pagination/filter produk & opname besar,
  sidebar scrollbar bila tinggi layar kecil.
- **Receipt**: uji cetak split/member/poin di printer fisik.
- **Backup**: retensi dan restore diuji dengan data 1.2.0.
- **Code signing** aplikasi + installer.

## Prioritas P2 — HeePOS LAN / Multi-User (versi terpisah)

Tujuan: 2–5 terminal kasir dalam satu toko, data dan stok bersama.

Rancangan yang disarankan:

- **Server lokal** (PC utama atau mini PC) menjalankan service ASP.NET Core minimal API.
- Database server: SQLite WAL untuk 1 toko (awal) atau PostgreSQL untuk toko besar.
- Klien WPF HeePOS terhubung ke server via LAN/HTTP.
- Login user/role: pemilik, admin, kasir; audit per user.
- Shift kas per terminal; nomor transaksi unik per terminal.
- Sinkronisasi real-time produk/stok/transaksi; retry saat koneksi putus.
- Instalasi: server + client, pairing kode toko, backup server.
- Lisensi per toko/per terminal; installer/edition terpisah.
- Migrasi data dari single-store: ekspor/impor atau upgrade skema.

Yang harus diputuskan sebelum coding:

- SQLite server vs PostgreSQL.
- Model lisensi dan harga LAN.
- Perilaku saat LAN putus (blokir transaksi atau antre lokal).
- Apakah client boleh offline sementara.

## Prioritas P3 — HeePOS Cloud / Multi-Outlet (versi terpisah)

Tujuan: banyak cabang, dashboard pusat, akses pemilik dari luar toko.

- API cloud + PostgreSQL, multi-tenant (toko → outlet → device).
- Sinkronisasi outlet dengan outbox/queue; konflik stok dan harga.
- Dashboard pusat: penjualan, stok, transfer antar-cabang, user/role.
- Membership lintas cabang, harga per cabang.
- Langganan/billing, onboarding, backup cloud, monitoring.
- Keamanan: enkripsi, audit, rate limit, rotasi kunci.
- Aplikasi/edition dan installer terpisah dari single-store/LAN.

## Utang teknis / catatan

- PO baru mendukung penerimaan penuh, belum parsial.
- Opname hanya menyimpan baris yang berbeda; belum ada draf/resume.
- Poin member memakai aturan tetap 1 poin/Rp10.000 dan 1 poin = Rp100.
- Split payment memakai tiga metode tetap; detail transfer masih generik.
- Refund/void kas memakai pendekatan kas tunai; perlu laporan shift lebih rinci.
- Belum ada multi-user/role/LAN/cloud.
- Belum code signing; SmartScreen/SAC masih risiko.
- Screenshot halaman baru 1.2.0 belum masuk galeri.
- Uji installer pertama sempat gagal karena SAC; ulangi di PC bersih.

## Perintah verifikasi

```powershell
dotnet build HeePOS.slnx
powershell -ExecutionPolicy Bypass -File publish.ps1
powershell -ExecutionPolicy Bypass -File build-installer.ps1
```

Tes fungsional (PC dengan SAC aktif memakai host PowerShell):

```powershell
dotnet run --project tests/SmokeTest/SmokeTest.csproj
```

Simulasi proses mati mendadak:

```powershell
pwsh -File tests/PowerLossTest.ps1
```

Uji beban:

```powershell
dotnet run --project tests/SmokeTest/SmokeTest.csproj -- --perf 10000 50000
```

## Checklist penerimaan sesi berikutnya

- [ ] 133 tes tetap lulus setelah perubahan.
- [ ] Power-loss test lulus.
- [ ] Printer 58/80/A4 teruji.
- [ ] Scanner teruji.
- [ ] QRIS 2 aplikasi bank teruji + settlement.
- [ ] Installer 1.2.0 di PC bersih.
- [ ] Upgrade 1.1.1 → 1.2.0 diuji dengan data nyata.
- [ ] Screenshot halaman Pembelian, Opname, Member, Kas, split payment diperbarui.
- [ ] Code signing diputuskan/dilakukan.
- [ ] Dokumen desain LAN disetujui sebelum implementasi.

## File penting

```
src/HeePOS/Data/Db.cs                     skema + migrasi v2
src/HeePOS/Data/SupplierRepository.cs
src/HeePOS/Data/PurchaseOrderRepository.cs
src/HeePOS/Data/StockOpnameRepository.cs
src/HeePOS/Data/MemberRepository.cs
src/HeePOS/Data/CashDrawerRepository.cs
src/HeePOS/ViewModels/PurchasingViewModel.cs
src/HeePOS/ViewModels/StockOpnameViewModel.cs
src/HeePOS/ViewModels/MembersViewModel.cs
src/HeePOS/ViewModels/CashDrawerViewModel.cs
src/HeePOS/ViewModels/CashierViewModel.cs  member + split payment
src/HeePOS/Views/PurchasingView.xaml
src/HeePOS/Views/StockOpnameView.xaml
src/HeePOS/Views/MembersView.xaml
src/HeePOS/Views/CashDrawerView.xaml
src/HeePOS/Views/SplitPaymentDialog.xaml
tests/SmokeTest/Program.cs                133 tes
tests/PowerLossTest.ps1                   6 cek power-loss
installer/HeePOS.iss
```
