# Rencana Sesi Berikutnya — HeePOS

Tanggal status: 09 November 2026  
Versi saat ini: **1.2.0**  
Skema database: **2**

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

### Paket final saat ini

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
