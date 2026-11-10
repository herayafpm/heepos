# Hasil lokal kandidat HeePOS 1.2.3

Tanggal: 10 November 2026. Status: **kandidat uji, belum siap produksi**.

## Identitas dan perubahan

- Versi aplikasi/helper/installer: **1.2.3**; skema database tetap **5**.
- Basis source: commit `16382863677df935c68477992cd71222dd2fd9b7` ditambah perubahan versi/dokumentasi lokal. Perubahan lokal belum di-commit; product version memuat hash basis, bukan snapshot commit baru.
- Memuat audit kategori/config atomik dan interval backup 15–1440 menit dari source terbaru.
- Installer: `installer/output/HeePOS-Setup-1.2.3.exe`.
- Ukuran: 75934874 byte.
- SHA256: `78d98e7395be2a51b33c52a3007dc8620487c7603bcf096586becee72f5f1cab`.
- Manifest: `installer/output/update.json` dan `update.json.sig`, RSA-PSS/SHA256.
- Laporan mesin: `installer/output/verification-1.2.3.json`.
- Bahan build aktual: `installer/output/build-info.json`; folder staging baru untuk aplikasi dan helper.

## Hasil pemeriksaan

| Pemeriksaan | Hasil |
|---|---|
| Locked restore | PASS |
| Build Release, warning sebagai error | PASS, 0 warning/error |
| Smoke test STA FromMemory | PASS, 421 pemeriksaan |
| Uji beban 10.000 produk / 50.000 transaksi | PASS, termasuk backup dan validasi restore |
| Installer self-contained Windows x64 | Dibangun dengan Inno Setup |
| Verifier versi/skema/runtime/resource/signature/checksum | PASS, 20 pemeriksaan |
| Proses mati mendadak pada publish final | PASS, 6 pemeriksaan |
| Authenticode installer | NotSigned |
| CI remote | BLOCKED: Actions budget, job belum mulai |

Uji beban pada mesin ini: impor baru 4,169 detik, impor ulang 1,446 detik,
snapshot laporan tahunan 1,082 detik, backup 737 ms, validasi backup 627 ms.
Tes memakai data sementara, bukan database toko aktif. Simulasi proses mati memakai
transaksi SQL sederhana; hasil ini tidak membuktikan ketahanan listrik fisik atau
seluruh jalur POS.

Build melalui Windows PowerShell 5 terhenti saat membaca metadata assembly karena
Application Control. Build melalui PowerShell 7 berhasil tanpa mengubah kebijakan
Windows. Jalankan `pwsh -NoProfile -File build-installer.ps1` pada host ini.

## Pekerjaan produksi yang masih terbuka

- [ ] Install/upgrade/restore/silent restore/uninstall di PC atau VM Windows bersih tanpa runtime tambahan.
- [ ] Update end-to-end dari 1.2.1 dan 1.2.2 ke 1.2.3.
- [ ] Disk penuh/drive terputus/file terkunci dan pemutusan VM/listrik saat commit/penggantian DB.
- [ ] Printer/scanner/QRIS nyata, PIN manual, screenshot operator dan trial satu hari.
- [ ] Authenticode aplikasi/helper/installer dan Smart App Control/SmartScreen.
- [ ] Selesaikan batas anggaran Actions, lalu jalankan CI untuk source kandidat terbaru.

CI terbaru diperiksa lewat GitHub pada 10 November 2026:
[run 42645865431](https://github.com/herayafpm/heepos/actions/runs/42645865431),
commit basis terbaru. Annotation: “The job was not started because an Actions budget
is preventing further use.” Tidak ada langkah job yang dijalankan.

Tidak ada VM pengujian/perangkat toko yang tersedia dalam sesi ini. Installer tidak
dipasang ke lingkungan toko aktif. Sertifikat Authenticode tidak disediakan dan
status paket masih NotSigned; signature manifest terpisah dari code signing Windows.

Gunakan [checklist 1.2.3](RELEASE-CHECKLIST-1.2.3.md) untuk mencatat hasil aktual.
Log build, uji beban dan simulasi berada di `installer/output/qa-1.2.3/`.

## Pengujian restore lanjutan — 10 November 2026

Source `0ff382c` ditambah pengujian lokal: matriks mesin restore bersama lulus
**43 pemeriksaan**, termasuk fixture sintetis skema 2–5, isi transaksi/stok/member/
poin/kas/pengaturan, cadangan sebelum restore, input invalid, lock/retry dan kegagalan
report setelah commit. Hasil ada di `installer/output/restore-matrix-20261110-01/restore-results.json`.
Verifikasi ulang paket tetap lulus 20 pemeriksaan; installer dan checksumnya tidak diubah.
Smoke utama 421 pemeriksaan dan enam simulasi proses mati mendadak pada publish final
juga dijalankan ulang dan lulus. Matriks restore ditambahkan ke workflow CI; eksekusi
remote perubahan ini belum dilakukan.

Peluncuran executable helper paket ditolak Application Control Windows pada host.
Tidak tersedia VM/Windows Sandbox untuk pengujian installer penuh; kebijakan keamanan
tidak diubah. Runner dan petunjuk pengujian VM tersedia di [INSTALLER-QA.md](INSTALLER-QA.md).
Kasus VM/perangkat/produksi di atas tetap terbuka.
Kit uji siap disalin ke VM di `installer/output/installer-qa-kit-20261110`.
