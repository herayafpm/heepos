Kunci pembaruan terpisah dari kunci bantuan reset PIN.
update-key.private.pem hanya untuk pembuat aplikasi; jangan commit, bagikan, atau
sertakan dalam installer. Cadangkan secara aman agar pembaruan berikutnya tetap
dapat ditandatangani. Kunci publik tertanam dalam assembly aplikasi.

Rilis 1.6.1 memakai pasangan kunci RSA-PSS 3072-bit baru; public key baru tertanam
di src/HeePOS/Resources/update-public.pem. Karena 1.6.0 memakai public key lama,
upgrade 1.6.0 -> 1.6.1 dilakukan manual sekali dengan installer; setelah 1.6.1,
manifest pembaruan yang ditandatangani kunci ini dapat diverifikasi otomatis.

PowerShell 7: pwsh -File tools/SignUpdate.ps1 -Installer <path.exe> -Version <versi>
Distribusikan installer, update.json, dan update.json.sig dalam satu folder.
Jangan mengubah update.json setelah ditandatangani. Tanda tangan manifest ini
tidak menggantikan Authenticode/code signing untuk kebijakan keamanan Windows.
