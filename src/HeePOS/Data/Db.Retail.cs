namespace HeePOS.Data;

public static partial class Db
{
    // Tombol produk cepat, produk tanpa stok (jasa), dan pembulatan tunai.
    // Trigger menjaga agar produk jasa tidak pernah memiliki persediaan dari jalur mana pun.
    private const string Migration14 = """
        ALTER TABLE products ADD COLUMN is_favorite INTEGER NOT NULL DEFAULT 0 CHECK(is_favorite IN (0,1));
        ALTER TABLE products ADD COLUMN is_stockless INTEGER NOT NULL DEFAULT 0 CHECK(is_stockless IN (0,1));
        ALTER TABLE sale_items ADD COLUMN is_stockless INTEGER NOT NULL DEFAULT 0 CHECK(is_stockless IN (0,1));
        ALTER TABLE sales ADD COLUMN rounding INTEGER NOT NULL DEFAULT 0 CHECK(rounding>=0);
        CREATE TRIGGER product_stockless_insert BEFORE INSERT ON products
        WHEN NEW.is_stockless=1 AND NEW.stock<>0
        BEGIN SELECT RAISE(ABORT,'Produk jasa (tanpa stok) tidak memiliki persediaan.'); END;
        CREATE TRIGGER product_stockless_update BEFORE UPDATE OF stock,is_stockless ON products
        WHEN NEW.is_stockless=1 AND NEW.stock<>0
        BEGIN SELECT RAISE(ABORT,'Produk jasa (tanpa stok) tidak memiliki persediaan. Kosongkan stok lebih dulu.'); END;
        """;

    // Kasbon pelanggan: saldo = SUM(amount); positif berarti member berutang ke toko.
    private const string Migration13 = """
        ALTER TABLE members ADD COLUMN credit_limit INTEGER NOT NULL DEFAULT 0 CHECK(credit_limit>=0);
        CREATE TABLE member_credit_entries(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            member_id INTEGER NOT NULL REFERENCES members(id),
            kind TEXT NOT NULL CHECK(kind IN ('Kasbon','Pembayaran','Retur','Pembatalan','Koreksi')),
            amount INTEGER NOT NULL CHECK(amount<>0),
            sale_id INTEGER REFERENCES sales(id),
            method TEXT NOT NULL DEFAULT '',
            reference TEXT NOT NULL DEFAULT '',
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            shift_id INTEGER REFERENCES cash_shifts(id),
            operator_name TEXT NOT NULL DEFAULT '');
        CREATE INDEX ix_member_credit_member ON member_credit_entries(member_id,id DESC);
        CREATE INDEX ix_member_credit_sale ON member_credit_entries(sale_id);
        """;

    private const string Migration12 = """
        ALTER TABLE products ADD COLUMN scale_plu TEXT NULL;
        CREATE UNIQUE INDEX ix_products_scale_plu ON products(scale_plu)
            WHERE scale_plu IS NOT NULL AND scale_plu <> '';
        """;

    private const string Migration11 = """
        CREATE TABLE expense_cancellations(
            id INTEGER PRIMARY KEY, expense_id INTEGER NOT NULL UNIQUE REFERENCES operating_expenses(id),
            reason TEXT NOT NULL, reference TEXT NOT NULL, created_at TEXT NOT NULL,
            shift_id INTEGER REFERENCES cash_shifts(id), operator_name TEXT NOT NULL);
        CREATE INDEX ix_expense_cancellations_created ON expense_cancellations(created_at);
        CREATE INDEX ix_operating_expenses_created ON operating_expenses(created_at);
        CREATE TABLE stock_losses(
            id INTEGER PRIMARY KEY, product_id INTEGER NOT NULL REFERENCES products(id),
            batch_id INTEGER NOT NULL REFERENCES product_batches(id),
            product_name TEXT NOT NULL, barcode TEXT NOT NULL, unit TEXT NOT NULL, expiry_date TEXT,
            qty INTEGER NOT NULL CHECK(qty>0), unit_cost INTEGER NOT NULL CHECK(unit_cost>=0),
            total_cost INTEGER NOT NULL CHECK(total_cost>=0), kind TEXT NOT NULL CHECK(kind IN ('Rusak','Hilang','Kedaluwarsa')),
            reason TEXT NOT NULL, created_at TEXT NOT NULL, operator_name TEXT NOT NULL);
        CREATE INDEX ix_stock_losses_created ON stock_losses(created_at,id);
        CREATE INDEX ix_stock_losses_product ON stock_losses(product_id,id);
        CREATE INDEX ix_po_items_product ON purchase_order_items(product_id);
        """;

    private const string Migration10 = """
        CREATE TABLE supplier_refund_receipts(id INTEGER PRIMARY KEY, invoice_id INTEGER NOT NULL REFERENCES supplier_invoices(id),
            amount INTEGER NOT NULL CHECK(amount>0), method TEXT NOT NULL, reference TEXT NOT NULL,
            created_at TEXT NOT NULL, shift_id INTEGER REFERENCES cash_shifts(id));
        CREATE INDEX ix_refund_receipts_invoice ON supplier_refund_receipts(invoice_id);
        CREATE TABLE operating_expenses(id INTEGER PRIMARY KEY, category TEXT NOT NULL, amount INTEGER NOT NULL CHECK(amount>0),
            method TEXT NOT NULL, reference TEXT NOT NULL, note TEXT NOT NULL, created_at TEXT NOT NULL,
            shift_id INTEGER REFERENCES cash_shifts(id));
        """;

    // Peran Admin. Pemilik hanya satu: yang aktif dan paling awal; pemilik lain menjadi Admin.
    private const string Migration15 = """
        CREATE TABLE operators_new(id INTEGER PRIMARY KEY, username TEXT NOT NULL COLLATE NOCASE UNIQUE,
            name TEXT NOT NULL, role TEXT NOT NULL CHECK(role IN ('Pemilik','Admin','Kasir')),
            password TEXT NOT NULL, active INTEGER NOT NULL DEFAULT 1,
            failures INTEGER NOT NULL DEFAULT 0, locked_until TEXT NOT NULL DEFAULT '');
        INSERT INTO operators_new(id,username,name,role,password,active,failures,locked_until)
        SELECT id,username,name,
            CASE WHEN role='Pemilik' AND id<>(SELECT id FROM operators WHERE role='Pemilik' ORDER BY active DESC,id LIMIT 1)
                THEN 'Admin' ELSE role END,
            password,active,failures,locked_until FROM operators;
        DROP TABLE operators;
        ALTER TABLE operators_new RENAME TO operators;
        CREATE UNIQUE INDEX ux_operators_owner ON operators(role) WHERE role='Pemilik';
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
