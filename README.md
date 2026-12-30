# HeePOS

**Aplikasi kasir (POS) lokal untuk minimarket kecil di Windows.** Transaksi, stok, pembelian, kasbon, dan laporan berjalan tanpa internet dan tanpa biaya server. Satu komputer dapat langsung dipakai, dan beberapa PC kasir bisa disinkronkan lewat jaringan lokal (LAN) dengan mode host + terminal yang tetap bisa berjualan saat offline.

[![Build and smoke tests](https://github.com/herayafpm/heepos/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/herayafpm/heepos/actions/workflows/ci.yml)
[![OpenSSF Scorecard](https://api.securityscorecards.dev/projects/github.com/herayafpm/heepos/badge)](https://securityscorecards.dev/viewer/?uri=github.com/herayafpm/heepos)
![Versi 1.21.0](https://img.shields.io/badge/versi-1.21.0-7c3aed)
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
| [Kasir](docs/panduan/03-kasir.md) | Scan barcode, diskon, pajak, tunai/QRIS/transfer/kasbon/gift card, voucher, tier member, bayar terpisah, simpan keranjang, struk digital WhatsApp/email |
| [Produk](docs/panduan/04-produk.md) | Kategori, multi-satuan, harga grosir/promo, label barcode, impor Excel, barcode timbangan |
| [Promo & Member](docs/panduan/15-fitur-lokal-lan.md) | Voucher kode, gift card prabayar, tier member otomatis, promo bundle / buy X get Y |
| [Stok dan opname](docs/panduan/05-stok-opname.md) | Stok per batch dan kedaluwarsa, koreksi, kerugian, hitung fisik |
| [Lokasi Stok](docs/panduan/15-fitur-lokal-lan.md) | Transfer stok antar outlet/gudang, pemetaan pemasok, perbandingan harga beli, laporan nilai & selisih lokasi |
| [Kedaluwarsa](docs/panduan/15-fitur-lokal-lan.md) | Peringatan batch dan markdown otomatis berbasis aturan H- |
| [Pembelian](docs/panduan/06-pembelian.md) | Pemasok, purchase order, penerimaan bertahap, utang dan retur, saran belanja |
| [Member](docs/panduan/07-member-kasbon.md) | Poin belanja, kasbon pelanggan, pengingat lewat WhatsApp (dikirim manual) |
| [Kas](docs/panduan/08-kas.md) | Shift, kas masuk/keluar, hitung pecahan, tutup kas buta, serah terima shift, selisih per operator |
| [Riwayat](docs/panduan/09-riwayat-retur.md) | Cetak ulang, retur, pembatalan |
| [Laporan](docs/panduan/10-laporan.md) | Penjualan, laba per produk, stok lambat, piutang, biaya; ekspor Excel dan PDF; ekspor laporan penjualan Excel + PDF terjadwal/otomatis dengan retensi arsip |
| [Sinkronisasi](docs/panduan/15-fitur-lokal-lan.md) | Host LAN + terminal local-first, sinkron penjualan/shift kas/produk/member/voucher/gift card/transfer stok/PO/faktur & pembayaran pemasok, TLS opsional, dasbor web pemilik, log konflik |
| [Data & Ekspor](docs/panduan/15-fitur-lokal-lan.md) | Backup multi-tujuan + salin otomatis, paket sync penuh/delta, impor katalog Excel, riwayat penjualan Excel, CSV akuntansi, jurnal umum, jurnal import berkode akun |
| [Outlet](docs/panduan/15-fitur-lokal-lan.md) | Host multi-outlet dengan database terpisah per outlet, laporan konsolidasi read-only lintas database outlet |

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

1. Unduh `HeePOS-Setup-1.21.0.exe` dari [halaman rilis](https://github.com/herayafpm/heepos/releases), lalu jalankan. Tidak perlu hak administrator.
2. Buat akun **Pemilik**.
3. Ikuti [langkah menyiapkan toko](docs/panduan/01-instalasi.md#menyiapkan-toko).

> [!IMPORTANT]
> Ekspor `backup.key` dan simpan di luar komputer. Tanpa kunci ini, database dan backup tidak bisa dibuka. Lihat [panduan backup](docs/panduan/12-backup-pembaruan.md).

> [!NOTE]
> Installer belum ditandatangani secara digital. Bila muncul "Windows melindungi PC Anda", ikuti [panduan SmartScreen](docs/panduan/14-peringatan-smartscreen.md). Smart App Control yang aktif dapat memblokirnya sepenuhnya.

> [!IMPORTANT]
> **Upgrade dari HeePOS 1.6.0:** pasang installer versi baru (`HeePOS-Setup-1.21.0.exe` atau lebih baru) secara **manual sekali** karena 1.6.0 memakai kunci pembaruan lama. Cocokkan SHA256 installer dengan `SHA256SUMS.txt` di halaman rilis. Setelah versi baru terpasang, pembaruan otomatis berikutnya dapat diverifikasi dengan `update.json`/`update.json.sig` bertanda tangan.

## Status

Rilis 1.7.0 dan 1.8.0 sudah diterbitkan; rilis 1.8.0 memakai skema database 19. Versi **1.14.0** (28 Desember 2026, skema database 22) menambahkan ekspor laporan penjualan terjadwal ke Excel + PDF ringkasan dengan retensi otomatis, QA update dalam aplikasi dari GitHub Releases, dan QA installer otomatis di runner CI sekali pakai. Versi **1.13.0** (28 Desember 2026, skema database 22) menambahkan penguatan CI, hardening LAN (kode pasangan 12 karakter, rate limit/backoff, replay dedupe, rotasi sertifikat), laporan konsolidasi lintas database outlet, dan salin otomatis backup ke tujuan tambahan. Versi **1.12.0** (skema database 22) menandai pembukaan kode sumber HeePOS di bawah lisensi MIT, dengan panduan kontribusi dan keamanan, pembersihan dokumentasi internal, serta pembaruan dependensi. Versi **1.11.1** (skema database 22, tanpa perubahan skema) menyempurnakan antarmuka: sidebar ringkas dengan grup dropdown, mode Kasir layar penuh tanpa sidebar, dan layar pelanggan (monitor 2) yang dirombak. Versi **1.11.0** menambahkan host multi-outlet dengan database SQLCipher terpisah per outlet (satu host melayani banyak toko), sinkronisasi retur/refund pemasok dari terminal, dan antrean resolusi konflik manual (terapkan data terminal atau pertahankan host). Versi 1.10.0 menambahkan sinkronisasi faktur/pembayaran pemasok, log konflik, dan jurnal import berkode akun; 1.9.0 mencakup sinkronisasi master/PO, TLS/HTTPS opsional, multi-outlet dengan laporan per outlet, dan jurnal umum CSV. Lihat [panduan fitur lokal & LAN](docs/panduan/15-fitur-lokal-lan.md). Installer tetap **unsigned**; manifest pembaruan `update.json`/`update.json.sig` bertanda tangan kunci rotasi baru (1.18.0). Sumber update dapat langsung dari **GitHub Releases** (bawaan instalasi baru) atau folder lokal/USB/network. Uji perangkat fisik (printer, scanner, timbangan, laci kas, QRIS nyata) dan uji lapangan multi-PC dengan firewall tetap perlu dilakukan sebelum operasional penuh. Aplikasi tidak memakai payment gateway atau server internet; pembayaran QRIS tetap statis/manual.

## Untuk pengembang

C# · .NET 10 (SDK 10.0.403) · WPF (MVVM) · SQLite + SQLCipher 4 · xUnit · Inno Setup 6

```powershell
dotnet restore HeePOS.slnx --locked-mode
dotnet run --project src/HeePOS/HeePOS.csproj
pwsh tests/RunUnitTests.ps1 -Configuration Release
pwsh -NoProfile -File tests/PowerLossTest.ps1
pwsh -NoProfile -File tests/CoverageCheckSelfTest.ps1
pwsh -NoProfile -File tools/Release.ps1 -Version <versi-berikutnya> -DryRun
```

Struktur, tes lengkap, installer, paket pembaruan, dan code signing: [docs/PENGEMBANGAN.md](docs/PENGEMBANGAN.md).

Panduan lain: [code signing](docs/CODE-SIGNING.md) | [checklist rilis](docs/CHECKLIST-RILIS.md) | [daftar periksa uji lapangan](docs/UJI-LAPANGAN.md) | [templat log uji lapangan](docs/TEMPLATE-LOG-UJI-LAPANGAN.md) | [provenance & SBOM](docs/PROVENANCE.md) | [migrasi & rollback](docs/MIGRASI-ROLLBACK.md) | [panduan pengguna](docs/panduan/README.md).

## Keterbatasan saat ini dan peluang kolaborasi

Proyek ini dikembangkan terbuka dan saat ini masih memiliki keterbatasan berikut:

- **Installer belum ditandatangani secara digital (Authenticode).** Sertifikat code signing produksi (OV/EV atau Azure Trusted Signing) belum tersedia, sehingga Windows SmartScreen dapat menampilkan peringatan dan Smart App Control dapat memblokir installer. Manifest pembaruan tetap ditandatangani RSA-PSS dan diverifikasi aplikasi.
- **Uji perangkat fisik dan lapangan belum dijalankan.** Pengujian otomatis sudah mencakup Windows Sandbox dan data sintetis, tetapi printer termal/A4, scanner barcode, timbangan, laci kas, QRIS nyata, jaringan multi-PC dengan firewall, SmartScreen di PC bersih, dan simulasi listrik mati fisik perlu diuji di perangkat nyata.
- Batasan desain lain (tanpa rahasia outlet frame LAN memakai kunci pasangan bersama, `backup.key` ekspor mentah atau terenkripsi kata sandi, dan layanan GitHub lanjutan) dijelaskan di [SECURITY.md](SECURITY.md).

**Ajakan berkontribusi:** jika Anda memiliki sertifikat/akses code signing, perangkat toko nyata, laboratorium pengujian Windows bersih, atau ingin mengembangkan HeePOS bersama, silakan buka issue melalui [templat kolaborasi](https://github.com/herayafpm/heepos/issues/new/choose) atau hubungi pemelihara [@herayafpm](https://github.com/herayafpm). Kami terbuka untuk diskusi pengembangan bersama, pengujian lapangan bersama, atau dukungan sertifikat penandatanganan.

## Kontribusi dan keamanan

Kontribusi terbuka untuk siapa saja. Baca [CONTRIBUTING.md](CONTRIBUTING.md) untuk prasyarat, pedoman kode, dan daftar pemeriksaan sebelum membuat pull request. Laporkan kerentanan keamanan secara privat sesuai [SECURITY.md](SECURITY.md), bukan melalui issue publik. Partisipasi dalam proyek ini tunduk pada [Code of Conduct](CODE_OF_CONDUCT.md).

## English summary

HeePOS is an offline-first point-of-sale desktop application for small minimarkets on Windows, built with C#/.NET 10 (WPF) and SQLCipher-encrypted SQLite. It supports single-PC use and host/terminal synchronization over a trusted local network. Primary documentation is in Indonesian; see [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md) for build, contribution, and security reporting guidelines.

## Lisensi

HeePOS dilisensikan di bawah [MIT License](LICENSE). Salinan lisensi disertakan dalam paket aplikasi.
