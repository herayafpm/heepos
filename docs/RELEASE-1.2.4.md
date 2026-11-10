# Hasil lokal kandidat HeePOS 1.2.4

Tanggal: 10 November 2026. Status: **kandidat uji, belum siap produksi**.

## Identitas paket

- Aplikasi/helper/installer **1.2.4**, skema database **6**.
- Basis commit `0e1b07a28c0390f8de849e88c987f670586977ec` ditambah perubahan lokal sesi ini. Perubahan belum di-commit; product version memuat hash basis, bukan identitas snapshot perubahan lokal.
- Installer: `installer/output/HeePOS-Setup-1.2.4.exe`, **75.940.353 byte** (sekitar 72,4 MiB).
- SHA256: `b4afebcfa46cb9152d19d131411c204bf3365930af8d75fe6b0fd4770f4bbab5`.
- Manifest/signature: `installer/output/update.json` dan `update.json.sig` (RSA-PSS/SHA256).
- Laporan paket: `installer/output/verification-1.2.4.json`; staging aktual tercatat pada `installer/output/build-info.json`.
- Paket 1.2.3 sebelumnya tidak ditimpa. Authenticode installer masih **NotSigned**.

## Perubahan

- Penerimaan PO parsial dan kedaluwarsa opsional masuk installer baru.
- Cetak PO A4/PDF melalui printer Windows dengan pemasok/status/barang/harga/total/qty diterima/sisa. Dokumen panjang mengalir ke beberapa halaman.
- Riwayat harga beli rata-rata dan jual, 100 catatan per halaman. Trigger resmi merekam perubahan atomik dari editor, impor, stok masuk dan PO; nilai yang sama tidak menggandakan catatan.
- Migrasi produk lama membuat catatan Saldo awal migrasi tanpa mengarang histori sebelum migrasi. Validator restore membandingkan definisi trigger sesuai skema dan menolak tambahan atau modifikasi.
- Draf opname tersimpan tanpa perubahan stok; dapat dilanjutkan setelah aplikasi dibuka kembali. Input kosong dilewati; nol dan hasil tanpa selisih tetap dicatat. Revisi draf lama dan stok yang berubah sejak hitung ditolak saat penyelesaian.
- Hitung Ulang memuat stok terkini dan mengosongkan seluruh hasil hitung di dialog. Penyelesaian menyimpan stok, batch, pergerakan, status dan audit atomik. Filter/halaman sesi dan cetak draf/hasil tersedia.

## Verifikasi lokal

| Pemeriksaan | Hasil |
|---|---|
| Locked restore | PASS |
| Build Release dengan warning sebagai error | PASS, 0 warning/error |
| Smoke STA FromMemory | PASS, **463 pemeriksaan** |
| Matriks mesin restore bersama, fixture sintetis skema 2–6 | PASS, **55 pemeriksaan** |
| Uji beban 10.000 produk / 50.000 transaksi | PASS |
| Installer Windows x64 self-contained | Dibangun dari staging baru |
| Verifier versi/skema/runtime/resource/signature/checksum | PASS, **20 pemeriksaan** |
| Simulasi proses mati pada publish final | PASS, **6 pemeriksaan** |
| Render WPF opname/riwayat harga/PO A4 | Diperiksa secara visual |
| Authenticode installer | NotSigned |
| CI remote untuk perubahan lokal ini | Belum dijalankan; perubahan belum di-push |

Uji beban: impor baru 3,046 detik, impor ulang 705 ms, laporan ringkasan 365 hari
46 ms, backup 591 ms, validasi backup 366 ms. Pengujian memakai data sementara
sintetis dan tidak mengubah database toko aktif.

Matriks restore memeriksa data transaksi/stok/member/kas/settings, cadangan sebelum
restore, integritas, audit, lock/retry, penolakan input invalid serta saldo awal
migrasi. Untuk skema 6, riwayat harga, draf dan hasil hitung dibandingkan dengan
sumber setelah pemulihan. Fixture historis dibuat secara sintetis, bukan dari binary lama.

Log dan pratinjau ada di `installer/output/qa-1.2.4/`:
`smoke.log`, `restore.log`, `perf.log`, `power-loss.log`, `build-installer.log`,
`opname-draft.png`, `price-history.png`, dan `purchase-order.png`.
Hasil matriks terstruktur berada di
`restore-7821dee731044564bd5638cd999c15ea/restore-results.json` beserta fixture.

## Validasi eksternal yang masih terbuka

Gunakan [checklist 1.2.4](RELEASE-CHECKLIST-1.2.4.md). Install/upgrade/update/restore/
uninstall penuh pada Windows bersih, perangkat toko, PIN/QRIS nyata, drive terputus/
disk penuh, pemutusan listrik fisik/VM, Authenticode dan trial satu hari belum
dinyatakan lulus. Render WPF bukan pengujian interaksi operator atau printer fisik.
Simulasi proses mati memakai transaksi SQL sederhana, bukan seluruh alur aplikasi.

Catatan CI kandidat sebelumnya menyebut anggaran GitHub Actions menghalangi job;
status anggaran tidak diperiksa ulang pada sesi ini. Setelah source final dikirim,
CI perlu dijalankan sampai berhasil. Instalasi tidak dilakukan pada akun/data toko aktif.

Database skema 6 tidak dapat dibuka binary skema 5. Migrasi membuat backup dahulu;
rollback memerlukan backup pra-migrasi. Signature manifest tidak menggantikan
code signing Windows untuk aplikasi/helper/installer.
