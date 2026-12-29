KUNCI PUBLIK BANTUAN RESET PIN

support-public.pem di folder ini adalah kunci publik yang tertanam di aplikasi.
File kunci privat (support-key.private.pem) TIDAK BOLEH disimpan di folder repo
atau di-commit. Simpan di luar repo, misalnya %APPDATA%\HeePOS\SupportKey, dan
batasi izin baca hanya untuk akun pembuat aplikasi.

Jangan pernah:
- membagikan kunci privat kepada pemilik toko atau pihak lain,
- menyertakannya dalam paket aplikasi,
- meng-commit-nya ke repository publik.

Cadangkan kunci privat di penyimpanan terenkripsi terpisah. Jika file ini hilang,
token bantuan reset PIN untuk instalasi yang sudah ada tidak dapat dibuat lagi.
