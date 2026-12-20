# Kandidat HeePOS 1.5.2 / skema 16

Tanggal: 20 Desember 2026.

Kandidat uji, bukan rilis produksi. Skema database naik ke **16** (tambah tabel `cart_draft`); data lama tidak diubah.

## Paket

- Installer `HeePOS-Setup-1.5.2.exe`, dibangun dengan `build-installer.ps1`. Authenticode: `NotSigned`.
- SHA256: lihat `SHA256SUMS.txt`.
- Versi aplikasi, helper restore, dan installer: 1.5.2.0.

Checklist validasi: [RELEASE-CHECKLIST-1.5.2.md](RELEASE-CHECKLIST-1.5.2.md).

## Perubahan utama

- Perbaikan pemisah ribuan pada semua kolom nominal saat diketik (`1000000` menjadi `1.000.000`).
- Keranjang kasir tersimpan otomatis dan pulih setelah komputer mati mendadak; tombol **Kosongkan Semua** dengan konfirmasi.
- Pilihan produk bisa diketik di Label Harga, Grosir & Promo, dan Purchase Order. Daftar lengkap ada di [CHANGELOG](../CHANGELOG.md).

## Pembaruan dari 1.5.1

Jalankan installer 1.5.2 di atas 1.5.1; database dimigrasikan otomatis ke skema 16. Backup dari 1.5.2 tidak bisa dipulihkan di 1.5.1.
