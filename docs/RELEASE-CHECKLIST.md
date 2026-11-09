# Checklist kandidat HeePOS 1.2.2 / skema 5

Status: kandidat uji. Pengujian VM, perangkat dan produksi belum dinyatakan lulus.
Gunakan VM/akun Windows khusus dengan data sintetis atau salinan. Catat OS/build,
versi asal, nama paket, SHA256, langkah aktual, hasil dan lokasi log setiap kasus.

## Pemeriksaan lokal

```powershell
dotnet restore HeePOS.slnx --locked-mode
dotnet build HeePOS.slnx -c Release --no-restore -warnaserror
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -FromMemory -Configuration Release -NoBuild
powershell -NoProfile -File build-installer.ps1
pwsh -NoProfile -File tools/VerifyRelease.ps1 -ReportPath installer/output/verification-1.2.2.json
$buildInfo = Get-Content installer/output/build-info.json -Raw | ConvertFrom-Json
pwsh -NoProfile -File tests/PowerLossTest.ps1 -PublishDir $buildInfo.publishDir
```

Build normal memakai folder baru `installer/build-stage/<id>/app` dan `restore-engine`,
sehingga file dari publish lama tidak ikut paket. Folder `publish` tetap tersedia
untuk publish manual dan opsi `-SkipPublish`; opsi tersebut menolak versi yang berbeda.
`build-info.json` mencatat folder yang benar-benar digunakan untuk paket terakhir.
Verifier membaca metadata tanpa menjalankan aplikasi: versi app/helper, skema,
resource embedded, runtime x64 self-contained, SHA256 dan signature manifest.

Lolos verifier bukan bukti installer berhasil dipasang atau printer bekerja.
Simulasi proses mati mendadak memakai transaksi SQL sederhana, bukan seluruh alur POS
atau pemutusan listrik fisik. CI remote masih tertahan anggaran GitHub Actions.

## Matriks VM bersih

Semua kasus di bawah BELUM DIJALANKAN. Simpan snapshot VM sebelum setiap kelompok.

| Kasus | Langkah | Hasil yang harus dibuktikan |
|---|---|---|
| Install baru | Pasang 1.2.2 sebagai pengguna biasa tanpa .NET runtime | Tanpa admin; aplikasi membuka DB baru skema 5; versi tampil 1.2.2 |
| Upgrade skema 4 | Buat transaksi, poin, stok dan shift pada 1.2.1; tutup lalu pasang 1.2.2 | Backup pra-migrasi tersedia; saldo/qty/transaksi tetap; skema menjadi 5 |
| Shift ganda | Siapkan salinan DB skema 4 dengan dua shift Open | Migrasi ditolak; tidak menutup shift atau mengubah saldo otomatis |
| Restore valid | Restore backup v2/v3/v4/v5 lewat installer dan aplikasi | Migrasi pada salinan; sumber tidak berubah; cadangan DB lama tersedia |
| Restore invalid | File bukan SQLite, tabel hilang, FK rusak atau skema lebih baru | Restore/installer berhenti; data aktif dan sumber backup tetap utuh |
| File terkunci | Pegang koneksi/app lain saat restore | Restore ditolak, lalu berhasil dicoba ulang setelah akses dilepas |
| Disk/drive | Virtual disk penuh, folder tanpa izin, USB terputus | Gagal jelas, tanpa klaim sukses palsu; backup valid terakhir tetap ada |
| Silent install | Jalankan opsi silent dengan log | Exit code/log sesuai; aplikasi tidak otomatis dijalankan |
| Silent restore | Gunakan backup valid lalu invalid pada salinan VM | Valid berhasil; invalid menghentikan setup tanpa kehilangan DB lama |
| Update lengkap | Dari 1.2.1, sediakan 1.2.2 + update.json + update.json.sig | PIN, signature dan hash diperiksa; proses lama selesai sebelum setup |
| Update rusak | Ubah manifest/signature/installer pada salinan distribusi | Ditolak sebelum pemasangan |
| Uninstall | Hapus aplikasi berisi data uji | Binary/shortcut dibersihkan; data dan backup tetap ada |
| Rollback versi | Buka salinan skema 5 dengan binary skema 4 | Binary lama menolak; rollback menggunakan backup pra-migrasi |
| Proses/VM mati | Hentikan sebelum/sesudah commit dan saat penggantian DB | Uncommitted hilang, committed tetap; DB/cadangan dapat dipulihkan; integrity_check ok |

Contoh berikut hanya dijalankan DI VM PENGUJIAN:

```powershell
.\HeePOS-Setup-1.2.2.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="C:\QA\install.log"
.\HeePOS-Setup-1.2.2.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /RESTOREFILE="C:\QA\backup-valid.db" /LOG="C:\QA\restore.log"
```

## Perangkat dan operasional

- [ ] Printer 58/80 mm dan A4/PDF: logo, Unicode, nama panjang, salinan dan nominal struk.
- [ ] Scanner USB: Enter cepat, scan berulang, pilihan hasil, stok habis dan barcode tidak ditemukan.
- [ ] PIN/TOTP: lock/replay, batal setup, lanjut setelah restart, kedaluwarsa token dan ganti akun Windows.
- [ ] QRIS: nominal kecil pada dua bank/e-wallet, verifikasi settlement dan refund nontunai manual.
- [ ] Authenticode app/installer/helper serta Smart App Control/SmartScreen.
- [ ] Trial satu hari: rekonsiliasi penjualan/retur/void, kas, batch dan poin; restore backup pada salinan.
- [ ] Screenshot dan petunjuk operator diperbarui.
- [ ] Batas anggaran Actions diselesaikan dan CI dijalankan ulang sampai berhasil.

Untuk setiap kasus isi tanggal/penguji, OS/VM, versi asal, checksum paket, data uji,
expected/actual, PASS/FAIL/BLOCKED, log/screenshot dan tiket perbaikan. Jangan masukkan
kunci privat signing ke paket, log atau screenshot.
