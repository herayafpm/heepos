# Pengujian installer dan pemulihan data

Runner menguji instalasi senyap, restore valid/invalid, pencadangan database lama,
uninstall dan upgrade binary. Jalankan pada VM/akun Windows khusus yang dapat dibuang,
dengan snapshot VM sebelum pengujian. Jangan gunakan akun toko atau data toko aktif.
Runner menolak lingkungan yang sudah memiliki data, binary, shortcut, atau registrasi
uninstall HeePOS/MinimarketPos. `/DIR` tidak mengalihkan lokasi data atau registrasi.

## 1. Buat fixture pada mesin pengembangan

Gunakan folder hasil absolut yang belum ada. Setelah locked restore dan build Release:

```powershell
pwsh -NoProfile -STA -Command '& ./tests/RunSmokeTest.ps1 -FromMemory -Configuration Release -NoBuild -TestArguments @("--release-restore", "C:\QA\restore-matrix-01")'
```

Perintah ini menjalankan 55 pemeriksaan mesin restore bersama dan menghasilkan
`restore-results.json` serta folder `fixtures`. Fixture memuat produk, ledger stok,
penjualan tunai beserta kembalian, member/poin, shift/gerakan kas, dan pengaturan.
Skema 2–5 dibuat secara sintetis dari skema 6 dengan menghapus objek migrasi terkait.
Fixture ini bukan backup yang dibuat binary historis; upgrade data historis nyata
tetap memerlukan kasus terpisah.

Matriks memeriksa migrasi, isi data bisnis, cadangan sebelum restore, audit, sumber
yang tidak berubah, foreign key, file terkunci, retry, staging, path dengan spasi,
dan kegagalan report setelah commit. Ini menguji source bersama, bukan peluncuran
installer atau executable helper self-contained.

## 2. Siapkan VM bersih

Salin hanya item berikut ke `C:\QA` di dalam VM:

- `tests/InstallerTest.ps1` dan folder `fixtures` hasil langkah 1.
- `HeePOS-Setup-1.2.4.exe` dari `installer/output`.
- Opsional: installer 1.2.1, 1.2.2 atau 1.2.3 untuk pengujian upgrade binary.

Jangan salin kunci privat, database toko, folder publish atau SDK/runtime .NET.
Catat versi Windows, snapshot VM, hash paket dan apakah .NET sudah terpasang.
`dotnetOnPath=false` di laporan hanya mendeteksi PATH; pastikan sendiri VM belum
memiliki runtime untuk membuktikan pemasangan tanpa runtime tambahan.

## 3. Jalankan sebagai pengguna biasa

```powershell
powershell -NoProfile -File C:\QA\InstallerTest.ps1 `
  -Installer C:\QA\HeePOS-Setup-1.2.4.exe `
  -FixtureDirectory C:\QA\fixtures `
  -PreviousInstaller C:\QA\HeePOS-Setup-1.2.3.exe `
  -OutputDirectory C:\QA\hasil-1.2.3-ke-1.2.4 `
  -DisposableMachine
```

Tanpa `-PreviousInstaller`, kasus upgrade binary dilewati. Untuk 1.2.1, kembalikan
snapshot VM bersih lalu jalankan ulang dengan installer asal tersebut. Jalankan
PowerShell biasa, bukan **Run as administrator**. `-DisposableMachine` menyatakan
bahwa akun/VM memang lingkungan uji; runner tetap memeriksa kebersihan akun.

Hasil: `installer-results.json` dan log Inno Setup per kasus. Exit code runner:
`0` semua kasus yang dijalankan lulus, `1` ada kasus gagal, `3` eksekusi terhambat.
Kegagalan preflight menghentikan script sebelum installer dijalankan. Jika ada kasus
gagal, pengujian berhenti dan lingkungan dipertahankan untuk pemeriksaan. Jika setup
masih berjalan setelah 120 detik, periksa proses/log di VM sebelum tindakan berikutnya.
Data hasil uji dan cadangannya tetap ada sesudah uninstall; pulihkan snapshot VM
sebelum pengujian berikutnya.

Application Control dapat menolak installer, aplikasi, atau helper. Catat pesan dan
log aktual; kegagalan meluncurkan helper tidak membuktikan input backup invalid telah
ditolak oleh validator. Jangan menandai jalur restore valid lulus sebelum benar-benar
berhasil. Signature manifest berbeda dengan Authenticode Windows.

## Cakupan yang tetap manual

Runner tidak membuka UI aplikasi. Upgrade binary hanya membuktikan versi executable
berubah dan file database tidak diganti. Uji startup/migrasi aplikasi dengan data
yang dibuat versi asal, update melalui `update.json`/signature, dialog restore/PIN,
scanner/printer/QRIS, disk penuh/drive terputus, dan pemutusan VM/listrik tetap dicatat
di [checklist 1.2.3](RELEASE-CHECKLIST-1.2.3.md). Pengujian satu hari dan rekonsiliasi
operasional juga tetap diperlukan sebelum produksi.

## Hasil lokal 10 November 2026

- Windows 11 Pro 10.0.26300, source `0ff382c` ditambah perubahan pengujian lokal.
- Locked restore dan build Release dengan warning sebagai error lulus.
- Smoke utama: **421 pemeriksaan lulus**. Simulasi proses SQL dihentikan paksa pada
  publish final: **6 pemeriksaan lulus**; ini bukan pemutusan listrik fisik.
- Matriks restore bersama: **43 pemeriksaan lulus**, data sintetis di
  `installer/output/restore-matrix-20261110-01`.
- Verifikasi paket 1.2.3: **20 pemeriksaan lulus**, Authenticode `NotSigned`.
- Peluncuran helper self-contained paket ditolak oleh **Application Control**.
  Probe memakai operasi `validate` dengan file tidak ada dan folder sementara;
  tidak ada operasi restore ke data pengguna. Laporan mesin:
  `installer/output/helper-probe-20261110.json`.
- VM/Windows Sandbox tidak tersedia; **runner installer belum dijalankan pada VM**.
  Pemeriksaan sintaks dan penolakan sebelum eksekusi pada host tidak menggantikan
  pengujian installer. Hasil ini belum menyatakan kandidat siap produksi.

Kit siap salin ke VM: `installer/output/installer-qa-kit-20261110`, berisi runner,
petunjuk ini, fixture, installer asli 1.2.1/1.2.2/1.2.3 dan `packages.json` dengan
checksum setiap installer. Kit ini bahan QA, bukan paket distribusi tambahan.

## Uji wizard/UI upgrade di Windows Sandbox

Runner `InstallerTest.ps1` sengaja tidak membuka UI aplikasi. Untuk membuktikan wizard
upgrade interaktif dan data toko yang dibuat lewat UI (bukan fixture), pakai `tests/ui/`:

```powershell
powershell -NoProfile -File tests/ui/Start-UiSandbox.ps1 `
  -Mode Advanced `
  -OldInstaller installer/output/HeePOS-Setup-1.5.4.exe `
  -NewInstaller installer/output/HeePOS-Setup-1.6.0.exe `
  -OutputDirectory tests/ui/hasil
```

- `-Mode Advanced`: data dibuat lewat UI versi lama (pemilik, 3 produk, member, kas, penjualan
  Tunai + QRIS), aplikasi ditutup, wizard versi baru memilih opsi Advanced dan menelusuri
  seluruh halaman tanpa mengisi restore/key/clean; data harus tetap utuh di versi baru.
- `-Mode OpenApp`: aplikasi versi lama dibiarkan terbuka; wizard harus menampilkan halaman
  "Preparing to Install", menutup aplikasi, lalu menyelesaikan upgrade tanpa kehilangan data.
- `-Mode Clean`: opsi Advanced + "Start with clean data" dicentang; data lama harus pindah
  ke `%LOCALAPPDATA%\HeePOS-cadangan-<tanggal>` dan versi baru meminta pembuatan akun pemilik baru.

Versi lama/baru dibaca dari FileVersion installer yang diberikan.

`Start-UiSandbox.ps1` menyalin `UiTestLib.ps1`, `UiUpgradeTest.ps1`, `RunUiTest.ps1`, dan
kedua installer ke folder share sementara, menulis konfigurasi `.wsb` dengan LogonCommand
`powershell.exe ... RunUiTest.ps1 -Mode <Mode>`, memantau `guest-ui-log.txt`, lalu menyalin
`ui-checks.json`, `ui-log.txt`, dan `screenshots/` ke `-OutputDirectory\<Mode>`.
Runner guest membuat user lokal standar `qa`, menjalankan skrip sebagai user itu (bukan
admin), dan mematikan Sandbox dari dalam setelah hasil tersalin.
Jangan menjalankan pada akun/data toko aktif; selalu pakai Windows Sandbox/VM sekali pakai.
