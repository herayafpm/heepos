# Hasil lokal kandidat HeePOS 1.2.2

Tanggal: 09 November 2026. Status: **kandidat uji, belum siap produksi**.

## Identitas paket

- Source aplikasi/helper: `4d6ad957df10d9539df30ca464b5b0c41d34b68b`.
- Versi aplikasi/helper/installer: **1.2.2**; skema database **5**.
- Installer: `installer/output/HeePOS-Setup-1.2.2.exe`.
- Ukuran: **75,937,360 byte** (sekitar 72.4 MiB).
- SHA256: `7358aa7f9175f4d09c4a8223f509a2caf7a7abc2fbbf777b6dac9cd943604e04`.
- Manifest update: `installer/output/update.json` dan `update.json.sig`.
- Report terstruktur: `installer/output/verification-1.2.2.json`.
- `SHA256SUMS.txt` di repo menunjuk paket final ini.

Aplikasi dan helper memakai product version yang sama:
`1.2.2+4d6ad957df10d9539df30ca464b5b0c41d34b68b`. Build memakai staging baru, bukan menggabungkan
file sisa publish sebelumnya. `build-info.json` mencatat lokasi bahan build aktual.
Output besar dan folder staging diabaikan Git; kunci privat tidak ikut paket atau commit.

## Pemeriksaan yang selesai

| Pemeriksaan | Hasil | Batas cakupan |
|---|---|---|
| Locked restore dan build Release | PASS, 0 warning/error | SDK dipatok 10.0.403; graph Windows x64 terkunci |
| Smoke test source kandidat | PASS, 375 pemeriksaan | Runner PowerShell STA FromMemory, data sementara |
| Build installer final | PASS | Inno Setup menghasilkan installer self-contained dan helper |
| Verifier paket | PASS, 20 pemeriksaan | Versi, skema, resource, runtime, signature dan checksum |
| Guard publish lama | PASS, publish 1.2.1 ditolak untuk source 1.2.2 | Tidak memasang aplikasi |
| Guard helper lama | PASS, helper berbeda versi ditolak | Pemeriksaan metadata |
| Manifest berubah | PASS, signature asli tidak lagi diterima | Salinan manifest pada folder sementara |
| Proses mati mendadak | PASS, 6 pemeriksaan pada publish final | Transaksi SQL sederhana; bukan listrik fisik atau seluruh alur POS |

Signature manifest **RSA-PSS/SHA256** diverifikasi memakai public key yang tertanam
pada DLL aplikasi hasil publish. Hash installer cocok dengan manifest dan checksum repo.
Installer belum memiliki Authenticode: status **NotSigned**. Signature
manifest tidak menggantikan code signing Windows.

Tidak ada instalasi/uninstall aplikasi atau pengujian pada data toko aktif yang dilakukan.
Pemeriksaan metadata tidak menjalankan kode aplikasi. Build dan tes tidak mengubah
konfigurasi keamanan Windows secara permanen.

## Yang masih terbuka

- CI remote belum terverifikasi karena batas anggaran Actions; run terakhir yang
  diperiksa gagal sebelum job mulai. Jalankan ulang setelah batas akun diselesaikan.
- Install/upgrade/restore/silent restore/uninstall pada VM bersih, disk penuh/terputus,
  file terkunci dan update 1.2.1 ke 1.2.2 secara end-to-end.
- Printer/scanner/QRIS nyata, PIN manual, trial toko dan screenshot.
- Authenticode dan verifikasi Smart App Control/SmartScreen.
- Pemutusan VM/listrik saat commit serta penggantian database.

Gunakan [checklist rilis](RELEASE-CHECKLIST.md) untuk mencatat PASS/FAIL/BLOCKED setiap
kasus. Database yang sudah menjadi skema 5 tidak dapat dibuka oleh binary skema 4;
rollback versi menggunakan backup pra-migrasi, bukan menurunkan skema di tempat.
