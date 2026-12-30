# Code signing produksi HeePOS

Status: **pipeline siap, sertifikat produksi belum tersedia**. Rilis sampai
1.16.0 masih `Authenticode: NotSigned`. Dokumen ini menjelaskan cara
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
| `HEEPOS_UPDATE_KEY` | opsional | Path kunci privat manifest pembaruan utama di luar repo (menggantikan path default `tools/UpdateKey/update-key.private.pem`) |
| `HEEPOS_UPDATE_KEY_NEXT` | opsional | Path kunci privat manifest pembaruan berikutnya untuk tanda tangan transisi `update.json.sig2` |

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

Status saat ini: **belum ada sertifikat produksi**, sehingga rilis 1.16.0 dan
sebelumnya bertanda tangan manifest tetapi Authenticode `NotSigned`. Jangan
memakai sertifikat self-signed untuk rilis publik.

1. Pilih jalur penerbitan:
   - **OV/EV code signing** dari CA publik (mis. DigiCert, Sectigo, GlobalSign,
     SSL.com) untuk sertifikat berkas `.pfx` atau token/HSM cloud; atau
   - **Azure Trusted Signing** dengan akun terverifikasi dan identitas
     penerbit yang sesuai; integrasikan ke mesin build/CI yang dilindungi
     environment approval.
2. Simpan `.pfx`/password atau kredensial cloud di secret store di luar
   repositori. Pastikan kunci privat pembaruan (`HEEPOS_UPDATE_KEY` atau path
   lokal `tools/UpdateKey/update-key.private.pem`) hanya ada di mesin build
   tepercaya di luar folder repo; CI tidak boleh memuat kunci privat.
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

## 10. Rotasi kunci manifest pembaruan (bertahap)

Aplikasi membaca `src/HeePOS/Resources/update-public.pem` sebagai satu atau lebih
blok `-----BEGIN PUBLIC KEY-----`; manifest sah bila minimal satu tanda tangan
cocok dengan salah satu kunci yang tertanam. Tanda tangan utama ada di
`update.json.sig`; tanda tangan tambahan opsional ada di `update.json.sig2`.
Aplikasi memverifikasi kedua file (jika `.sig2` ada) dan menerima bila salah satu
cocok dengan kunci tepercaya. `SignUpdate.ps1`, `build-installer.ps1`,
`VerifyRelease.ps1`, dan `Release.ps1` mendukung `.sig2` serta override
`HEEPOS_UPDATE_KEY` / `HEEPOS_UPDATE_KEY_NEXT`.

Prosedur rotasi yang aman (tanpa memutus pembaruan pengguna lama):

1. **Siapkan kunci baru di luar repo** (mis. removable terenkripsi/secret store),
   lalu arahkan `HEEPOS_UPDATE_KEY_NEXT` ke path tersebut. Jangan menaruh kunci
   privat di folder repo atau CI. Cadangkan kunci baru secara terpisah sebelum
   dipakai.
2. **Rilis transisi:** tambahkan blok public key baru ke
   `src/HeePOS/Resources/update-public.pem` (kunci lama tetap ada). Build dengan
   `HEEPOS_UPDATE_KEY` = kunci lama (utama) dan `HEEPOS_UPDATE_KEY_NEXT` = kunci
   baru (tambahan), lalu rilis. Aset rilis memuat `update.json.sig` (kunci lama,
   agar aplikasi lama tetap bisa update) dan `update.json.sig2` (kunci baru).
3. **Tunggu adopsi:** setelah pengguna memperbarui ke rilis transisi, aplikasi
   mereka sudah memercayai kunci lama dan baru.
4. **Selesaikan rotasi:** pada rilis berikutnya jadikan kunci baru sebagai
   `HEEPOS_UPDATE_KEY` utama (tulis `update.json.sig` dengan kunci baru), hapus
   kunci lama dari `update-public.pem`, dan hentikan penggunaan kunci lama.
   Aplikasi versi transisi akan memverifikasi lewat kunci baru; aplikasi lama
   yang belum pernah memperbarui tidak akan menerima rilis setelah kunci lama
   dihapus (dokumentasikan masa transisinya).
5. **Jika kunci lama bocor:** segera siapkan rilis transisi yang ditandatangani
   kunci lama + baru (jika kunci lama masih dapat dipercaya untuk menandatangani)
   atau koordinasikan pemulihan; setelah pengguna di versi transisi, selesaikan
   rotasi dan tarik rilis lama bila perlu.

```powershell
# 1. Buat pasangan kunci baru di luar repo dan tambahkan public key ke resource
pwsh -NoProfile -File tools/NewUpdateKey.ps1 `
  -PrivateKeyPath 'E:\kunci\update-kunci-baru.private.pem' -AppendPublicKey

# 2. Rilis transisi: kunci lama sebagai utama, kunci baru sebagai tambahan
$env:HEEPOS_UPDATE_KEY = 'E:\kunci\update-kunci-lama.private.pem'
$env:HEEPOS_UPDATE_KEY_NEXT = 'E:\kunci\update-kunci-baru.private.pem'
pwsh -NoProfile -File tests/UpdateKeyRotationSelfTest.ps1
pwsh -NoProfile -File build-installer.ps1
```

Setelah rilis transisi terpasang luas, langkah 4 memakai `HEEPOS_UPDATE_KEY` =
kunci baru tanpa `HEEPOS_UPDATE_KEY_NEXT`, lalu hapus blok public key lama dari
`update-public.pem`.

Status rotasi (30 Desember 2026): **selesai**. Rilis transisi 1.17.0 ditandatangani
dua kunci (`update.json.sig` dengan kunci lama dan `update.json.sig2` dengan kunci
baru fingerprint SHA-256 `bddfc82ac1ad7a234bf70dcb7b284baf6c7ebeb90fa04e765a06ed67251db577`).
Karena 1.17.0 belum dipakai luas, rotasi diselesaikan pada persiapan rilis 1.18.0:
kunci baru menjadi penanda tangan utama (`HEEPOS_UPDATE_KEY` menunjuk
`heepos-update-key.private.pem` di luar repo, tanpa `HEEPOS_UPDATE_KEY_NEXT`),
dan blok public key lama sudah dihapus dari `src/HeePOS/Resources/update-public.pem`.
Rilis 1.18.0 ke atas ditandatangani hanya dengan kunci baru. Pengguna versi 1.16.0
atau lebih lama yang belum pernah memasang 1.17.0 harus memasang installer 1.17.0
atau 1.18.0 secara manual sekali; setelah 1.17.0/1.18.0 terpasang, pembaruan
otomatis berikutnya memakai kunci baru. Kunci privat lama di
`tools/UpdateKey/update-key.private.pem` sudah tidak dipakai dan sebaiknya
dihapus/diarsipkan setelah cadangan terenkripsi dipastikan aman.

Cadangkan kunci privat baru ke media/secret store terenkripsi yang terpisah dari
komputer build. Periksa kecocokan kunci privat dengan public key tertanam dan
posisi/ACL-nya dengan:

```powershell
$env:HEEPOS_UPDATE_KEY = 'E:\kunci\heepos-update-key.private.pem'
pwsh -NoProfile -File tools/Check-UpdateKeyCustody.ps1
```

Skrip memeriksa kunci berada di luar repo, fingerprint cocok dengan
`update-public.pem`, memperingatkan ACL yang belum ketat, dan memperingatkan
bila kunci lama yang sudah dipensiunkan masih ada.

`VerifyRelease.ps1` tetap menghitung satu pemeriksaan tanda tangan manifest
(tidak mengubah jumlah pemeriksaan paket) dan menerima `.sig` atau `.sig2` yang
cocok dengan kunci tertanam.
