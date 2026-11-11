# Kandidat HeePOS 1.2.6 / skema 11

10 November 2026. Kandidat uji; belum dinyatakan siap produksi.

Kandidat ini memuat fitur skema 8–11: keranjang tersimpan, satuan tambahan, tagihan/utang
pemasok, retur dan refund tertunda, akun operator, label harga, promo/harga grosir,
persetujuan pemilik, biaya operasional beserta pembatalan, kerugian stok per batch, dan
saran belanja menjadi draf PO.

## Paket yang tersedia

- `installer/output/HeePOS-Setup-1.2.6.exe`, self-contained Windows x64, 76.011.069 byte
  (sekitar 72,5 MiB).
- SHA256: `59095ac8e19220aa512a987aa8cd862984d2bf4fc3cbb7e6a9c462baec8e4750`.
- AppInfo, aplikasi, helper restore, dan installer memakai versi 1.2.6; aplikasi/helper
  memakai skema 11.
- `installer/output/update.json` dan `update.json.sig` memakai manifest bertanda tangan
  dengan public key embedded.
- Verifikasi paket: 20 pemeriksaan lulus (`installer/output/verification-1.2.6.json`).
- Dibangun dari commit `82acd42`; Authenticode masih **NotSigned**.

## Isi paket

Paket ini memuat perubahan pada bagian `[Belum dirilis]` di `CHANGELOG.md`:

- Penjualan yang memuat tunai wajib memakai shift kas terbuka dan mencatat kas bersih ke
  drawer; QRIS/transfer tetap dapat tanpa shift.
- Instalasi tanpa akun operator meminta pembuatan akun Pemilik saat pertama dibuka.
- Navigasi difilter per peran; pilihan halaman pemilik ditolak dengan pesan.
- Error dialog/UI dan dialog editor lama dicatat ke `AppLog`.
- Folder sumber dan pemeriksaan pembaruan otomatis langsung disimpan.
- Dialog PO memakai pencarian SQL; opname memuat 250 baris awal dan mencari sisanya lewat
  SQL; daftar keranjang dibatasi 100; laporan biaya/per kasir berjalan di worker.
- Saran belanja melewati baris yang sudah tidak memenuhi kriteria.
- Aksi sidebar (Ganti Operator, Kelola Akun, Label Harga, Harga Grosir) memakai command.

Paket ini dibangun dari seluruh source pada commit `82acd42`.

## Verifikasi lokal source terbaru

- Locked restore dan build Release dengan warning sebagai error: 0 warning/error.
- Smoke STA FromMemory: **578 pemeriksaan lulus**.
- Matriks restore sintetis skema 2–11: **95 pemeriksaan, 0 gagal**.
- Render WPF kasir/laporan pada 760×420, 1024×768, dan 1366×768: **6 pemeriksaan lulus**.
- Simulasi proses mati pada publish paket: **6 pemeriksaan lulus**; bukan pengujian
  pemutusan listrik fisik.

Perintah:

```powershell
dotnet build HeePOS.slnx -c Release -warnaserror
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -FromMemory -Configuration Release -NoBuild
pwsh -NoProfile -STA -Command '& ./tests/RunSmokeTest.ps1 -FromMemory -Configuration Release -NoBuild -TestArguments @("--release-restore", "C:\QA\restore-1.2.6")'
pwsh -NoProfile -STA -Command '& ./tests/RunSmokeTest.ps1 -FromMemory -Configuration Release -NoBuild -TestArguments @("--layout", "C:\QA\small-screen")'
```

## Validasi yang masih terbuka

- Install/upgrade/restore/uninstall pada PC/VM bersih tanpa runtime tambahan.
- Setup pemilik pertama dan login kasir pada instalasi baru serta upgrade dari database
  lama tanpa akun operator.
- Printer thermal 58/80 mm dan A4 fisik, scanner USB, serta QRIS pada dua bank/e-wallet
  dengan settlement nyata.
- Disk penuh, drive/USB terputus, file terkunci, dan pemutusan listrik fisik.
- Authenticode app/helper/installer, SmartScreen, dan Smart App Control aktif.
- CI remote untuk revisi final dan trial satu hari dengan rekonsiliasi kas/stok/poin.

Migrasi membuat backup pra-migrasi; binary skema 10 tidak dapat membuka database skema 11.
Rollback membutuhkan backup pra-migrasi. Jangan gunakan data toko aktif untuk QA.
