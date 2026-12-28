# Code signing produksi HeePOS

Status: **pipeline siap, sertifikat produksi belum tersedia**. Rilis 1.14.0 dan
sebelumnya masih `Authenticode: NotSigned`. Dokumen ini menjelaskan cara
menghasilkan paket produksi yang ditandatangani dan cara memverifikasinya.

Signature manifest pembaruan (`update.json.sig`, RSA-PSS) **berbeda** dari
Authenticode Windows. Paket produksi membutuhkan keduanya.

## 1. Yang dibutuhkan

- Sertifikat code signing yang dipercaya Windows (OV atau EV, misalnya dari CA
  publik). Sertifikat self-signed hanya untuk uji pipeline, bukan produksi.
- Sertifikat tersedia sebagai berkas `.pfx` **atau** terpasang di certificate
  store Windows (`CurrentUser\My` / `LocalMachine\My`).
- Windows SDK `signtool.exe` (disarankan), atau fallback
  `Set-AuthenticodeSignature` dari PowerShell.
- PowerShell 7 (`pwsh`), .NET 10 SDK, Inno Setup 6.
- Kunci privat pembaruan di `tools/UpdateKey/update-key.private.pem` (tidak
  di-commit, hanya di mesin build tepercaya).

## 2. Variabel lingkungan

| Variabel | Wajib | Keterangan |
|---|---|---|
| `HEEPOS_SIGN_PFX` | salah satu | Path berkas `.pfx` |
| `HEEPOS_SIGN_PFX_PASSWORD` | opsional | Password `.pfx`; jika kosong, `SignArtifact.ps1` mencoba membuka tanpa password |
| `HEEPOS_SIGN_CERT_SHA1` | salah satu | Thumbprint sertifikat di certificate store (alternatif `.pfx`) |
| `HEEPOS_SIGN_STORE` | opsional | Store sertifikat, bawaan `My` |
| `HEEPOS_SIGN_MACHINE` | opsional | Isi `true` untuk store `LocalMachine` |
| `HEEPOS_SIGN_TIMESTAMP` | opsional | URL timestamp, bawaan `http://timestamp.digicert.com`; `none` untuk uji tanpa timestamp |
| `HEEPOS_SIGN_VERIFY` | opsional | Isi `true` agar `SignArtifact.ps1` memverifikasi hasil tanda tangan |
| `HEEPOS_SIGNTOOL` | opsional | Path eksplisit `signtool.exe` |

Jangan menaruh `.pfx`, password, atau kunci privat di repositori, log, artefak
rilis, atau pesan commit.

**Penyimpanan kunci privat pembaruan (operasional):** `tools/UpdateKey/update-key.private.pem`
diabaikan Git tetapi tetap berada di folder kerja repo pada mesin build. Siapa pun
yang mendapat salinan folder kerja (backup/arsip/cache) dapat menandatangani manifest
palsu yang dipercaya aplikasi. Batasi akses folder, jangan menyalin folder repo ke
lokasi bersama/CI, simpan cadangan terenkripsi terpisah, dan pertimbangkan memindahkan
kunci ke secret store/removable terenkripsi. Rotasi kunci memerlukan koordinasi karena
aplikasi yang sudah terpasang memverifikasi manifest dengan public key tertanam;
jangan menghapus/mengganti kunci tanpa rencana migrasi update.

## 3. Membangun paket produksi bertanda tangan

```powershell
$env:HEEPOS_SIGN_PFX = 'C:\kunci\heepos-codesign.pfx'
$env:HEEPOS_SIGN_PFX_PASSWORD = '<password dari secret store>'
$env:HEEPOS_SIGN_TIMESTAMP = 'http://timestamp.digicert.com'

pwsh -NoProfile -File build-installer.ps1 -RequireSigned
```

Mode `-RequireSigned`:

1. menolak build sebelum publish jika identitas signing tidak diatur;
2. menolak build jika kunci privat pembaruan tidak tersedia;
3. menandatangani aplikasi (`HeePOS.exe`), mesin restore (`PosRestoreTool.exe`),
   dan installer;
4. menandatangani `update.json`/`update.json.sig`;
5. menjalankan `tools/VerifyRelease.ps1 -RequireSigned` sehingga status
   Authenticode ketiga executable harus `Valid`.

Tanpa `-RequireSigned`, build tetap berjalan seperti sebelumnya dan signing
dilewati dengan peringatan bila sertifikat tidak tersedia (paket uji/CI).

## 4. Verifikasi manual

```powershell
pwsh -NoProfile -File tools/VerifyRelease.ps1 -RequireSigned
Get-Content installer/output/verification-1.11.1.json
```

Laporan verifikasi memuat:

- `authenticode` — status installer;
- `authenticodeApp` — status `HeePOS.exe`;
- `authenticodeHelper` — status `PosRestoreTool.exe`;
- `codeSigningRequired` — `true` bila `-RequireSigned` dipakai.

Status yang diharapkan untuk paket produksi: **`Valid`** pada ketiga executable.
Jika status masih `NotSigned`, `HashMismatch`, atau `UnknownError`, jangan
mendistribusikan paket sebagai rilis produksi. Untuk sertifikat baru, uji juga
di PC bersih: SmartScreen dan Smart App Control harus menerima aplikasi.

## 5. Uji negatif tanpa sertifikat

`tests/PackagingVerificationSelfTest.ps1` menjalankan verifikasi pada salinan
installer sementara. Selain menguji manifest, uji ini memastikan
`-RequireSigned` menolak installer unsigned.

## 6. CI

CI sengaja tidak menyimpan sertifikat code signing dan membangun paket unsigned
untuk pengujian. Jangan menambahkan `.pfx` atau password ke secrets workflow
tanpa perlindungan environment dan persetujuan pemilik. Build produksi bertanda
tangan dilakukan di mesin build tepercaya atau job rilis yang dilindungi.

## 7. Masa berlaku dan pencabutan

- Catat pemegang sertifikat, nomor seri, tanggal kedaluwarsa, dan kontak CA.
- Perbarui installer yang sudah dirilis bila sertifikat dicabut; jangan
  mengandalkan timestamp saja.
- Simpan cadangan `.pfx` dan password di penyimpanan rahasia terpisah dari
  repositori.
- Setelah rotasi, ulangi build dengan `-RequireSigned` dan simpan laporan
  verifikasinya bersama artefak rilis.

## 8. Bukti uji pipeline lokal (28 Desember 2026)

Pipeline `-RequireSigned` sudah diuji ulang end-to-end di worktree rilis 1.13.0
(commit `666248d`) memakai sertifikat code signing self-signed sementara dan
timestamp dimatikan. Hasil: `Valid` untuk installer, aplikasi, dan mesin
restore; `codeSigningRequired=true`; 25 pemeriksaan
`VerifyRelease.ps1 -RequireSigned` lulus. Sertifikat uji, root trust sementara,
worktree, dan artefak bertanda tangan uji sudah dihapus; paket rilis 1.13.0
tetap unsigned. Uji ini **tidak** menggantikan sertifikat CA publik/OV/EV dan
uji SmartScreen di PC bersih.

## 9. Checklist penyiapan sertifikat produksi

Status saat ini: **belum ada sertifikat produksi**, sehingga rilis 1.13.0 dan
sebelumnya bertanda tangan manifest tetapi Authenticode `NotSigned`. Jangan
memakai sertifikat self-signed untuk rilis publik.

1. Pilih jalur penerbitan:
   - **OV/EV code signing** dari CA publik (mis. DigiCert, Sectigo, GlobalSign,
     SSL.com) untuk sertifikat berkas `.pfx` atau token/HSM cloud; atau
   - **Azure Trusted Signing** dengan akun terverifikasi dan identitas
     penerbit yang sesuai; integrasikan ke mesin build/CI yang dilindungi
     environment approval.
2. Simpan `.pfx`/password atau kredensial cloud di secret store di luar
   repositori. Pastikan `tools/UpdateKey/update-key.private.pem` juga hanya
   ada di mesin build tepercaya; CI tidak boleh memuat kunci privat.
3. Catat di runbook rilis: pemegang sertifikat, nomor seri/thumbprint, CA,
   tanggal kedaluwarsa, kontak pencabutan, dan prosedur rotasi.
4. Di mesin build bersih, atur `HEEPOS_SIGN_PFX` + `HEEPOS_SIGN_PFX_PASSWORD`
   (atau `HEEPOS_SIGN_CERT_SHA1`), lalu jalankan:

   ```powershell
   pwsh -NoProfile -File build-installer.ps1 -RequireSigned
   ```

5. Pastikan `installer/output/verification-<versi>.json` mencatat
   `authenticode`, `authenticodeApp`, `authenticodeHelper` = `Valid`,
   `codeSigningRequired=true`, dan manifest bertanda tangan.
6. Uji installer di PC bersih dengan Smart App Control/SmartScreen aktif.
   Lampirkan hasil ke `docs/UJI-LAPANGAN.md` dan simpan laporan verifikasi
   bersama artefak rilis. Bila sertifikat dicabut/diganti, tarik rilis lama
   bila perlu dan ulangi langkah 4-6.

Sampai sertifikat tersedia, jangan menandai rilis sebagai bertanda tangan
produksi dan tetap cantumkan status `Authenticode: NotSigned` di catatan rilis
serta `README.md`.
