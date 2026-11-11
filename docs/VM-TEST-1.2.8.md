# Uji VM Windows 10 — HeePOS 1.2.8

Tanggal: 11–12 November 2026

## Lingkungan

| Komponen | Nilai |
|---|---|
| Host | Windows 11 Pro 26200, AMD Ryzen 5 4600G, 16 GB RAM |
| Virtualisasi | QEMU 11.1.0, WHPX, firmware UEFI OVMF |
| Guest | Windows 10 Pro 22H2, build 19045, x64, instalasi bersih |
| Paket | `HeePOS-Setup-1.2.7.exe` → `HeePOS-Setup-1.2.8.exe` |
| Hash 1.2.8 | `c2fc5c95687a0f7740dd6dafe27fd48dd617404cdb9058c977b2f52ec61a8483` |

Catatan: image/ISO/disk VM dihapus setelah pengujian; tidak ada data toko yang dipakai.

## Skenario

1. Instal 1.2.7 secara silent pada Windows bersih.
2. Jalankan 1.2.7 sampai database dibuat, lalu hentikan aplikasi.
3. Instal 1.2.8 di atas instalasi 1.2.7.
4. Jalankan 1.2.8; biarkan migrasi database selesai.
5. Periksa database, kunci, snapshot pra-migrasi, dan log aplikasi.
6. Jalankan uninstaller silent dan periksa folder aplikasi.

## Hasil

| Pemeriksaan | Hasil |
|---|---|
| Windows 10 Pro x64 terdeteksi | PASS |
| Installer 1.2.7 exit 0 | PASS |
| Versi terpasang 1.2.7.0 | PASS |
| Aplikasi 1.2.7 berjalan | PASS |
| Database sebelum upgrade plaintext (`SQLite format 3`) | PASS |
| Installer 1.2.8 exit 0 | PASS |
| Versi terpasang 1.2.8.0 | PASS |
| Aplikasi 1.2.8 berjalan | PASS |
| Database utama terenkripsi (header bukan SQLite) | PASS |
| `backup.key` 32 byte | PASS |
| Snapshot `pos-sebelum-enkripsi-*.db` ada dan berformat `HEEPOS-BACKUP-1` | PASS |
| Migrasi skema 11 → 12 | PASS |
| Uninstaller selesai; folder aplikasi kosong (0 file) | PASS |

Log aplikasi pada guest:

```text
18.23.57 [INFO] [app] Mulai HeePOS 1.2.7 (11 November 2026)
18.24.02 [INFO] [db] Migrasi skema 0 -> 11 selesai dalam 2108 ms.
18.26.16 [INFO] [app] Mulai HeePOS 1.2.8 (11 November 2026)
18.26.17 [INFO] [db] Mengenkripsi database plaintext dengan SQLCipher...
18.26.55 [INFO] [db] Database utama berhasil dienkripsi.
18.26.56 [INFO] [db] Backup pra-migrasi skema 11 dibuat dalam 570 ms.
18.26.56 [INFO] [db] Migrasi skema 11 -> 12 selesai dalam 202 ms.
18.26.59 [INFO] [auth] Belum ada akun operator; meminta pembuatan pemilik pertama.
```

## Temuan

- **Harness uji, bukan aplikasi:** pemeriksaan ukuran `backup.key` gagal karena
  `Get-Item` PowerShell 5.1 tidak menemukan file tersembunyi tanpa `-Force`.
  File kunci tetap ada (32 byte) dan dipakai database; verifikasi manual lolos.
- **Uninstaller meminta UAC** dengan publisher “Unknown” pada VM. Ini bukan defek
  `PrivilegesRequired=lowest`: Inno Setup menyimpan status elevasi proses yang
  menjalankan installer. Di VM, installer dijalankan oleh `FirstLogonCommands` dengan
  token administrator, sehingga uninstaller meminta elevasi.
- **Verifikasi non-elevated di host:** installer 1.2.8 dijalankan dari PowerShell
  pengguna biasa, lalu `unins000.exe /VERYSILENT`; keduanya exit 0, folder aplikasi dan
  shortcut terhapus, tanpa prompt UAC. Code signing produksi tetap diperlukan untuk
  menghilangkan publisher “Unknown”.
- OOBE Windows 10 meminta pemilihan region/keyboard secara manual dalam pengujian ini;
  akun `qa` dan autologon tetap terbentuk. Ini bukan defek aplikasi.
- Belum diuji di VM ini: restore lintas mesin, Backup Key wizard klik-through,
  printer/scanner fisik, QRIS, dan volume >100.000 transaksi.
