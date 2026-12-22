namespace HeePOS.Models;

public sealed class AuditLogEntry
{
    public long Id { get; init; }
    public string Action { get; init; } = "";
    public string Detail { get; init; } = "";
    public DateTime CreatedAt { get; init; }

    public string ActionLabel => Action switch
    {
        "pin.enabled" => "PIN diaktifkan",
        "pin.disabled" => "PIN dinonaktifkan",
        "pin.reset.totp" => "PIN direset (authenticator)",
        "pin.reset.support" => "PIN direset (token bantuan)",
        "pin.failed" => "PIN salah",
        "totp.changed" => "Authenticator diganti",
        "category.add" => "Kategori ditambah",
        "category.rename" => "Kategori diganti nama",
        "category.delete" => "Kategori dihapus",
        "product.active" => "Status produk diubah",
        "member.rules" => "Aturan poin member diubah",
        "member.active" => "Status member diubah",
        "supplier.active" => "Status pemasok diubah",
        "product.add" => "Produk ditambah",
        "product.update" => "Produk diubah",
        "product.import" => "Impor produk Excel",
        "stock.in" => "Stok masuk",
        "stock.adjust" => "Koreksi stok",
        "sale.completed" => "Penjualan disimpan",
        "cash.in" => "Kas masuk",
        "cash.out" => "Kas keluar",
        "pin.reset.support.completed" => "Pemulihan PIN selesai",
        "sale.void" => "Transaksi dibatalkan",
        "sale.return" => "Retur transaksi",
        "supplier.add" => "Pemasok ditambah",
        "supplier.update" => "Pemasok diubah",
        "po.add" => "Purchase order dibuat",
        "po.update" => "Purchase order diubah",
        "po.status" => "Status PO diubah",
        "po.receive" => "Barang PO diterima",
        "opname.commit" => "Stok opname disimpan",
        "member.add" => "Member ditambah",
        "member.update" => "Member diubah",
        "cash.open" => "Kas dibuka",
        "cash.close" => "Kas ditutup",
        "backup.success" => "Backup berhasil",
        "backup.failed" => "Backup gagal",
        "restore.success" => "Data dipulihkan",
        "settings.saved" => "Pengaturan disimpan",
        "operator.login" => "Operator masuk",
        "operator.logout" => "Operator keluar",
        "operator.idle.lock" => "Sesi dikunci otomatis",
        "operator.failed" => "Login operator gagal",
        "operator.approval" => "Persetujuan operator",
        "operator.save" => "Akun operator disimpan",
        _ => Action
    };
}
