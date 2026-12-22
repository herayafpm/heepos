# Rilis HeePOS 1.7.0 / skema 18

Tanggal rilis: 22 Desember 2026.

Status: rilis 1.7.0 diterbitkan dari branch `main` (merge commit `9f61e4b`, PR #26); tag `v1.7.0` dan GitHub Release diterbitkan. Installer **unsigned** (Authenticode `NotSigned`), manifest `update.json`/`update.json.sig` bertanda tangan kunci RSA-PSS 3072-bit 1.6.1.

## Paket

- Installer `HeePOS-Setup-1.7.0.exe`, dibangun dari merge commit `9f61e4b` dengan Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.610.930 byte. SHA256: `0d006395c1939aa63f1ad78108d92acc7d7fbdd04342b5e7e7757a53025d6ec0` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.7.0.0. `ProductVersion`: `1.7.0`.
- `update.json` dan `update.json.sig`: manifest bertanda tangan RSA-PSS/SHA256 untuk `HeePOS-Setup-1.7.0.exe`.
- `tools/VerifyRelease.ps1` (tanpa mode unsigned): **22 pemeriksaan lulus**; laporan di `installer/output/verification-1.7.0.json` (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).

## Perubahan

- **Sinkronisasi LAN local-first**: menu **Sinkronisasi** dengan mode Mandiri, Host LAN, dan Terminal LAN. Host membuka TCP port (bawaan 47777) dengan bingkai JSON AES-256-GCM dan kode pasangan + token perangkat. Terminal tetap dapat berjualan offline, menyimpan penjualan di outbox, lalu mengirim otomatis dan menarik katalog produk/satuan/member/voucher/gift card/lokasi setiap 3 detik.
- **Fondasi sinkronisasi**: `sync_uuid`, device ID, change log, tombstone, outbox/inbox idempoten, dan paket sinkronisasi `.heeposync` terenkripsi.
- **Promo & Member**: voucher kode (nominal/persen, minimal belanja, batas diskon, kuota, khusus member), gift card prabayar (top up, penyesuaian, refund void/retur), tier member otomatis (diskon dan pengali poin).
- **Lokasi Stok**: transfer stok atomik antar lokasi/gudang, pemetaan produk ke pemasok, harga beli terakhir otomatis dari penerimaan PO, perbandingan harga.
- **Kedaluwarsa**: peringatan batch 60 hari, aturan markdown H-, harga promo sementara per batch, diterapkan manual dan otomatis saat startup.
- **Kas**: hitung uang fisik per pecahan, tutup kas buta, serah terima shift, laporan selisih per operator.
- **Struk digital**: PDF lokal + tombol WhatsApp (`wa.me`) dan email (`mailto`).
- **Data & Ekspor**: backup multi-tujuan dengan verifikasi SHA-256, impor Excel member/pemasok/satuan produk, ekspor 5 CSV akuntansi.
- **Dokumentasi**: panduan baru [Fitur lokal lanjutan dan sinkronisasi LAN](panduan/15-fitur-lokal-lan.md).

## Verifikasi

- Build Release `-warnaserror`: 0 warning, 0 error.
- 344 tes xUnit lulus, termasuk 13 tes baru untuk voucher/gift card/tier, transfer stok, pemasok, markdown, kas buta/handover, struk digital, Excel/CSV, paket sync, backup multi-tujuan, LAN host pairing/push/idempoten, dan outbox terminal.
- 661 pemeriksaan smoke lulus.
- 144 pemeriksaan matriks restore skema 2–18 lulus.
- `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1`, dan `tests/VersioningSelfTest.ps1` lulus.
- Build installer 1.7.0 final: 22 pemeriksaan verifikasi rilis lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).
- CI PR #26 `verify` dan `package` lulus.

## Belum diuji

- Uji lapangan multi-PC LAN nyata dengan firewall Windows, dua terminal bersamaan, host mati/hidup, dan perubahan katalog saat terminal offline.
- Perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
- E2E sumber pembaruan GitHub terhadap rilis publik nyata selama repositori masih private.

## Batasan

- Sinkronisasi 1.7.0 mencakup penjualan terminal → host dan katalog master host → terminal. Shift kas, laporan kas, transfer stok, dan pembelian belum disinkronkan antar perangkat.
- Belum memakai TLS bersertifikat; keamanan LAN bersandar pada kode pasangan dan AES-GCM di jaringan toko tepercaya.
- Stok host dapat menjadi negatif bila terminal menjual melebihi stok host saat offline; lakukan opname/rekonsiliasi.
- Struk WhatsApp/email berupa tautan deep-link + PDF lokal; PDF dilampirkan manual.
