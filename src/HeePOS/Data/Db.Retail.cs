namespace HeePOS.Data;

public static partial class Db
{
    private const string Migration10 = """
        CREATE TABLE supplier_refund_receipts(id INTEGER PRIMARY KEY, invoice_id INTEGER NOT NULL REFERENCES supplier_invoices(id),
            amount INTEGER NOT NULL CHECK(amount>0), method TEXT NOT NULL, reference TEXT NOT NULL,
            created_at TEXT NOT NULL, shift_id INTEGER REFERENCES cash_shifts(id));
        CREATE INDEX ix_refund_receipts_invoice ON supplier_refund_receipts(invoice_id);
        CREATE TABLE operating_expenses(id INTEGER PRIMARY KEY, category TEXT NOT NULL, amount INTEGER NOT NULL CHECK(amount>0),
            method TEXT NOT NULL, reference TEXT NOT NULL, note TEXT NOT NULL, created_at TEXT NOT NULL,
            shift_id INTEGER REFERENCES cash_shifts(id));
        """;

    private const string Migration9 = """
        CREATE TABLE operators(id INTEGER PRIMARY KEY, username TEXT NOT NULL COLLATE NOCASE UNIQUE,
            name TEXT NOT NULL, role TEXT NOT NULL CHECK(role IN ('Pemilik','Kasir')),
            password TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 1,
            failures INTEGER NOT NULL DEFAULT 0, locked_until TEXT NOT NULL DEFAULT '');
        ALTER TABLE sales ADD COLUMN operator_id INTEGER REFERENCES operators(id);
        ALTER TABLE sales ADD COLUMN operator_name TEXT NOT NULL DEFAULT '';
        CREATE TABLE price_rules(id INTEGER PRIMARY KEY, product_id INTEGER NOT NULL REFERENCES products(id),
            unit_id INTEGER REFERENCES product_units(id), title TEXT NOT NULL,
            min_qty INTEGER NOT NULL CHECK(min_qty>0), price INTEGER NOT NULL CHECK(price>0),
            member_only INTEGER NOT NULL DEFAULT 0, starts TEXT NOT NULL, ends TEXT NOT NULL,
            active INTEGER NOT NULL DEFAULT 1, CHECK(ends>=starts));
        CREATE INDEX ix_price_rules_product ON price_rules(product_id,unit_id);
        """;
}
