# Checklist HeePOS 1.6.2 / skema 17

Status: rilis 1.6.2 diterbitkan 22 Desember 2026 (unsigned, manifest update bertanda tangan) dari `main` merge commit `5d3f365`; tag `v1.6.2` dan GitHub Release diterbitkan.

## Sudah lulus

- [x] Build Release `-warnaserror`: 0 warning/0 error.
- [x] 322 tes xUnit lulus; 638 pemeriksaan smoke lulus; 137 pemeriksaan matriks restore skema 2–17 lulus.
- [x] `tools/CheckVersionConsistency.ps1`, `tools/CheckPowerShellScripts.ps1`, dan `tests/VersioningSelfTest.ps1` lulus.
- [x] Build installer 1.6.2 final: 22 pemeriksaan `tools/VerifyRelease.ps1` lulus; `Manifest: bertanda tangan`, `Authenticode: NotSigned`.
- [x] `tests/PackagingVerificationSelfTest.ps1` lulus 5 pemeriksaan negatif.
- [x] Uji E2E UI update otomatis Windows Sandbox 1.6.1 → 1.6.2 dengan paket final: 21/21 pemeriksaan lulus (Pengaturan → Tentang → Periksa Pembaruan → Pasang Pembaruan → installer senyap → restart 1.6.2 → data dan pengaturan utuh).
- [x] CI PR #24 `verify` dan `package` lulus.
- [x] README memuat informasi upgrade manual 1.6.0 ke versi baru (kunci pembaruan berubah).

## Rilis & batasan

- [x] Rilis 1.6.2 diterbitkan unsigned; peringatan SmartScreen/Smart App Control didokumentasikan.
- [x] Tag `v1.6.2` dan GitHub Release diterbitkan dengan installer, `update.json`, `update.json.sig`, dan `SHA256SUMS.txt`.
- [ ] Uji perangkat fisik (printer struk 58/80 mm, printer A4, scanner USB, timbangan, laci kas, layar pelanggan, QRIS nyata) belum dilakukan.
