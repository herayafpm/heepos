## Ringkasan

<!-- Apa yang diubah dan mengapa. Tautkan issue terkait bila ada. -->

## Jenis perubahan

- [ ] Perbaikan bug
- [ ] Fitur baru
- [ ] Refactor/pemeliharaan
- [ ] Dokumentasi
- [ ] Skrip/CI/instalasi
- [ ] Perubahan skema database (migrasi baru + uji restore)

## Cara menguji

<!-- Langkah verifikasi manual atau otomatis yang sudah dijalankan. -->

## Checklist

- [ ] `dotnet restore HeePOS.slnx --locked-mode` dan `dotnet build HeePOS.slnx -c Release --no-restore -warnaserror` lulus tanpa warning
- [ ] Tes ditambahkan/diperbarui dan lulus (`tests/RunUnitTests.ps1`, smoke test bila relevan)
- [ ] Tidak ada kunci privat, database/backup, data pelanggan, atau QRIS asli
- [ ] Dokumentasi dan `CHANGELOG.md` diperbarui bila berdampak ke pengguna
- [ ] Tangkapan layar UI (bila ada) memakai data dummy
