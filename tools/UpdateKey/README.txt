Kunci pembaruan terpisah dari kunci bantuan reset PIN.
update-key.private.pem hanya untuk pembuat aplikasi; jangan commit, bagikan, atau
sertakan dalam installer. Cadangkan secara aman agar pembaruan berikutnya tetap
dapat ditandatangani. Kunci publik tertanam dalam assembly aplikasi.

PowerShell 7: pwsh -File tools/SignUpdate.ps1 -Installer <path.exe> -Version <versi>
Distribusikan installer, update.json, dan update.json.sig dalam satu folder.
Jangan mengubah update.json setelah ditandatangani. Tanda tangan manifest ini
tidak menggantikan Authenticode/code signing untuk kebijakan keamanan Windows.
