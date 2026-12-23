# Rilis HeePOS 1.9.0 / skema 20

Tanggal rilis: 23 Desember 2026.

Status: rilis 1.9.0 diterbitkan dari branch `main` (merge commit `95dd539`, PR #28); tag `v1.9.0` dan GitHub Release diterbitkan. Installer **unsigned** (Authenticode `NotSigned`), manifest `update.json`/`update.json.sig` bertanda tangan kunci RSA-PSS 3072-bit 1.6.1.

## Paket

- Installer `HeePOS-Setup-1.9.0.exe`, dibangun dari merge commit `95dd539` dengan Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.642.546 byte. SHA256: `03e05ff3e8df2010598c7926ef499c9ba1b3b4f26936d489e69c2c8a05e13229` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.9.0.0. `ProductVersion`: `1.9.0`.
- `update.json` dan `update.json.sig`: manifest bertanda tangan RSA-PSS/SHA256 untuk `HeePOS-Setup-1.9.0.exe`.
- `tools/VerifyRelease.ps1` (tanpa mode unsigned): **22 pemeriksaan lulus**; laporan di `installer/output/verification-1.9.0.json` (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).

## Perubahan

- **Sinkronisasi master & pembelian terminal → host**: member (profil & batas kasbon, LWW), voucher (metadata/kuota; pemakaian voucher dihitung host dari penjualan), gift card (saldo/status, kartu baru dari penjualan offline dibuat otomatis di host), dan purchase order (pemasok, item, status, penerimaan barang menambah stok/biaya rata-rata host secara idempoten). Pembayaran kasbon pada penjualan sinkron mencatat utang member di host.
- **TLS opsional**: sertifikat self-signed `CN=HeePOS LAN` di certificate store `CurrentUser\My`; TLS LAN (`sync.tls`) dengan pin fingerprint host di terminal, serta HTTPS dasbor web (`dashboard.tls`). Fingerprint dan URL dasbor tampil di halaman Sinkronisasi.
- **Multi-outlet**: tabel outlet, outlet aktif, atribusi penjualan/shift kas/biaya/PO per outlet, sinkronisasi daftar outlet ke terminal, dan laporan konsolidasi per outlet.
- **Jurnal umum**: ekspor `jurnal_umum.csv` yang seimbang (debit = kredit) untuk penjualan, retur, biaya operasional, faktur pemasok, dan pembayaran pemasok.
- Skema database 20 dengan migrasi otomatis dan backup pra-migrasi.

## Verifikasi

- Build Release `-warnaserror`: 0 warning, 0 error.
- 356 tes xUnit lulus (4 tes baru: atribusi/laporan outlet + jurnal seimbang, penerapan member/voucher/gift card/PO di host secara idempoten, TLS LAN dan HTTPS dasbor).
- 670 pemeriksaan smoke lulus.
- 158 pemeriksaan matriks restore skema 2–20 lulus.
- `tools/CheckVersionConsistency.ps1` dan `tools/CheckPowerShellScripts.ps1` lulus.
- Build installer 1.9.0 final: 22 pemeriksaan verifikasi rilis lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).
- Catatan CI: budget GitHub Actions repositori masih habis sehingga job PR #28 tidak dapat berjalan; merge dilakukan setelah verifikasi lokal lengkap di atas.

## Batasan

- Faktur/pembayaran utang pemasok dari terminal belum disinkronkan; sinkronisasi pembelian mencakup PO dan penerimaan barang.
- Konflik master memakai last-write-wins berbasis `updated_at`; jam host/terminal perlu relatif sinkron.
- Multi-outlet berbagi satu database lokal (atribusi + laporan per outlet), bukan database fisik terpisah per toko.
- TLS memakai sertifikat self-signed (bukan CA publik); browser/ponsel akan menampilkan peringatan sertifikat sampai dipercaya.
- Uji lapangan multi-PC/TLS/dasbor dari ponsel fisik dan perangkat toko nyata belum dilakukan.
