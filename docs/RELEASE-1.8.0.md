# Rilis HeePOS 1.8.0 / skema 19

Tanggal rilis: 22 Desember 2026.

Status: rilis 1.8.0 diterbitkan dari branch `main` (merge commit `674b48e`, PR #27); tag `v1.8.0` dan GitHub Release diterbitkan. Installer **unsigned** (Authenticode `NotSigned`), manifest `update.json`/`update.json.sig` bertanda tangan kunci RSA-PSS 3072-bit 1.6.1.

## Paket

- Installer `HeePOS-Setup-1.8.0.exe`, dibangun dari merge commit `674b48e` dengan Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.632.324 byte. SHA256: `d4f157422af5ff7a86f61e8d5ab485134fab2cb00e05ff8895c34141191df40e` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.8.0.0. `ProductVersion`: `1.8.0`.
- `update.json` dan `update.json.sig`: manifest bertanda tangan RSA-PSS/SHA256 untuk `HeePOS-Setup-1.8.0.exe`.
- `tools/VerifyRelease.ps1` (tanpa mode unsigned): **22 pemeriksaan lulus**; laporan di `installer/output/verification-1.8.0.json` (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).

## Perubahan

- **Sinkronisasi lanjutan**: shift kas terminal → host (buka/tutup/serah terima, mutasi kas, hitung pecahan), penjualan terminal tertaut ke shift asal, shift terbuka unik per perangkat sehingga shift lokal host tidak terblokir. Perubahan master produk terminal → host (last-write-wins, stok host otoritatif) dan transfer stok terminal → host; antrean outbox dan penerapan idempoten.
- **Paket sync delta** berdasarkan `updated_at` (7 hari) dan indikator status sinkronisasi di sidebar.
- **Promo bundle / buy X get Y** otomatis di Promo & Member, checkout Kasir, dan validasi repository.
- **Dasbor web pemilik LAN** read-only (HTML/JSON, port bawaan 47778, kode pasangan) untuk ringkasan penjualan hari ini, stok menipis, kedaluwarsa, shift terbuka, dan transaksi terbaru.
- **Lokasi outlet/gudang** dan laporan nilai stok serta rekonsiliasi selisih per lokasi.
- **Impor katalog Excel multi-sheet** (Produk + Satuan sekaligus) dan **ekspor riwayat penjualan Excel** (Penjualan, Item, Pembayaran).
- Skema database 19 dengan migrasi otomatis dan backup pra-migrasi.

## Verifikasi

- Build Release `-warnaserror`: 0 warning, 0 error.
- 352 tes xUnit lulus (8 tes baru untuk bundle, outbox shift/produk/transfer, penerapan host idempoten, shift lokal vs remote, dasbor web, paket delta, katalog + riwayat penjualan Excel, laporan nilai lokasi).
- 667 pemeriksaan smoke lulus.
- 151 pemeriksaan matriks restore skema 2–19 lulus.
- `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1`, dan `tests/VersioningSelfTest.ps1` lulus.
- Build installer 1.8.0 final: 22 pemeriksaan verifikasi rilis lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).
- Catatan CI: job GitHub Actions untuk PR #27 tidak dapat berjalan karena budget Actions repositori habis (job gagal sebelum mulai); merge dilakukan setelah verifikasi lokal lengkap di atas.

## Belum diuji / batasan

- Uji lapangan multi-PC LAN nyata dengan firewall, dua terminal bersamaan, dan dasbor web dari ponsel fisik belum dilakukan.
- Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum diuji.
- Sinkronisasi 1.8.0 belum mencakup pembelian/PO dan perubahan member/voucher/gift card dari terminal; belum ada TLS bersertifikat untuk LAN/dasbor web; multi-outlet masih sebatas lokasi stok dan laporan per lokasi.
- E2E sumber pembaruan GitHub terhadap rilis publik nyata menunggu repositori dijadikan publik.
