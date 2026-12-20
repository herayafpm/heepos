# Kandidat HeePOS 1.4.0 / skema 13

Tanggal: 20 Desember 2026.

Kandidat uji, bukan rilis produksi. Perubahan tampilan dan alur saja; skema database tetap **13**
(tidak ada migrasi).

## Paket

- Installer `HeePOS-Setup-1.4.0.exe`, dibangun dengan `publish.ps1` lalu `build-installer.ps1`.
  Authenticode: `NotSigned`.
- SHA256: lihat `SHA256SUMS.txt` di halaman rilis GitHub `v1.4.0`.
- Versi aplikasi, helper restore, dan installer: 1.4.0.0.

Checklist validasi: [RELEASE-CHECKLIST-1.4.0.md](RELEASE-CHECKLIST-1.4.0.md).

## Perubahan utama

- Detail Riwayat, Stok, Pembelian (PO), dan Member dibuka di jendela terpisah.
- Pembayaran Kasir dibuka di popup (`F9`).
- Teks panjang turun baris; menu samping tidak lagi terpotong.
- Kotak pesan dan popup tampil di tengah aplikasi.
- Gambar panduan pengguna diperbarui.

## Verifikasi

- Build solusi Release `-warnaserror`: 0 warning, 0 error.
- 259 tes xUnit lulus di Windows (20 Desember 2026).
- 602 pemeriksaan smoke lulus di Windows.
- `tests/InstallerTest.ps1` di Windows Sandbox: 0 gagal, termasuk upgrade dari 1.3.0 dengan data uji.

## Belum diuji

- Perangkat fisik (printer struk, laci kas, USB, timbangan).
- Tampilan wizard installer dan upgrade dari 1.3.0 dengan data toko asli.
- Code signing produksi, `update.json.sig`, dan uji pembaruan end-to-end.

## Pembaruan dari 1.3.0

Jalankan installer 1.4.0 di atas 1.3.0. Tidak ada migrasi database.
