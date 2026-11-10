# Kandidat HeePOS 1.2.5 / skema 7

10 November 2026. Kandidat uji; belum dinyatakan siap produksi.

Memuat aturan/ledger poin member, rekening transfer historis, laporan operasional dan laporan kas X/Z. Header judul/jam dan toolbar laporan dirapikan. Workspace pada jendela kecil dapat digulir horizontal/vertikal dengan area minimum 960×560; teks tidak diperkecil. Ini memakai scroll untuk layout lebar, bukan menyusun ulang semua halaman menjadi satu kolom. Grid tetap memiliki batas tinggi untuk menjaga scrolling daftar.

## Paket

- installer/output/HeePOS-Setup-1.2.5.exe, self-contained Windows x64, sekitar 72,5 MiB.
- AppInfo, aplikasi, helper dan installer memakai versi 1.2.5; aplikasi/helper skema 7.
- installer/output/update.json dan update.json.sig: signature manifest terverifikasi dengan public key embedded.
- SHA256SUMS.txt dan installer/output/verification-1.2.5.json.
- Input build: installer/output/build-info.json. Dibangun dari HEAD f7f2544 ditambah perubahan lokal; product version bukan identitas commit final perubahan lokal.
- Paket 1.2.4 sebelumnya dipertahankan. Authenticode masih NotSigned.

## Verifikasi lokal

- Locked restore dan build Release dengan warning sebagai error: 0 warning/error.
- Smoke STA FromMemory: 487 pemeriksaan lulus.
- Restore sintetis skema 2–7: 67 pemeriksaan, 0 gagal; hasil qa-restore-1.2.5/restore-results.json.
- Verifier paket: 20 pemeriksaan lulus.
- Simulasi proses mati pada publish paket: 6 pemeriksaan lulus; bukan pengujian putus listrik fisik.
- Render WPF kasir/laporan pada 760×420, 1024×768, 1366×768: 6 pemeriksaan batas dan jangkauan scroll lulus. Hasil qa-small-screen/. Preview menggunakan binding sintetis tanpa transaksi lengkap; tidak menggantikan uji interaksi operator.

Jalankan ulang preview: `pwsh -NoProfile -STA -Command '& ./tests/RunSmokeTest.ps1 -FromMemory -Configuration Release -NoBuild -TestArguments @("--layout", "C:\QA\small-screen")'`.

## Validasi yang masih terbuka

Gunakan checklist 1.2.4 untuk QA perangkat/install dasar, disesuaikan dengan versi 1.2.5/skema 7, ditambah fitur di SINGLE-STORE-FEATURES.md dan X/Z. Uji VM bersih, upgrade/restore penuh melalui installer, printer/scanner/QRIS nyata, gangguan media, trial operator dan CI remote belum dilakukan pada sesi ini. Authenticode belum tersedia.

Migrasi membuat backup pra-migrasi; binary skema 6 tidak dapat membuka database skema 7. Rollback membutuhkan backup pra-migrasi. Jangan gunakan data toko aktif untuk QA.
