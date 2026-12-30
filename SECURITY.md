# Kebijakan keamanan

Terima kasih telah membantu menjaga HeePOS dan data toko penggunanya tetap aman.

## Versi yang didukung

Perbaikan keamanan disediakan untuk rilis stabil terbaru (seri versi minor saat ini). Pengguna dianjurkan memperbarui ke rilis terbaru sebelum melaporkan masalah yang mungkin sudah diperbaiki.

## Melaporkan kerentanan

**Jangan membuka issue publik untuk kerentanan keamanan.**

Gunakan fitur pelaporan kerentanan privat GitHub di halaman Security repositori ini:

- <https://github.com/herayafpm/heepos/security/advisories/new>

Bila fitur tersebut tidak tersedia, hubungi pemelihara melalui GitHub [@herayafpm](https://github.com/herayafpm) tanpa membeberkan detail teknis di tempat publik, agar kanal privat bisa disiapkan.

Sertakan sedapat mungkin:

- versi HeePOS dan versi Windows yang dipakai;
- mode operasi (satu PC, host LAN, atau terminal LAN);
- langkah reproduksi atau proof-of-concept;
- dampak yang mungkin terjadi;
- saran perbaikan bila ada.

Kami berusaha mengonfirmasi laporan dalam 7 hari kerja, menjelaskan rencana perbaikan, dan mengabarkan saat perbaikan dirilis. Mohon beri waktu yang wajar sebelum pengungkapan publik (usulan: 90 hari setelah laporan atau setelah perbaikan tersedia, mana yang lebih dahulu). Riset keamanan beritikad baik yang tidak merusak data, tidak mengakses data pihak lain, dan mengikuti panduan ini kami hargai.

## Ruang lingkup

Dalam cakupan antara lain:

- aplikasi desktop HeePOS (autentikasi/PIN, enkripsi database SQLCipher, backup dan restore);
- sinkronisasi LAN (protokol bingkai terenkripsi, pairing host–terminal, TLS opsional, API host, dasbor web pemilik);
- mekanisme pembaruan dan verifikasi paket (`update.json`/`update.json.sig`, `tools/VerifyRelease.ps1`, installer);
- alat bantu di `tools/` (mis. `PosRestoreTool`, `SupportTool`, skrip penandatanganan).

Di luar cakupan: rekayasa sosial, serangan fisik tanpa lapisan perangkat lunak, kerentanan pada perangkat pihak ketiga (printer, driver, Windows), serta laporan hasil pemindaian otomatis tanpa dampak yang jelas.

## Catatan model ancaman yang sudah diketahui

Hal-hal berikut adalah batasan desain yang telah didokumentasikan, bukan kerentanan baru. Laporan tetap diterima bila Anda menemukan cara melewati batasan tersebut dengan dampak nyata.

- **Sinkronisasi LAN dirancang untuk jaringan lokal yang tepercaya.** Setiap bingkai JSON dienkripsi AES-256-GCM dengan kunci turunan PBKDF2-SHA256 (100.000 iterasi) dari kode pasangan host dan nonce acak per bingkai. Kode pasangan baru dibuat 12 karakter (sekitar 60 bit); kode lama 4-7 karakter masih diterima agar terminal yang dipasang tidak terputus. Dasbor web memakai token acak terpisah (20 karakter) yang tidak dapat dipakai untuk autentikasi sinkronisasi tulis. Kode pasangan tetap merupakan rahasia bersama seluruh outlet pada satu host; isolasi per outlet belum memakai secret terpisah—bila isolasi ketat antar-outlet diperlukan, gunakan host/instalasi terpisah atau jaringan terpercaya.
- **Perlindungan replay dan pembatasan percobaan tersedia di host.** Permintaan `sync` dengan `RequestId` dan payload identik dalam jendela 10 menit dikembalikan dari cache jawaban (dibatasi jumlah entri dan byte) tanpa efek samping ganda (cache diperiksa setelah autentikasi); host menggemakan `RequestId` pada respons dan klien menolak respons yang tidak cocok. Klien mengisi `IssuedAtUtc` dan host mewajibkan timestamp valid (menolak lebih tua dari 5 menit atau lebih dari 1 menit di masa depan). Pin sertifikat TLS baru dipelajari setelah host mengirim balasan terautentikasi dengan `RequestId` cocok dan `Ok=true`. Koneksi aktif dibatasi per server, ukuran frame dibatasi 16 MB, dan handshake TLS mengikuti timeout. Percobaan kode pasangan/token salah dibatasi per IP/perangkat dengan backoff eksponensial setelah 5 kegagalan. Idempotensi berbasis `sync_uuid` serta outbox/inbox tetap menjadi lapisan kedua. Untuk jaringan yang tidak tepercaya gunakan VPN/tunnel, batasi port host lewat firewall, aktifkan TLS (`sync.tls`, sertifikat self-signed yang dipin setelah balasan valid; rotasi sertifikat tersedia di halaman Sinkronisasi dan terminal perlu menghapus pin), dan rotasi kode pasangan bila terminal hilang atau diganti. Jangan membuka port LAN host ke internet.
- **Saldo gift card pada sinkronisasi LAN masih berbentuk snapshot.** Dua terminal yang offline bersamaan dapat memakai saldo gift card yang sama sebelum sinkronisasi; host memilih versi dengan `updated_at` lebih baru dan mencatat konflik bila versi host lebih baru. Hindari memakai gift card yang sama di beberapa terminal offline sekaligus sampai migrasi ke operasi delta tersedia.
- **Kunci backup lokal adalah kunci mentah 32 byte.** `backup.key` dilindungi ACL Windows untuk pengguna aktif, bukan DPAPI; siapa pun yang dapat menyalin folder data beserta `backup.key` dapat membuka database dan backup. Aktifkan enkripsi disk (BitLocker), batasi akun Windows, dan simpan salinan `backup.key` di media terenkripsi terpisah.
- **Installer rilis saat ini belum ditandatangani secara digital (Authenticode).** Manifest pembaruan `update.json` ditandatangani RSA-PSS dengan kunci rotasi baru (fingerprint SHA-256 `bddfc82ac1ad7a234bf70dcb7b284baf6c7ebeb90fa04e765a06ed67251db577`) dan diverifikasi aplikasi; checksum SHA256 installer dicantumkan di halaman rilis. Peringatan SmartScreen pada installer unsigned adalah perilaku yang diharapkan.
- **QRIS bersifat tampilan statis.** Tidak ada payment gateway; kasir memeriksa pembayaran secara manual. Aplikasi tidak memiliki server pusat maupun telemetri.
- **`backup.key` dipegang pengguna.** Kehilangan kunci ini membuat database dan backup tidak dapat dibuka; ini disengaja dan bukan celah yang bisa dipulihkan pembuat aplikasi.
- **Kunci privat tidak di-commit ke repositori.** Kunci privat pembaruan (`tools/UpdateKey/update-key.private.pem` atau path `HEEPOS_UPDATE_KEY`, diabaikan Git) dan reset PIN hanya ada di mesin build tepercaya; CI menolak keberadaan kunci privat pada berkas ter-track. `SupportTool`/`PosSupportTool` menolak folder kunci di dalam repo Git, menolak menimpa kunci lama, dan membatasi ACL kunci privat reset PIN ke pengguna saat ini (peringatan bila `icacls` gagal). Karena kunci pembaruan berada di folder kerja mesin build, jangan menyalin folder repo/arsip kerja ke lokasi bersama atau CI cache; simpan cadangan terenkripsi terpisah dan pertimbangkan memindahkannya ke secret store/removable terenkripsi. Aplikasi mendukung beberapa public key tertanam dan tanda tangan transisi `update.json.sig` + `update.json.sig2`; rotasi kunci bertahap dijelaskan di `docs/CODE-SIGNING.md` dan telah diselesaikan pada 1.18.0 (kunci baru menjadi satu-satunya public key tertanam; kunci lama sudah dipensiunkan).
- **Secret scanning GitHub.** Secret scanning dan push protection aktif untuk repo publik ini. Validity checks dan non-provider patterns memerlukan paket GitHub Secret Protection/GHAS dan tetap nonaktif pada akun/plan saat ini; jangan menganggap repo ini memindai pola rahasia non-provider secara otomatis. Sebagai pelengkap lokal, CI menjalankan `tools/CheckSecrets.ps1` yang menolak pola kunci/token umum (private key block, token GitHub/AWS/Slack/Stripe/Google/Azure/Telegram) dan nama berkas kunci/sertifikat pada file yang dilacak Git.
- **Repo arsip privat.** Repo lama `herayafpm/heepos-arsip-privat` dipertahankan privat dan diarsipkan (read-only) selama token otomatis belum memiliki izin `delete_repo`; jangan jadikan publik.

## Penanganan laporan

Laporan yang valid akan ditangani secara privat, diperbaiki pada rilis berikutnya bila memungkinkan, dan dicatat di `CHANGELOG.md` tanpa mengungkap detail yang membahayakan pengguna. Terima kasih atas kontribusinya.
