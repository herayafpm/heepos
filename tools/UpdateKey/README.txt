Kunci pembaruan terpisah dari kunci bantuan reset PIN.

PENTING: tools/UpdateKey/update-key.private.pem adalah kunci LAMA yang sudah
dipensiunkan sejak rotasi diselesaikan pada 1.18.0. Jangan dipakai untuk rilis
baru. Rilis 1.18.0+ ditandatangani hanya dengan kunci rotasi baru
(fingerprint public key SHA-256
bddfc82ac1ad7a234bf70dcb7b284baf6c7ebeb90fa04e765a06ed67251db577).

Kunci privat pembaruan wajib berada di luar folder repo dan tidak boleh
di-commit, dibagikan, atau disertakan dalam installer. Simpan kunci privat baru
di media/secret store terenkripsi dan buat cadangan terenkripsi terpisah.

Periksa kustodian kunci dari PowerShell 7:

  $env:HEEPOS_UPDATE_KEY = 'E:\kunci\heepos-update-key.private.pem'
  pwsh -NoProfile -File tools/Check-UpdateKeyCustody.ps1

Atur HEEPOS_UPDATE_KEY ke kunci baru saat menandatangani rilis (tanpa
HEEPOS_UPDATE_KEY_NEXT / update.json.sig2). Kunci publik yang tertanam di
src/HeePOS/Resources/update-public.pem hanya berisi kunci baru.

PowerShell 7: pwsh -File tools/SignUpdate.ps1 -Installer <path.exe> -Version <versi>
Distribusikan installer, update.json, dan update.json.sig dalam satu folder.
Jangan mengubah update.json setelah ditandatangani. Tanda tangan manifest ini
tidak menggantikan Authenticode/code signing untuk kebijakan keamanan Windows.
Lihat docs/CODE-SIGNING.md untuk prosedur lengkap dan rotasi berikutnya.
