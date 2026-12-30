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

- **Sinkronisasi LAN dirancang untuk jaringan lokal yang tepercaya.** Setiap bingkai JSON dienkripsi AES-256-GCM dengan kunci turunan PBKDF2-SHA256 (100.000 iterasi) dari kode pasangan host dan nonce acak per bingkai. Kode pasangan baru dibuat 12 karakter (sekitar 60 bit); kode lama 4-7 karakter sudah tidak didukung dan host memigrasikan kode lama ke kode acak 12 karakter saat dijalankan, sehingga terminal perlu memasukkan kode baru. Dasbor web memakai token acak terpisah (20 karakter) yang tidak dapat dipakai untuk autentikasi sinkronisasi tulis. Otorisasi dan enkripsi per outlet dapat diperketat dengan rahasia outlet opsional (`sync.outlet_secrets` berisi peta `KODE=RAHASIA` di host dan `sync.outlet_secret` yang sama di terminal). Bila rahasia outlet diatur, host menolak permintaan `sync` untuk outlet yang dikonfigurasi bila rahasianya kosong/salah, dan bingkai LAN untuk outlet tersebut memakai kunci sesi terpisah hasil PBKDF2-SHA256 dari kode pasangan + kode outlet + rahasia outlet (domain separation `HeePOS-LAN-v2`), sehingga terminal yang hanya mengetahui kode pasangan tidak dapat mendekripsi bingkai outlet tersebut. Tanpa rahasia outlet, bingkai tetap memakai kunci turunan kode pasangan bersama; gunakan TLS dan jaringan tepercaya.
- **Perlindungan replay dan pembatasan percobaan tersedia di host.** Permintaan `sync` dengan `RequestId` dan payload identik dalam jendela 10 menit dikembalikan dari cache jawaban (dibatasi jumlah entri dan byte) tanpa efek samping ganda (cache diperiksa setelah autentikasi); host menggemakan `RequestId` pada respons dan klien menolak respons yang tidak cocok. Klien mengisi `IssuedAtUtc` dan host mewajibkan timestamp valid (menolak lebih tua dari 5 menit atau lebih dari 1 menit di masa depan). Pin sertifikat TLS baru dipelajari setelah host mengirim balasan terautentikasi dengan `RequestId` cocok dan `Ok=true`. Koneksi aktif dibatasi per server, ukuran frame dibatasi 16 MB, dan handshake TLS mengikuti timeout. Percobaan kode pasangan/token salah dibatasi per IP/perangkat dengan backoff eksponensial setelah 5 kegagalan. Idempotensi berbasis `sync_uuid` serta outbox/inbox tetap menjadi lapisan kedua. Untuk jaringan yang tidak tepercaya gunakan VPN/tunnel, batasi port host lewat firewall, aktifkan TLS (`sync.tls`, sertifikat self-signed yang dipin setelah balasan valid; rotasi sertifikat tersedia di halaman Sinkronisasi dan terminal perlu menghapus pin), dan rotasi kode pasangan bila terminal hilang atau diganti. Jangan membuka port LAN host ke internet.
- **Gift card memakai operasi delta idempoten untuk mutasi master dan refund.** Pembuatan, top up, penyesuaian, refund (void/retur), dan perubahan status gift card dari terminal dikirim sebagai operasi delta dengan UUID outbox; host menjumlahkan delta secara aditif, menolak saldo negatif/overflow dengan mencatat konflik, dan tidak menerapkan operasi yang sama dua kali. Katalog host tidak menimpa saldo lokal yang masih memiliki outbox gift card pending. Pembayaran gift card pada penjualan tetap diterapkan host melalui `Redeem`, sehingga dua terminal yang offline bersamaan dan memakai saldo yang sama dapat ditolak di host saat sinkronisasi (penjualan kedua perlu diselesaikan sesuai konflik). Di mode Terminal, pengaturan `sync.gift_card_require_online` (aktif secara bawaan) mewajibkan reservasi saldo di host sebelum pembayaran (`gift_card_reserve`, transaksi `reservasi:<id>`, kedaluwarsa otomatis 15 menit bila penjualan tidak disinkronkan), lalu penjualan tersinkron mengonsumsi reservasi tanpa memotong saldo dua kali; bila fitur online dinonaktifkan, risiko pemakaian ganda offline kembali. Retur/void penjualan terminal disinkronkan ke host sebagai operasi penyesuaian idempoten (status void, stok/batch, catatan retur, pembalikan poin/member spend/kasbon); pencatatan kas fisik dan refund tunai mengikuti aturan lokal masing-masing.
- **Kunci backup lokal dilindungi DPAPI; file ekspor mentah tetap mentah atau dapat dienkripsi kata sandi.** Salinan lokal `backup.key` di folder data dibungkus Windows DPAPI (`CurrentUser`) dan dibatasi ACL untuk pengguna aktif, sehingga menyalin folder data ke komputer/akun lain tidak cukup untuk membuka database. File `backup.key` yang dihasilkan **Ekspor Kunci Backup** tetap kunci mentah 32 byte agar portabel; opsi **Ekspor Kunci Backup (Terkunci Kata Sandi)** membungkus kunci dengan PBKDF2-SHA256 (200.000 iterasi) + AES-256-GCM dan meminta kata sandi minimal 8 karakter. File terenkripsi dapat dipulihkan langsung lewat aplikasi atau wizard installer (halaman kata sandi kunci backup, atau parameter `/RESTOREKEYPASSWORD` untuk senyap), atau didekripsi dengan `tools/Decrypt-BackupKey.ps1`. Kunci mentah hasil ekspor/dekripsi harus disimpan di media terenkripsi terpisah; kunci mentah dari versi lama tetap dibaca dan otomatis dimigrasikan ke DPAPI saat aplikasi dibuka.
- **Installer rilis saat ini belum ditandatangani secara digital (Authenticode).** Sertifikat code signing produksi belum tersedia. Manifest pembaruan `update.json` ditandatangani RSA-PSS dengan kunci rotasi baru (fingerprint SHA-256 `bddfc82ac1ad7a234bf70dcb7b284baf6c7ebeb90fa04e765a06ed67251db577`) dan diverifikasi aplikasi; checksum SHA256 installer dicantumkan di halaman rilis. Peringatan SmartScreen pada installer unsigned adalah perilaku yang diharapkan. Jika Anda dapat membantu penyediaan sertifikat code signing atau pengujian perangkat fisik, lihat ajakan kolaborasi di `README.md` dan buka issue publik dengan templat kolaborasi.
- **QRIS bersifat tampilan statis.** Tidak ada payment gateway; kasir memeriksa pembayaran secara manual. Aplikasi tidak memiliki server pusat maupun telemetri.
- **`backup.key` dipegang pengguna.** Kehilangan kunci ini membuat database dan backup tidak dapat dibuka; ini disengaja dan bukan celah yang bisa dipulihkan pembuat aplikasi.
- **Kunci privat tidak di-commit ke repositori.** Kunci privat pembaruan (`tools/UpdateKey/update-key.private.pem` atau path `HEEPOS_UPDATE_KEY`, diabaikan Git) dan reset PIN hanya ada di mesin build tepercaya; CI menolak keberadaan kunci privat pada berkas ter-track. `SupportTool`/`PosSupportTool` menolak folder kunci di dalam repo Git, menolak menimpa kunci lama, dan membatasi ACL kunci privat reset PIN ke pengguna saat ini (peringatan bila `icacls` gagal). Karena kunci pembaruan berada di folder kerja mesin build, jangan menyalin folder repo/arsip kerja ke lokasi bersama atau CI cache; simpan cadangan terenkripsi terpisah dan pertimbangkan memindahkannya ke secret store/removable terenkripsi. Aplikasi mendukung beberapa public key tertanam dan tanda tangan transisi `update.json.sig` + `update.json.sig2`; rotasi kunci bertahap dijelaskan di `docs/CODE-SIGNING.md` dan telah diselesaikan pada 1.18.0 (kunci baru menjadi satu-satunya public key tertanam; kunci lama sudah dipensiunkan).
- **Secret scanning GitHub.** Secret scanning dan push protection aktif untuk repo publik ini. Validity checks dan non-provider patterns memerlukan paket GitHub Secret Protection/GHAS dan tetap nonaktif pada akun/plan saat ini; jangan menganggap repo ini memindai pola rahasia non-provider secara otomatis. Sebagai pelengkap lokal, CI menjalankan `tools/CheckSecrets.ps1` yang menolak pola kunci/token umum (private key block, token GitHub/AWS/Slack/Stripe/Google/Azure/Telegram) dan nama berkas kunci/sertifikat pada file yang dilacak Git.

## Penanganan laporan

Laporan yang valid akan ditangani secara privat, diperbaiki pada rilis berikutnya bila memungkinkan, dan dicatat di `CHANGELOG.md` tanpa mengungkap detail yang membahayakan pengguna. Terima kasih atas kontribusinya.
