# Kandidat HeePOS 1.5.0 / skema 15

Tanggal: 20 Desember 2026.

Kandidat uji, bukan rilis produksi. Skema database naik dari **13** ke **15**; migrasi berjalan
otomatis saat aplikasi pertama dibuka, didahului cadangan otomatis.

## Paket

- Installer `HeePOS-Setup-1.5.0.exe`, dibangun dengan `build-installer.ps1`. Authenticode: `NotSigned`.
- SHA256: lihat `SHA256SUMS.txt`.
- Versi aplikasi, helper restore, dan installer: 1.5.0.0.

Checklist validasi: [RELEASE-CHECKLIST-1.5.0.md](RELEASE-CHECKLIST-1.5.0.md).

## Perubahan utama

Daftar lengkap ada di [CHANGELOG](../CHANGELOG.md).

- Peran Admin; Pemilik hanya satu akun.
- Tombol produk cepat, pembulatan tunai, jasa tanpa stok, layar pelanggan, cek harga.
- Shortcut bisa diatur, Terima Barang dengan scan, laporan penjualan tambahan.
- Halaman masuk satu layar penuh dan menu samping yang dirapikan.
- Installer: mode pembaruan dan pilihan mulai dengan data bersih.

## Pembaruan dari 1.4.0

Jalankan installer 1.5.0 di atas 1.4.0. Bila sebelumnya ada beberapa akun Pemilik, yang aktif paling
awal tetap Pemilik dan sisanya menjadi Admin. Setelah dimigrasi, data tidak bisa dibuka lagi dengan
1.4.0; untuk kembali, pulihkan cadangan sebelum migrasi.
