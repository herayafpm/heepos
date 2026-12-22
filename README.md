# HeePOS

**Aplikasi kasir (POS) offline untuk minimarket kecil di Windows.** Transaksi, stok, pembelian, kasbon, dan laporan berjalan di satu komputer, tanpa internet dan tanpa biaya server.

[![Build and smoke tests](https://github.com/herayafpm/heepos/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/herayafpm/heepos/actions/workflows/ci.yml)
![Versi 1.6.3](https://img.shields.io/badge/versi-1.6.3-7c3aed)
![Windows 10 dan 11](https://img.shields.io/badge/Windows-10%20%7C%2011%20(64--bit)-0078d4)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)

**[Unduh installer](https://github.com/herayafpm/heepos/releases)** · **[Panduan pengguna](docs/panduan/README.md)** · **[Riwayat perubahan](CHANGELOG.md)**

![Halaman kasir HeePOS](docs/images/kasir-keranjang.png)

## Kenapa HeePOS

- **Tetap jualan tanpa internet.** Semua data ada di komputer toko.
- **Data terlindungi.** Database terenkripsi (SQLCipher, AES-256), backup otomatis terenkripsi, dan pemulihan saat pindah komputer.
- **Kasir dan pemilik terpisah.** Akun dengan hak akses berbeda, PIN + authenticator opsional, serta riwayat aktivitas.
- **Siap untuk perangkat toko.** Scanner barcode USB, printer struk 58/80 mm, laci kas, dan label barcode timbangan.

## Fitur

| Bidang | Kemampuan |
| --- | --- |
| [Kasir](docs/panduan/03-kasir.md) | Scan barcode, diskon, pajak, tunai/QRIS/transfer/kasbon, bayar terpisah, simpan keranjang |
| [Produk](docs/panduan/04-produk.md) | Kategori, multi-satuan, harga grosir/promo, label barcode, impor Excel, barcode timbangan |
| [Stok dan opname](docs/panduan/05-stok-opname.md) | Stok per batch dan kedaluwarsa, koreksi, kerugian, hitung fisik |
| [Pembelian](docs/panduan/06-pembelian.md) | Pemasok, purchase order, penerimaan bertahap, utang dan retur, saran belanja |
| [Member](docs/panduan/07-member-kasbon.md) | Poin belanja, kasbon pelanggan, pengingat lewat WhatsApp (dikirim manual) |
| [Kas](docs/panduan/08-kas.md) | Shift, kas masuk/keluar, selisih, laci kas otomatis |
| [Riwayat](docs/panduan/09-riwayat-retur.md) | Cetak ulang, retur, pembatalan |
| [Laporan](docs/panduan/10-laporan.md) | Penjualan, laba per produk, stok lambat, piutang, biaya; ekspor Excel dan PDF |

QRIS ditampilkan dari kode toko Anda; pembayaran dicek sendiri oleh kasir (belum ada payment gateway).

## Cuplikan

| Beranda pemilik | Laporan |
| --- | --- |
| ![Beranda](docs/images/beranda.png) | ![Laporan](docs/images/laporan.png) |
| **Produk** | **Purchase order** |
| ![Produk](docs/images/produk.png) | ![Purchase order](docs/images/pembelian-po.png) |

Semua gambar memakai data contoh (toko fiktif).

## Mulai cepat

**Persyaratan:** Windows 10/11 64-bit dan printer yang sudah terpasang di Windows. Scanner barcode USB (mode keyboard) disarankan.

1. Unduh `HeePOS-Setup-1.6.3.exe` dari [halaman rilis](https://github.com/herayafpm/heepos/releases), lalu jalankan. Tidak perlu hak administrator.
2. Buat akun **Pemilik**.
3. Ikuti [langkah menyiapkan toko](docs/panduan/01-instalasi.md#menyiapkan-toko).

> [!IMPORTANT]
> Ekspor `backup.key` dan simpan di luar komputer. Tanpa kunci ini, database dan backup tidak bisa dibuka. Lihat [panduan backup](docs/panduan/12-backup-pembaruan.md).

> [!NOTE]
> Installer belum ditandatangani secara digital. Bila muncul "Windows melindungi PC Anda", ikuti [panduan SmartScreen](docs/panduan/14-peringatan-smartscreen.md). Smart App Control yang aktif dapat memblokirnya sepenuhnya.

> [!IMPORTANT]
> **Upgrade dari HeePOS 1.6.0:** pasang installer versi baru (`HeePOS-Setup-1.6.3.exe` atau lebih baru) secara **manual sekali** karena 1.6.0 memakai kunci pembaruan lama. Cocokkan SHA256 installer dengan `SHA256SUMS.txt` di halaman rilis. Setelah versi baru terpasang, pembaruan otomatis berikutnya dapat diverifikasi dengan `update.json`/`update.json.sig` bertanda tangan.

## Status

Rilis 1.6.3 (22 Desember 2026) memakai skema database 17. Validasi lokal, uji beban, CI, uji installer/upgrade/restore di Windows Sandbox, dan uji sumber update GitHub Releases lulus. Installer tetap **unsigned**; manifest pembaruan `update.json`/`update.json.sig` bertanda tangan kunci 1.6.1. Sumber update dapat langsung dari **GitHub Releases** (bawaan instalasi baru) atau folder lokal/USB/network. Pengguna 1.6.0 harus memasang versi baru secara manual sekali; setelah itu pembaruan otomatis dapat diverifikasi. Peringatan SmartScreen/Smart App Control dijelaskan di panduan. Uji perangkat fisik (printer, scanner, timbangan, laci kas, QRIS nyata) belum dilakukan. Sebelum dipakai berjualan, uji di PC toko: instalasi, cetak struk, scan barcode, QRIS nominal kecil, serta backup dan pemulihan.

## Untuk pengembang

C# · .NET 10 (SDK 10.0.403) · WPF (MVVM) · SQLite + SQLCipher 4 · xUnit · Inno Setup 6

```powershell
dotnet restore HeePOS.slnx --locked-mode
dotnet run --project src/HeePOS/HeePOS.csproj
pwsh tests/RunUnitTests.ps1 -Configuration Release
```

Struktur, tes lengkap, installer, paket pembaruan, dan code signing: [docs/PENGEMBANGAN.md](docs/PENGEMBANGAN.md).
