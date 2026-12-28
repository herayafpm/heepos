using System.Diagnostics;
using System.IO;
using HeePOS.Infrastructure;
using HeePOS.Services;
using Microsoft.Data.Sqlite;

namespace HeePOS.Data;

public static partial class Db
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS products(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            barcode TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            category TEXT NOT NULL DEFAULT '',
            unit TEXT NOT NULL DEFAULT 'pcs',
            cost_price INTEGER NOT NULL DEFAULT 0,
            sell_price INTEGER NOT NULL DEFAULT 0,
            stock INTEGER NOT NULL DEFAULT 0,
            min_stock INTEGER NOT NULL DEFAULT 0,
            track_expiry INTEGER NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_products_name ON products(name);
        CREATE INDEX IF NOT EXISTS ix_products_active ON products(is_active);

        CREATE TABLE IF NOT EXISTS categories(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL UNIQUE
        );

        CREATE TABLE IF NOT EXISTS product_batches(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            product_id INTEGER NOT NULL REFERENCES products(id),
            expiry_date TEXT NULL,
            qty_remaining INTEGER NOT NULL,
            unit_cost INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_batches_product ON product_batches(product_id);

        CREATE TABLE IF NOT EXISTS stock_movements(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            product_id INTEGER NOT NULL REFERENCES products(id),
            qty_delta INTEGER NOT NULL,
            type TEXT NOT NULL,
            reference TEXT NOT NULL DEFAULT '',
            unit_cost INTEGER NOT NULL DEFAULT 0,
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_movements_product ON stock_movements(product_id);
        CREATE INDEX IF NOT EXISTS ix_movements_created ON stock_movements(created_at);

        CREATE TABLE IF NOT EXISTS sales(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            created_at TEXT NOT NULL,
            subtotal INTEGER NOT NULL,
            item_discount_total INTEGER NOT NULL,
            transaction_discount INTEGER NOT NULL,
            discount_label TEXT NOT NULL DEFAULT '',
            tax_rate TEXT NOT NULL DEFAULT '0',
            tax_included INTEGER NOT NULL DEFAULT 0,
            tax_amount INTEGER NOT NULL DEFAULT 0,
            total INTEGER NOT NULL,
            paid_amount INTEGER NOT NULL,
            change_amount INTEGER NOT NULL,
            payment_method TEXT NOT NULL,
            payment_detail TEXT NOT NULL DEFAULT '',
            cost_total INTEGER NOT NULL DEFAULT 0,
            status TEXT NOT NULL DEFAULT 'Completed',
            note TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_sales_created ON sales(created_at);
        CREATE INDEX IF NOT EXISTS ix_sales_status ON sales(status);

        CREATE TABLE IF NOT EXISTS sale_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_id INTEGER NOT NULL REFERENCES sales(id) ON DELETE CASCADE,
            product_id INTEGER NOT NULL,
            barcode TEXT NOT NULL,
            name TEXT NOT NULL,
            qty INTEGER NOT NULL,
            unit_price INTEGER NOT NULL,
            unit_cost INTEGER NOT NULL,
            discount_amount INTEGER NOT NULL,
            line_total INTEGER NOT NULL,
            returned_qty INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS ix_sale_items_sale ON sale_items(sale_id);

        CREATE TABLE IF NOT EXISTS sale_payments(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_id INTEGER NOT NULL REFERENCES sales(id) ON DELETE CASCADE,
            method TEXT NOT NULL,
            amount INTEGER NOT NULL,
            detail TEXT NOT NULL DEFAULT ''
        );

        CREATE TABLE IF NOT EXISTS sale_returns(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_id INTEGER NOT NULL REFERENCES sales(id),
            created_at TEXT NOT NULL,
            refund_amount INTEGER NOT NULL,
            restocked INTEGER NOT NULL,
            note TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_returns_sale ON sale_returns(sale_id);

        CREATE TABLE IF NOT EXISTS sale_return_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            return_id INTEGER NOT NULL REFERENCES sale_returns(id) ON DELETE CASCADE,
            sale_item_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            qty INTEGER NOT NULL,
            amount INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS settings(
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS audit_logs(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            action TEXT NOT NULL,
            detail TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        """;

    private const string Migration5 = """
        CREATE UNIQUE INDEX ux_cash_one_open ON cash_shifts(status) WHERE status='Open';
        """;

    private const string Migration4 = """
        CREATE TABLE sale_item_batches(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            sale_item_id INTEGER NOT NULL REFERENCES sale_items(id) ON DELETE CASCADE,
            batch_id INTEGER NOT NULL REFERENCES product_batches(id),
            qty INTEGER NOT NULL CHECK(qty > 0)
        );
        CREATE INDEX ix_sale_item_batches_item ON sale_item_batches(sale_item_id);
        UPDATE product_batches SET qty_remaining=MAX(0,qty_remaining);
        WITH balances AS (
            SELECT b.id,b.qty_remaining,p.stock,
                SUM(b.qty_remaining) OVER (PARTITION BY product_id ORDER BY expiry_date IS NULL,expiry_date,b.id)
                    - b.qty_remaining AS preceding
            FROM product_batches b JOIN products p ON p.id=b.product_id
        )
        UPDATE product_batches SET qty_remaining=(SELECT MIN(qty_remaining,MAX(0,stock-preceding))
            FROM balances WHERE balances.id=product_batches.id);
        INSERT INTO product_batches(product_id,expiry_date,qty_remaining,unit_cost,created_at)
        SELECT p.id,NULL,p.stock-COALESCE(SUM(b.qty_remaining),0),p.cost_price,p.updated_at
        FROM products p LEFT JOIN product_batches b ON b.product_id=p.id
        GROUP BY p.id HAVING p.stock>COALESCE(SUM(b.qty_remaining),0);
        """;

    private const string Migration3 = """
        CREATE TABLE member_sale_reversals(
            sale_id INTEGER PRIMARY KEY REFERENCES sales(id),
            earned_reversed INTEGER NOT NULL DEFAULT 0,
            redeemed_restored INTEGER NOT NULL DEFAULT 0,
            spend_reversed INTEGER NOT NULL DEFAULT 0
        );
        """;

    private const string Migration2 = """
        CREATE TABLE IF NOT EXISTS suppliers(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            phone TEXT NOT NULL DEFAULT '',
            address TEXT NOT NULL DEFAULT '',
            note TEXT NOT NULL DEFAULT '',
            is_active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ix_suppliers_name ON suppliers(name COLLATE NOCASE);

        CREATE TABLE IF NOT EXISTS purchase_orders(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            supplier_id INTEGER NOT NULL REFERENCES suppliers(id),
            status TEXT NOT NULL DEFAULT 'Draft',
            order_date TEXT NOT NULL,
            expected_date TEXT NULL,
            received_at TEXT NULL,
            note TEXT NOT NULL DEFAULT '',
            total INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_po_supplier ON purchase_orders(supplier_id);
        CREATE INDEX IF NOT EXISTS ix_po_status ON purchase_orders(status);

        CREATE TABLE IF NOT EXISTS purchase_order_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            purchase_order_id INTEGER NOT NULL REFERENCES purchase_orders(id) ON DELETE CASCADE,
            product_id INTEGER NOT NULL,
            barcode TEXT NOT NULL,
            name TEXT NOT NULL,
            qty INTEGER NOT NULL,
            unit_cost INTEGER NOT NULL,
            received_qty INTEGER NOT NULL DEFAULT 0,
            line_total INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_po_items_po ON purchase_order_items(purchase_order_id);

        CREATE TABLE IF NOT EXISTS members(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            phone TEXT NOT NULL DEFAULT '',
            email TEXT NOT NULL DEFAULT '',
            address TEXT NOT NULL DEFAULT '',
            points INTEGER NOT NULL DEFAULT 0,
            total_spend INTEGER NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_members_name ON members(name COLLATE NOCASE);
        CREATE INDEX IF NOT EXISTS ix_members_phone ON members(phone);

        CREATE TABLE IF NOT EXISTS stock_opnames(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            status TEXT NOT NULL DEFAULT 'Completed',
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            completed_at TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS stock_opname_items(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            stock_opname_id INTEGER NOT NULL REFERENCES stock_opnames(id) ON DELETE CASCADE,
            product_id INTEGER NOT NULL,
            barcode TEXT NOT NULL,
            name TEXT NOT NULL,
            system_stock INTEGER NOT NULL,
            physical_stock INTEGER NOT NULL,
            difference INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_so_items_so ON stock_opname_items(stock_opname_id);

        CREATE TABLE IF NOT EXISTS cash_shifts(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            opened_at TEXT NOT NULL,
            opened_by TEXT NOT NULL DEFAULT 'Pemilik',
            opening_cash INTEGER NOT NULL,
            closed_at TEXT NULL,
            closing_cash INTEGER NULL,
            expected_cash INTEGER NULL,
            difference INTEGER NULL,
            note TEXT NOT NULL DEFAULT '',
            status TEXT NOT NULL DEFAULT 'Open'
        );
        CREATE INDEX IF NOT EXISTS ix_cash_shifts_status ON cash_shifts(status);

        CREATE TABLE IF NOT EXISTS cash_movements(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            shift_id INTEGER NOT NULL REFERENCES cash_shifts(id) ON DELETE CASCADE,
            type TEXT NOT NULL,
            amount INTEGER NOT NULL,
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_cash_movements_shift ON cash_movements(shift_id);

        ALTER TABLE sales ADD COLUMN member_id INTEGER NULL REFERENCES members(id);
        ALTER TABLE sales ADD COLUMN member_name TEXT NOT NULL DEFAULT '';
        ALTER TABLE sales ADD COLUMN member_discount INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN points_earned INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN points_redeemed INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN shift_id INTEGER NULL REFERENCES cash_shifts(id);
        """;
}
