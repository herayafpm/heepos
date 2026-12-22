# Checklist HeePOS 1.6.3 / skema 17

Status: rilis 1.6.3 diterbitkan 22 Desember 2026 (unsigned, manifest update bertanda tangan) dari `main` merge commit `b19e734`; tag `v1.6.3` dan GitHub Release diterbitkan.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 331 tes xUnit lulus (termasuk 9 tes sumber GitHub dengan HTTP handler stub).
- [x] 640 pemeriksaan smoke lulus (termasuk persistensi mode GitHub/repositori/folder).
- [x] 137 pemeriksaan matriks restore skema 2–17 lulus.
- [x] `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1`, dan `tests/VersioningSelfTest.ps1` lulus.
- [x] Build installer 1.6.3 final: 22 pemeriksaan `tools/VerifyRelease.ps1` lulus (`Manifest: bertanda tangan`, `Authenticode: NotSigned`); `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif.
- [x] CI PR #25 `verify` dan `package` lulus.
- [x] Sumber GitHub Releases: `update.json`/`.sig` dari `releases/latest/download`, verifikasi RSA-PSS, unduh installer dengan progress/cancel, verifikasi SHA256, fallback folder lokal.

## Belum dilakukan / batasan

- [ ] E2E sumber GitHub terhadap rilis publik nyata (menunggu repositori dijadikan publik; lapisan HTTP diuji dengan handler stub).
- [ ] Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata).
- [x] Rilis 1.6.3 diterbitkan unsigned dengan `update.json`, `update.json.sig`, installer, dan `SHA256SUMS.txt`.
