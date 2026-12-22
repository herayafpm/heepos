# HeePOS untuk pengembang

[README utama](../README.md) · [Panduan pengguna](panduan/README.md)

Aplikasi WPF (.NET 10) dengan database SQLite terenkripsi SQLCipher 4. Versi **1.5.4**, skema data **16**.

## Menyiapkan

.NET SDK dipatok **10.0.403** lewat `global.json`. NuGet memakai `packages.lock.json`; perubahan dependency memerlukan regenerasi lock file yang disengaja.

```powershell
dotnet restore HeePOS.slnx --locked-mode
dotnet build HeePOS.slnx -c Release --no-restore -warnaserror
dotnet run --project src/HeePOS/HeePOS.csproj
```

Untuk mengisolasi data saat pengembangan, set environment variable `HEEPOS_DATA` ke folder lain.

## Struktur

```
src/HeePOS
  Data            SQLite, repository, migrasi
  Models          Model data
  Infrastructure  Perilaku input, konverter
  Services        QRIS, TOTP, backup, struk, Excel
  ViewModels      Logika tampilan
  Views           Halaman dan dialog
  Themes          Gaya kontrol
tests/HeePOS.Tests   Unit test xUnit + coverage
tests/SmokeTest      Uji integrasi dan uji beban
tools/               Alat penandatanganan dan bantuan reset PIN
installer/           Skrip Inno Setup 6
```

## Tes

```powershell
pwsh tests/RunUnitTests.ps1 -Configuration Release
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -Configuration Release

# Uji beban (opsional): default 10.000 produk dan 50.000 transaksi
dotnet run --project tests/SmokeTest/SmokeTest.csproj -- --perf 20000 100000

# Simulasi proses mati mendadak
pwsh -File tests/PowerLossTest.ps1
```

Bila Smart App Control memblokir hasil build, tambahkan `-FromMemory` pada `RunSmokeTest.ps1`.

CI (`.github/workflows/ci.yml`) menjalankan restore, build, dan tes di Windows untuk push dan pull request. Uji beban tersedia lewat **Run workflow** dengan opsi `run_load_test`.

## Membuat installer

```powershell
powershell -ExecutionPolicy Bypass -File publish.ps1
pwsh -NoProfile -File build-installer.ps1
```

Hasil: `installer\output\HeePOS-Setup-1.5.4.exe`. Folder `publish\` hanya bahan installer, bukan versi portable. Detail di [installer/README.md](../installer/README.md).

Restore senyap:

```powershell
.\HeePOS-Setup-1.5.4.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART `
  /RESTOREFILE="D:\Backup\pos-20261106-120000.db"
```

## Paket pembaruan

Updater hanya menerima `update.json` dengan `update.json.sig` valid dan SHA256.

```json
{
  "version": "1.5.4",
  "file": "HeePOS-Setup-1.5.4.exe",
  "sha256": "hash-sha256-file-installer",
  "notes": "Ringkasan perubahan."
}
```

```powershell
pwsh -File tools/SignUpdate.ps1 -Installer <path-installer.exe> -Version <versi>
```

Jangan mengubah manifest setelah ditandatangani.

## Code signing

`tools/SignArtifact.ps1` menandatangani aplikasi, mesin restore, dan installer. Isi `HEEPOS_SIGN_PFX` + `HEEPOS_SIGN_PFX_PASSWORD`, atau `HEEPOS_SIGN_CERT_SHA1`. Opsional: `HEEPOS_SIGNTOOL`, `HEEPOS_SIGN_STORE`, `HEEPOS_SIGN_MACHINE`, `HEEPOS_SIGN_TIMESTAMP`, `HEEPOS_SIGN_VERIFY`. Tanpa sertifikat, signing dilewati dengan peringatan.

## Bantuan reset PIN (khusus pembuat aplikasi)

```powershell
pwsh -File tools/SupportTool.ps1 -Command issue -KeyDir tools/SupportKey -Request "<kode permintaan>"
```

**Kunci privat di `tools/SupportKey/` dan `tools/UpdateKey/` tidak boleh di-commit atau dibagikan.** Aplikasi hanya membawa kunci publik.

## Catatan desain

- Satu instance per folder data (named mutex).
- Otorisasi pemilik divalidasi di repository, bukan hanya disembunyikan di UI.
- Total transaksi dihitung ulang di lapisan data.
- Backup memakai AES-256-GCM dan divalidasi sebelum diterbitkan.
- Migrasi skema otomatis dengan backup pra-migrasi; skema yang lebih baru dari aplikasi ditolak.

## Dokumen rilis dan fitur

- [RELEASE-1.5.4.md](RELEASE-1.5.4.md), [RELEASE-1.5.3.md](RELEASE-1.5.3.md), [RELEASE-1.5.2.md](RELEASE-1.5.2.md), [RELEASE-1.5.1.md](RELEASE-1.5.1.md), [RELEASE-1.5.0.md](RELEASE-1.5.0.md), [RELEASE-1.4.0.md](RELEASE-1.4.0.md), [RELEASE-1.2.8.md](RELEASE-1.2.8.md), [CHANGELOG](../CHANGELOG.md)
- [Fitur perdagangan](TRADING-FEATURES.md), [akun, label, harga](RETAIL-FEATURES.md), [fitur bisnis](BUSINESS-FEATURES.md), [operasional](OPERATIONS-FEATURES.md)

## Status

Belum dikerjakan: sertifikat code signing produksi, versi LAN/multi-outlet/cloud, payment gateway otomatis.

Belum diuji pada perangkat nyata: printer thermal dan A4 fisik, scanner dan timbangan fisik, laci kas, QRIS lintas bank, restore lintas mesin, Smart App Control aktif, dan pemutusan listrik fisik.

Sebelum dipakai produksi: uji instalasi di PC toko, uji printer dan scanner, uji QRIS nominal kecil, uji backup/restore, dan uji impor dengan data nyata.
