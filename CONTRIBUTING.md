# Panduan kontribusi

Terima kasih atas minat Anda untuk berkontribusi pada HeePOS! Proyek ini adalah aplikasi kasir (POS) lokal untuk Windows yang berjalan tanpa server pusat, dengan database SQLCipher terenkripsi dan sinkronisasi LAN opsional.

Kontribusi dalam bentuk laporan bug, usulan fitur, perbaikan kode, dokumentasi, atau pengujian sangat diterima. Dokumentasi dan diskusi dapat menggunakan bahasa Indonesia atau Inggris; teks antarmuka aplikasi menggunakan bahasa Indonesia.

Harap patuhi [Code of Conduct](CODE_OF_CONDUCT.md). Untuk kerentanan keamanan, jangan buka issue publik — ikuti [SECURITY.md](SECURITY.md).

## Peluang kolaborasi saat ini

Kami secara khusus mengundang kontribusi untuk:

- **Sertifikat code signing produksi** (OV/EV atau Azure Trusted Signing) atau dukungan proses penandatanganan installer agar peringatan SmartScreen dapat dihilangkan.
- **Uji perangkat fisik dan lapangan:** printer struk 58/80 mm dan A4, scanner barcode, timbangan, laci kas, QRIS nyata, jaringan multi-PC dengan firewall, SmartScreen/Smart App Control di PC bersih, serta pengujian listrik mati fisik. Sertakan model perangkat, versi Windows, dan log bukti tanpa data pelanggan.
- **Pengembangan bersama** untuk isolasi secret per outlet, sinkronisasi gift card yang lebih aman saat offline, dan peningkatan keandalan backup/restore.

Untuk mengajukan kolaborasi, buka issue dengan templat **Kolaborasi / uji perangkat** atau hubungi [@herayafpm](https://github.com/herayafpm). Kontribusi kode tetap mengikuti alur pull request di bawah.

## Prasyarat

- Windows 10/11 64-bit (aplikasi memakai WPF).
- .NET SDK **10.0.403** (dipatok di `global.json` dengan `rollForward: disable`). SDK lain tidak akan dipakai.
- PowerShell 7 (`pwsh`) untuk menjalankan skrip verifikasi/rilis seperti di CI. Sebagian skrip juga dapat berjalan di Windows PowerShell 5.1, tetapi CI memakai `pwsh`.
- [Inno Setup](https://jrsoftware.org/isinfo.php) 6.7.4 hanya diperlukan bila membuat installer (CI memasang versi ini dengan verifikasi SHA256).
- Git.

Dokumentasi pengembang lebih lengkap ada di [docs/PENGEMBANGAN.md](docs/PENGEMBANGAN.md), dan panduan pengguna di [docs/panduan/README.md](docs/panduan/README.md).

## Menyiapkan lingkungan

```powershell
git clone https://github.com/herayafpm/heepos.git
cd heepos
dotnet restore HeePOS.slnx --locked-mode
dotnet build HeePOS.slnx -c Release --no-restore -warnaserror
dotnet run --project src/HeePOS/HeePOS.csproj
```

CI membangun dengan `-warnaserror`, jadi perubahan harus lolos build dengan **nol warning**.

Agar data pengembangan tidak mengganggu data nyata, arahkan folder data ke lokasi terpisah:

```powershell
$env:HEEPOS_DATA = Join-Path $env:TEMP 'heepos-dev'
```

## Menjalankan pemeriksaan

Jalankan minimal unit test dan smoke test sebelum membuat pull request:

```powershell
# Unit test xUnit + laporan coverage Cobertura
pwsh -NoProfile -File tests/RunUnitTests.ps1 -Configuration Release

# Smoke test integrasi/UI (butuh build Release terlebih dahulu; -NoBuild melewati build ulang)
pwsh -NoProfile -STA -File tests/RunSmokeTest.ps1 -Configuration Release -NoBuild

# Matriks restore sintetis skema 2 sampai skema saat ini
pwsh -NoProfile -STA -Command '& ./tests/RunSmokeTest.ps1 -Configuration Release -NoBuild -TestArguments @("--release-restore", (Join-Path $env:TEMP "heepos-release-restore"))'

# Pemeriksaan versi, sintaks skrip PowerShell, dan otomatisasi bump
pwsh -NoProfile -File tools/CheckVersionConsistency.ps1
pwsh -NoProfile -File tools/CheckPowerShellScripts.ps1
pwsh -NoProfile -File tests/VersioningSelfTest.ps1
```

Pemeriksaan tambahan yang dijalankan CI ada di [.github/workflows/ci.yml](.github/workflows/ci.yml). Uji beban opsional:

```powershell
dotnet run --project tests/SmokeTest/SmokeTest.csproj -- --perf 20000 100000
```

Bila Smart App Control memblokir hasil build, tambahkan `-FromMemory` pada `RunSmokeTest.ps1` (lihat [docs/PENGEMBANGAN.md](docs/PENGEMBANGAN.md)).

## Pedoman kode

- Ikuti [.editorconfig](.editorconfig): indentasi 4 spasi untuk C#, 2 spasi untuk YAML/XML/`.csproj`, namespace file-scoped, `var` untuk tipe yang jelas, dan kurung kurawal untuk pernyataan multi-baris.
- Pertahankan gaya yang sudah ada: teks antarmuka dan komentar dalam bahasa Indonesia, identifier kode dalam bahasa Inggris, serta `partial class` per domain untuk kelas besar (`LanSyncService.*.cs`, `Db.*.cs`, `SettingsViewModel.*.cs`).
- Jaga perilaku *local-first*: transaksi tetap harus berhasil saat offline, dan sinkronisasi harus idempoten.
- Perubahan dependency memerlukan regenerasi lock file yang disengaja (mis. `dotnet restore HeePOS.slnx --force-evaluate`) lalu commit file `packages.lock.json` yang berubah.
- Perubahan skema database harus berupa migrasi baru (jangan mengubah migrasi lama), menaikkan `CurrentSchemaVersion`, dan diuji dengan matriks restore. Lihat [docs/PENGEMBANGAN.md](docs/PENGEMBANGAN.md) dan [docs/MIGRASI-ROLLBACK.md](docs/MIGRASI-ROLLBACK.md).
- Tambahkan atau perbarui tes untuk setiap perubahan perilaku. Perubahan UI sebaiknya menyertakan tangkapan layar yang memakai data dummy.
- Jangan mengubah nomor versi rilis atau heading rilis teratas di `CHANGELOG.md` secara manual; pemelihara menangani rilis dengan `tools/BumpRelease.ps1` dan `tools/CheckVersionConsistency.ps1`.

## Jangan pernah di-commit

- Kunci privat apa pun, terutama `tools/UpdateKey/update-key.private.pem` dan `tools/SupportKey/support-key.private.pem` (keduanya sudah di-ignore).
- File database (`*.db`), backup, atau `backup.key` milik toko nyata.
- Data pelanggan, PIN, kode pasangan LAN, token dukungan, atau QRIS asli.
- Folder hasil build: `publish/`, `installer/output/`, `bin/`, `obj/`, `tests/TestResults/`.

Jika kunci privat atau data sensitif tidak sengaja ter-commit, segera laporkan secara privat sesuai [SECURITY.md](SECURITY.md) dan rotasi kunci tersebut.

## Alur pull request

1. Untuk perubahan besar atau fitur baru, buka issue terlebih dahulu agar arah desain dapat didiskusikan.
2. Buat branch dari `main` dan jaga setiap pull request tetap fokus pada satu tujuan.
3. Pastikan build `-warnaserror` dan seluruh pemeriksaan di atas lulus.
4. Lengkapi template pull request: ringkasan, cara menguji, dan checklist.
5. Jelaskan perubahan yang berdampak ke pengguna; perbarui dokumentasi terkait bila perlu.

Pemelihara akan meninjau pull request secepatnya. Terima kasih sudah berkontribusi!
