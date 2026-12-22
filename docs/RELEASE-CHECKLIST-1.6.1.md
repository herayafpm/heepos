# Checklist HeePOS 1.6.1 / skema 17

Status: rilis 1.6.1 diterbitkan 22 Desember 2026 (unsigned, manifest update bertanda tangan) dari `main` merge commit `f2fde67`; tag `v1.6.1` dan GitHub Release diterbitkan.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 322 tes xUnit lulus; 638 pemeriksaan smoke lulus; 137 pemeriksaan matriks restore skema 2–17 lulus.
- [x] `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1` (20 skrip), dan `tests/VersioningSelfTest.ps1` lulus.
- [x] Build installer 1.6.1 dengan kunci update lokal: 22 pemeriksaan `tools/VerifyRelease.ps1` lulus; `Manifest: bertanda tangan`, `Authenticode: NotSigned`.
- [x] `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif.
- [x] Rotasi kunci update RSA-PSS 3072-bit: public key baru tertanam di `src/HeePOS/Resources/update-public.pem`; private key lokal di `tools/UpdateKey/update-key.private.pem` (gitignored, tidak di-commit).
- [x] Uji E2E update otomatis Windows Sandbox 1.6.1 → build uji 1.6.2: 11/11 langkah lulus (manifest bertanda tangan diterima, checksum cocok, `UpdateService.Apply`, installer senyap, restart aplikasi 1.6.2, data utuh).
- [x] CI PR #23 `verify` dan `package` lulus.

## Rilis & batasan

- [x] Rilis 1.6.1 diterbitkan unsigned; peringatan SmartScreen/Smart App Control didokumentasikan.
- [x] Upgrade 1.6.0 → 1.6.1 manual sekali karena rotasi kunci update; setelah 1.6.1 update otomatis bertanda tangan dapat diverifikasi.
- [x] Tag `v1.6.1` dan GitHub Release diterbitkan dengan installer, `update.json`, `update.json.sig`, dan `SHA256SUMS.txt`.
- [ ] Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dilakukan.
