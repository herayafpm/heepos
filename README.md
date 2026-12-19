# HeePOS

Aplikasi kasir (POS) **offline** untuk minimarket kecil di Windows. Berjalan di satu komputer tanpa internet. Versi **1.3.0**.

![Halaman kasir HeePOS](docs/images/kasir-keranjang.png)

**📖 [Panduan pengguna lengkap dengan gambar](docs/panduan/README.md)**

## Fitur

| Bidang | Kemampuan |
| --- | --- |
| [Kasir](docs/panduan/03-kasir.md) | Scan barcode, diskon, pajak, tunai/QRIS/transfer/kasbon, bayar terpisah, simpan keranjang, struk 58/80 mm |
| [Produk](docs/panduan/04-produk.md) | Kategori, multi-satuan, harga grosir/promo, label barcode, impor Excel, barcode timbangan |
| [Stok dan opname](docs/panduan/05-stok-opname.md) | Stok per batch dan kedaluwarsa, koreksi, kerugian, hitung fisik |
| [Pembelian](docs/panduan/06-pembelian.md) | Pemasok, purchase order, penerimaan bertahap, utang dan retur, saran belanja |
| [Member](docs/panduan/07-member-kasbon.md) | Poin belanja dan kasbon pelanggan |
| [Kas](docs/panduan/08-kas.md) | Shift, kas masuk/keluar, selisih, laci kas otomatis |
| [Riwayat](docs/panduan/09-riwayat-retur.md) | Cetak ulang, retur, pembatalan |
| [Laporan](docs/panduan/10-laporan.md) | Penjualan, laba, biaya operasional, Excel dan PDF |
| [Keamanan](docs/panduan/02-akun-keamanan.md) | Akun pemilik/kasir, PIN + authenticator, riwayat aktivitas |
| [Data](docs/panduan/12-backup-pembaruan.md) | Database terenkripsi, backup otomatis, pemulihan, pembaruan offline |

## Cuplikan

| Beranda | Laporan |
| --- | --- |
| ![Beranda](docs/images/beranda.png) | ![Laporan](docs/images/laporan.png) |
| **Produk** | **Pembelian** |
| ![Produk](docs/images/produk.png) | ![Purchase order](docs/images/pembelian-po.png) |

## Mulai cepat

**Persyaratan:** Windows 10/11 64-bit, printer yang terpasang di Windows, scanner barcode USB (mode keyboard).

1. Jalankan `HeePOS-Setup-1.3.0.exe`.
2. Buat akun Pemilik.
3. Ikuti [langkah menyiapkan toko](docs/panduan/01-instalasi.md#menyiapkan-toko).

> **Penting:** ekspor dan simpan `backup.key`. Tanpa kunci ini, data tidak bisa dibuka. Lihat [panduan backup](docs/panduan/12-backup-pembaruan.md).

> Installer belum ditandatangani secara digital, sehingga dapat diblokir bila Smart App Control aktif.

## Untuk pengembang

C# + .NET 10 (SDK 10.0.403) + WPF + SQLite (SQLCipher 4).

```powershell
dotnet run --project src/HeePOS/HeePOS.csproj
```

Build, tes, installer, dan pembaruan: [docs/PENGEMBANGAN.md](docs/PENGEMBANGAN.md). Riwayat perubahan: [CHANGELOG.md](CHANGELOG.md).
