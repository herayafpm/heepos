# Uji Restore Mandiri — HeePOS 1.2.8

Tanggal: 12 November 2026

## Lingkungan

- `PosRestoreTool.exe` 1.2.8.0, publish **self-contained win-x64**.
- Backup dibuat oleh `BackupService` 1.2.8: kontainer **AES-256-GCM**
  (`HEEPOS-BACKUP-1`), bukan SQLCipher mentah.
- Data sumber dan target berada di folder terpisah; setiap target memiliki
  `HEEPOS_DATA` sendiri.

## Skenario dan hasil

| Skenario | Exit | Hasil |
|---|---:|---|
| `validate` dengan `backup.key` benar | 0 | Backup valid |
| `validate` dengan kunci salah (32 byte acak) | 1 | Authentication tag tidak cocok |
| `validate` tanpa kunci | 1 | “Kunci backup tidak ditemukan” |
| `restore` ke folder target kosong | 0 | `pos.db` + `backup.key` dibuat |
| `restore` ke target yang sudah punya kunci berbeda | 0 | Kunci lokal target **tidak berubah** |
| Validasi database target dengan kunci lokal | 0 | Backup valid |
| Validasi database target dengan kunci sumber | 1 | `file is not a database` |
| `restore` dengan kunci salah | 1 | Gagal sebelum `pos.db` dibuat |
| `restore` tanpa kunci | 1 | Gagal sebelum `pos.db` dibuat |

Kesimpulan:

- Tool mandiri dapat membaca backup terenkripsi dan menolak kunci salah/hilang
  tanpa meninggalkan database target.
- Restore ke instalasi yang sudah memiliki `backup.key` melakukan **rekey** ke kunci
  lokal target; kunci sumber tidak dapat membuka database hasil restore.
- Restore ke folder kosong memakai kunci backup sebagai kunci lokal (perilaku yang
  diharapkan untuk komputer baru).

## Restore di atas database yang sudah ada

- Restore kedua ke folder target yang sudah berisi `pos.db` berhasil (exit 0).
- `backup.key` lokal target tidak berubah.
- Database lama disimpan di `sebelum-restore-<timestamp>-<id>\pos.db`
  (380.928 byte pada uji ini) sebelum penggantian atomik.

## Integrasi installer

Installer 1.2.8 dijalankan non-elevated pada host:

```text
HeePOS-Setup-1.2.8.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
  /RESTOREFILE=<backup> /RESTOREKEY=<source-key>
```

| Skenario | Exit | Hasil |
|---|---:|---|
| Backup + kunci benar | 0 | `pos.db` terenkripsi, `backup.key` 32 byte, `restore-info.txt` dibuat |
| Backup + kunci salah | 1 | Tidak ada folder aplikasi maupun folder data yang dibuat |

Log installer mencatat `The computed authentication tag did not match` dan berhenti
sebelum tahap instalasi. Ini memvalidasi halaman/parameter **Backup Key** secara
fungsional, meskipun wizard GUI belum diuji klik-through.

## Belum tercakup

- Restore dari paket installer di **VM Windows bersih** (host sudah diuji).
- Halaman Backup Key wizard klik-through dan skenario kunci hilang di mesin fisik.
