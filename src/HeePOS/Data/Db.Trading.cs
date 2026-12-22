namespace HeePOS.Data;

public static partial class Db
{
    // Percepat katalog berhalaman dan daftar produk lengkap: urutan nama tanpa
    // membedakan huruf besar/kecil kini dapat dipenuhi langsung oleh indeks.
    private const string Migration17 = """
        CREATE INDEX IF NOT EXISTS ix_products_catalog ON products(name COLLATE NOCASE, id);
        CREATE INDEX IF NOT EXISTS ix_products_active_catalog ON products(is_active, name COLLATE NOCASE, id);
        """;

    private const string Migration16 = """
        CREATE TABLE cart_draft(
            id INTEGER PRIMARY KEY CHECK(id=1),
            payload TEXT NOT NULL, updated_at TEXT NOT NULL
        );
        """;

    private const string Migration8 = """
        CREATE TABLE held_carts(
            id INTEGER PRIMARY KEY AUTOINCREMENT, label TEXT NOT NULL,
            payload TEXT NOT NULL, revision INTEGER NOT NULL DEFAULT 1,
            updated_at TEXT NOT NULL
        );
        CREATE TABLE product_units(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            product_id INTEGER NOT NULL REFERENCES products(id),
            name TEXT NOT NULL, barcode TEXT NOT NULL DEFAULT '',
            factor INTEGER NOT NULL CHECK(factor>0),
            sell_price INTEGER NOT NULL CHECK(sell_price>=0),
            is_active INTEGER NOT NULL DEFAULT 1,
            UNIQUE(product_id,name)
        );
        CREATE TRIGGER product_base_unit_update BEFORE UPDATE OF unit ON products
        WHEN OLD.unit<>NEW.unit AND (OLD.stock<>0 OR EXISTS(SELECT 1 FROM product_units WHERE product_id=OLD.id)
            OR EXISTS(SELECT 1 FROM sale_items WHERE product_id=OLD.id)
            OR EXISTS(SELECT 1 FROM purchase_order_items WHERE product_id=OLD.id)
            OR EXISTS(SELECT 1 FROM stock_movements WHERE product_id=OLD.id))
        BEGIN SELECT RAISE(ABORT,'Satuan dasar produk yang sudah dipakai tidak dapat diubah. Tambahkan satuan konversi.'); END;
        CREATE UNIQUE INDEX ux_unit_name ON product_units(product_id,lower(name));
        CREATE UNIQUE INDEX ux_unit_barcode ON product_units(barcode) WHERE barcode<>'';
        CREATE TRIGGER unit_barcode_insert BEFORE INSERT ON product_units
        WHEN NEW.barcode<>'' AND EXISTS(SELECT 1 FROM products WHERE barcode=NEW.barcode)
        BEGIN SELECT RAISE(ABORT,'Barcode sudah dipakai produk dasar.'); END;
        CREATE TRIGGER unit_barcode_update BEFORE UPDATE OF barcode ON product_units
        WHEN NEW.barcode<>'' AND EXISTS(SELECT 1 FROM products WHERE barcode=NEW.barcode)
        BEGIN SELECT RAISE(ABORT,'Barcode sudah dipakai produk dasar.'); END;
        CREATE TRIGGER product_barcode_insert BEFORE INSERT ON products
        WHEN EXISTS(SELECT 1 FROM product_units WHERE barcode=NEW.barcode)
        BEGIN SELECT RAISE(ABORT,'Barcode sudah dipakai satuan tambahan.'); END;
        CREATE TRIGGER product_barcode_update BEFORE UPDATE OF barcode ON products
        WHEN EXISTS(SELECT 1 FROM product_units WHERE barcode=NEW.barcode)
        BEGIN SELECT RAISE(ABORT,'Barcode sudah dipakai satuan tambahan.'); END;
        ALTER TABLE sale_items ADD COLUMN unit_id INTEGER NULL REFERENCES product_units(id);
        ALTER TABLE sale_items ADD COLUMN unit_name TEXT NOT NULL DEFAULT '';
        ALTER TABLE sale_items ADD COLUMN unit_factor INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE purchase_order_items ADD COLUMN unit_id INTEGER NULL REFERENCES product_units(id);
        ALTER TABLE purchase_order_items ADD COLUMN unit_name TEXT NOT NULL DEFAULT '';
        ALTER TABLE purchase_order_items ADD COLUMN unit_factor INTEGER NOT NULL DEFAULT 1;
        UPDATE sale_items SET unit_name=COALESCE((SELECT unit FROM products WHERE id=product_id),'pcs');
        UPDATE purchase_order_items SET unit_name=COALESCE((SELECT unit FROM products WHERE id=product_id),'pcs');
        CREATE TABLE supplier_invoices(
            id INTEGER PRIMARY KEY AUTOINCREMENT, number TEXT NOT NULL UNIQUE,
            supplier_id INTEGER NOT NULL REFERENCES suppliers(id),
            purchase_order_id INTEGER NULL REFERENCES purchase_orders(id),
            supplier_reference TEXT NOT NULL DEFAULT '',
            invoice_date TEXT NOT NULL, due_date TEXT NOT NULL,
            total INTEGER NOT NULL CHECK(total>=0), note TEXT NOT NULL DEFAULT ''
        );
        CREATE UNIQUE INDEX ux_supplier_invoice_reference ON supplier_invoices(supplier_id,supplier_reference)
            WHERE supplier_reference<>'';
        CREATE TABLE purchase_receipt_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            invoice_id INTEGER NOT NULL REFERENCES supplier_invoices(id),
            po_item_id INTEGER NOT NULL REFERENCES purchase_order_items(id),
            batch_id INTEGER NOT NULL REFERENCES product_batches(id),
            qty INTEGER NOT NULL CHECK(qty>0), unit_cost INTEGER NOT NULL CHECK(unit_cost>=0)
        );
        CREATE TABLE supplier_payments(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            invoice_id INTEGER NOT NULL REFERENCES supplier_invoices(id),
            amount INTEGER NOT NULL CHECK(amount>0), method TEXT NOT NULL,
            reference TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL,
            shift_id INTEGER NULL REFERENCES cash_shifts(id)
        );
        CREATE TABLE supplier_returns(
            id INTEGER PRIMARY KEY AUTOINCREMENT, number TEXT NOT NULL UNIQUE,
            invoice_id INTEGER NOT NULL REFERENCES supplier_invoices(id),
            total INTEGER NOT NULL CHECK(total>=0),
            refund_amount INTEGER NOT NULL CHECK(refund_amount>=0),
            refund_method TEXT NOT NULL DEFAULT '', note TEXT NOT NULL,
            created_at TEXT NOT NULL, shift_id INTEGER NULL REFERENCES cash_shifts(id)
        );
        CREATE TABLE supplier_return_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            return_id INTEGER NOT NULL REFERENCES supplier_returns(id),
            receipt_item_id INTEGER NOT NULL REFERENCES purchase_receipt_items(id),
            qty INTEGER NOT NULL CHECK(qty>0), amount INTEGER NOT NULL CHECK(amount>=0)
        );
        CREATE INDEX ix_supplier_invoices ON supplier_invoices(supplier_id,id DESC);
        CREATE INDEX ix_supplier_payments ON supplier_payments(invoice_id,id);
        CREATE INDEX ix_supplier_returns ON supplier_returns(invoice_id,id);
        CREATE INDEX ix_supplier_return_items ON supplier_return_items(receipt_item_id);
        """;
}
