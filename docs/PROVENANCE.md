# Provenance, checksum, dan SBOM rilis HeePOS

Dokumen ini menjelaskan bukti rantai pasok yang disertakan pada rilis HeePOS
dan batas kepercayaannya. Tidak ada klaim code signing produksi sampai
sertifikat CA tersedia.

## 1. Artefak rilis

Rilis GitHub berisi:

| Artefak | Fungsi |
|---|---|
| `HeePOS-Setup-<versi>.exe` | Installer aplikasi dan mesin restore |
| `update.json`, `update.json.sig` | Manifest pembaruan dan signature RSA-PSS |
| `update.json.sig2` | Signature transisi opsional saat rotasi kunci |
| `SHA256SUMS.txt` | Checksum SHA256 installer |
| `qa-summary-<versi>.json` / `.md` | Ringkasan hasil QA Windows Sandbox |
| `sbom-<versi>.cdx.json` | SBOM CycloneDX 1.5 dependensi NuGet |

## 2. Verifikasi checksum dan manifest

```powershell
Get-FileHash -Algorithm SHA256 .\HeePOS-Setup-1.16.0.exe
Get-Content .\SHA256SUMS.txt
pwsh -NoProfile -File tools/VerifyRelease.ps1 `
  -PackageDir . `
  -PublishDir <folder-publish-atau-hasil-build-info> `
  -RestoreDir <folder-restore-atau-hasil-build-info>
```

Checksum installer harus cocok dengan `SHA256SUMS.txt` dan isi `update.json`.
Signature manifest diverifikasi terhadap public key yang tertanam di aplikasi
(`src/HeePOS/Resources/update-public.pem`). `.sig2` hanya sah bila cocok dengan
salah satu public key tertanam dan dipakai pada prosedur rotasi bertahap di
[CODE-SIGNING.md](CODE-SIGNING.md).

`Authenticode: NotSigned` berarti Windows belum memverifikasi identitas
penerbit. Checksum dan signature manifest **tidak menggantikan** Authenticode
dan tidak melindungi dari situs unduhan pihak ketiga yang memalsukan berkas.

## 3. Build provenance GitHub Actions

Job `package` di `.github/workflows/ci.yml` membangun installer unsigned pada
push non-PR dan membuat attestation provenance build GitHub untuk artefak CI
(`actions/attest-build-provenance`). Ini membuktikan artefak dibangun oleh
workflow tertentu pada commit tertentu; attestation ini **bukan** code signing
dan tidak tersedia otomatis untuk installer yang dibangun lokal oleh
`tools/Release.ps1`.

Verifikasi attestation artefak CI (bila diunduh dari workflow/rilis yang
diattest):

```powershell
gh attestation verify .\HeePOS-Setup-<versi>.exe --repo herayafpm/heepos
```

Untuk rilis produksi yang dibangun lokal, simpan laporan
`installer/output/verification-<versi>.json`, checksum, dan catatan commit/tag
di arsip rilis. Bila kelak build produksi dipindahkan ke CI yang dilindungi,
attestation workflow tersebut dapat dijadikan bukti utama.

## 4. SBOM CycloneDX

Generator SBOM membaca seluruh `packages.lock.json` proyek (tanpa folder
`bin/obj/build-stage`), mencatat nama, versi, purl NuGet, hash paket
(`contentHash` NuGet yang dikonversi ke SHA-512/SHA-256 hex), jenis dependensi
langsung/transitif, proyek pemakai, commit, versi aplikasi, dan skema database.
Rilis 1.16.0 memiliki `sbom-1.16.0.cdx.json` yang ditambahkan setelah verifikasi
rilis; mulai rilis berikutnya `tools/Release.ps1` membuat `sbom-<versi>.cdx.json`
dari commit kode rilis, mengunggahnya, dan memverifikasi ulang metadata versinya
setelah diunduh. CI juga membuat SBOM dari lockfile yang sama.

```powershell
pwsh -NoProfile -File tools/New-ReleaseSbom.ps1 `
  -OutputPath .\sbom-1.16.0.cdx.json -Commit (git rev-parse HEAD)
```

SBOM tidak memuat kunci privat, kredensial, atau data toko. Generator diuji oleh
`tests/SbomSelfTest.ps1`; `tools/Release.ps1` dan CI membuat SBOM ini sebagai
bagian artefak rilis. Daftar dependensi langsung tetap dapat diperiksa di
`Directory.Build.props` dan berkas proyek masing-masing.

## 5. Batas yang perlu diketahui

- Installer rilis 1.16.0 dan sebelumnya masih `Authenticode: NotSigned`.
- Kunci privat manifest pembaruan berada di mesin build tepercaya, bukan di
  repositori/CI; siapa pun yang memegang kunci itu dapat menandatangani manifest
  yang dipercaya aplikasi.
- Provenance dan SBOM membuktikan asal dan komposisi artefak, bukan keamanan
  kode itu sendiri; tetap gunakan uji lapangan dan update keamanan.
