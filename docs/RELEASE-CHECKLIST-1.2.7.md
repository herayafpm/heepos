# Checklist HeePOS 1.2.7 / skema 11

Status: validasi otomatis lokal lulus; validasi eksternal belum.

## Sudah lulus lokal

- [x] Locked restore, build Release, 0 warning/0 error.
- [x] 50 unit test xUnit + coverage Cobertura.
- [x] 578 pemeriksaan smoke.
- [x] 95 pemeriksaan matriks restore skema 2–11.
- [x] Helper restore dengan `backup.key` eksplisit (`validate`/`restore`).
- [x] Backup terenkripsi, backup pra-migrasi terenkripsi, dan enkripsi backup lama idempoten.
- [x] Guard baca/tulis repository dan mutex per folder data.
- [x] Installer 1.2.7 dikompilasi; `SHA256SUMS.txt` cocok.
- [x] Pipeline signing diuji dengan sertifikat uji self-signed.

## Belum dijalankan

- [ ] Re-run CI GitHub setelah budget Actions tersedia.
- [ ] Build dengan sertifikat code signing produksi; Authenticode `Valid`.
- [ ] Uji SmartScreen dan Smart App Control pada paket bertanda tangan.
- [ ] Buat `update.json.sig` dengan kunci pembaruan; uji update end-to-end.
- [ ] Install bersih, upgrade dari 1.2.6, uninstall, dan data lama dipertahankan.
- [ ] Restore installer dengan backup terenkripsi + `backup.key`; kasus kunci salah/hilang.
- [ ] Restore senyap dengan `/RESTOREFILE` + `/RESTOREKEY`.
- [ ] Klik-through halaman **Pulihkan Data** dan **Kunci Backup**.
- [ ] Tombol **Enkripsi Backup Lama** pada salinan folder berisi backup plaintext lama.
- [ ] Printer thermal 58/80 mm dan A4 fisik, scanner USB, QRIS dua bank/e-wallet.
- [ ] Pemutusan listrik/hardware saat commit dan saat backup.
- [ ] Volume >100.000 transaksi dan penggunaan jangka panjang.
- [ ] Verifikasi checksum installer yang didistribusikan.
- [ ] Tag/release GitHub dan lampiran installer + `SHA256SUMS.txt`.

## Catatan

- Paket standar `installer/output/HeePOS-Setup-1.2.7.exe` saat ini `NotSigned`.
- `backup.key` belum memiliki ACL khusus/rotasi; kunci hilang berarti backup
  terenkripsi tidak dapat dibuka.
- Backup lama hanya dienkripsi setelah aksi manual **Enkripsi Backup Lama**.
