# Rilis HeePOS 1.11.0 / skema 22

Tanggal rilis: 23 Desember 2026.

Status: rilis 1.11.0 diterbitkan dari branch `main` (merge commit `447b8bd`, PR #30); tag `v1.11.0` dan GitHub Release diterbitkan. Installer **unsigned** (Authenticode `NotSigned`), manifest `update.json`/`update.json.sig` bertanda tangan kunci RSA-PSS 3072-bit 1.6.1. Rilis ini sekaligus memuat perubahan 1.10.0 yang sebelumnya sudah di-merge tetapi belum dirilis.

## Paket

- Installer `HeePOS-Setup-1.11.0.exe`, dibangun dari merge commit `447b8bd` dengan Inno Setup 6.7.4 dan PowerShell 7.7.1. Authenticode: `NotSigned`.
- Ukuran: 76.670.015 byte. SHA256: `47871b0593eb5193a53a638fc7573c7fade93f4fbfaf69b68bf2b1e9fbfb6d88` (lihat `SHA256SUMS.txt`).
- Versi aplikasi, helper restore, dan installer: 1.11.0.0. `ProductVersion`: `1.11.0`.
- `update.json` dan `update.json.sig`: manifest bertanda tangan RSA-PSS/SHA256 untuk `HeePOS-Setup-1.11.0.exe`.
- `tools/VerifyRelease.ps1` (tanpa mode unsigned): **22 pemeriksaan lulus**; laporan di `installer/output/verification-1.11.0.json` (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).

## Perubahan

- **Host multi-outlet satu PC**: outlet tambahan memiliki database SQLCipher terpisah di `outlets/<KODE>/pos.db` (`outlets.db_path`) dan salinan master awal. Host merutekan permintaan terminal berdasarkan `OutletCode` ke database outlet masing-masing, termasuk pairing/token per outlet; dasbor web mendukung `?outlet=<KODE>`; terminal dapat mengisi kode outlet host di halaman Sinkronisasi.
- **Sinkronisasi pemasok lengkap dari terminal**: faktur pemasok, pembayaran, retur barang, dan refund pemasok diterapkan idempoten di host (saldo utang/refund terbarui; laci kas host tidak diubah).
- **Antrean resolusi konflik manual**: konflik master menyimpan payload kiriman terminal; halaman Sinkronisasi dapat **Terapkan Data Terminal** (paksa) atau **Pertahankan Data Host**, lalu menandai konflik selesai.
- **Dari 1.10.0**: ekspor jurnal format import akuntansi berkode akun (`jurnal_import_akuntansi.csv`) dan log konflik `sync_conflicts`.
- Skema database 22 dengan migrasi otomatis dan backup pra-migrasi.

## Verifikasi

- Build Release `-warnaserror`: 0 warning, 0 error.
- 358 tes xUnit lulus, termasuk pengujian host multi-outlet (database terpisah + routing penjualan), sinkronisasi retur/refund pemasok, dan resolusi konflik paksa.
- 672 pemeriksaan smoke lulus.
- 172 pemeriksaan matriks restore skema 2–22 lulus.
- `tools/CheckVersionConsistency.ps1` dan `tools/CheckPowerShellScripts.ps1` lulus.
- Build installer 1.11.0 final: 22 pemeriksaan verifikasi rilis lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`).
- Catatan CI: budget GitHub Actions repositori masih habis sehingga CI tidak dijalankan; merge dan rilis dilakukan setelah verifikasi lokal lengkap di atas.

## Batasan

- Laporan konsolidasi otomatis lintas database outlet belum tersedia; laporan per outlet diakses pada database masing-masing atau dasbor `?outlet=<KODE>`.
- Retur pemasok dari terminal disinkronkan sebagai nilai finansial (tanpa rincian item batch di host).
- Konflik master terdeteksi dengan last-write-wins berbasis `updated_at`; jam host/terminal perlu relatif sinkron.
- Multi-outlet database outlet baru disalin master saat dibuat; perubahan master setelahnya tidak otomatis tersebar ke database outlet lain.
- Uji lapangan multi-PC/multi-outlet/TLS/dasbor ponsel dan perangkat toko nyata belum dilakukan.
