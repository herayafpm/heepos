namespace HeePOS.Data;

public static partial class Db
{
    // Skema 18: fondasi sinkronisasi lokal/LAN, voucher/gift card/tier member,
    // stok multi-lokasi + pemasok produk, markdown kedaluwarsa, dan hitung pecahan kas.
    private const string Migration18 = """
        CREATE TABLE sync_devices(
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL DEFAULT '',
            role TEXT NOT NULL DEFAULT 'standalone',
            last_seen_at TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE TABLE sync_change_log(
            seq INTEGER PRIMARY KEY AUTOINCREMENT,
            entity TEXT NOT NULL,
            entity_uuid TEXT NOT NULL,
            operation TEXT NOT NULL CHECK(operation IN ('upsert','delete')),
            payload TEXT NOT NULL DEFAULT '{}',
            device_id TEXT NOT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_sync_change_seq ON sync_change_log(seq);
        CREATE INDEX ix_sync_change_entity ON sync_change_log(entity, entity_uuid);
        CREATE TABLE sync_tombstones(
            entity TEXT NOT NULL,
            entity_uuid TEXT NOT NULL,
            device_id TEXT NOT NULL,
            deleted_at TEXT NOT NULL,
            PRIMARY KEY(entity, entity_uuid)
        );
        CREATE TABLE sync_outbox(
            seq INTEGER PRIMARY KEY AUTOINCREMENT,
            operation_uuid TEXT NOT NULL UNIQUE,
            entity TEXT NOT NULL,
            entity_uuid TEXT NOT NULL,
            operation TEXT NOT NULL DEFAULT 'upsert',
            payload TEXT NOT NULL DEFAULT '',
            device_id TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            status TEXT NOT NULL DEFAULT 'pending',
            attempts INTEGER NOT NULL DEFAULT 0,
            last_error TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX ix_sync_outbox_status ON sync_outbox(status, seq);
        CREATE TABLE sync_inbox(
            operation_uuid TEXT PRIMARY KEY,
            device_id TEXT NOT NULL DEFAULT '',
            applied_at TEXT NOT NULL
        );
        CREATE TABLE sync_paired_devices(
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL DEFAULT '',
            token_hash TEXT NOT NULL,
            paired_at TEXT NOT NULL,
            last_seen_at TEXT NOT NULL DEFAULT '',
            active INTEGER NOT NULL DEFAULT 1
        );

        CREATE TABLE vouchers(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL COLLATE NOCASE UNIQUE,
            name TEXT NOT NULL,
            kind TEXT NOT NULL CHECK(kind IN ('nominal','percent')),
            value INTEGER NOT NULL CHECK(value>0),
            min_purchase INTEGER NOT NULL DEFAULT 0 CHECK(min_purchase>=0),
            max_discount INTEGER NOT NULL DEFAULT 0 CHECK(max_discount>=0),
            starts_at TEXT NOT NULL,
            ends_at TEXT NOT NULL,
            active INTEGER NOT NULL DEFAULT 1,
            usage_limit INTEGER NOT NULL DEFAULT 0 CHECK(usage_limit>=0),
            used_count INTEGER NOT NULL DEFAULT 0 CHECK(used_count>=0),
            member_only INTEGER NOT NULL DEFAULT 0,
            sync_uuid TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            CHECK(ends_at>=starts_at)
        );
        CREATE TABLE voucher_redemptions(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            voucher_id INTEGER NOT NULL REFERENCES vouchers(id),
            sale_id INTEGER REFERENCES sales(id),
            member_id INTEGER REFERENCES members(id),
            code TEXT NOT NULL,
            amount INTEGER NOT NULL CHECK(amount>0),
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_voucher_redemptions_voucher ON voucher_redemptions(voucher_id, id DESC);
        CREATE TABLE member_tiers(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL UNIQUE,
            min_spend INTEGER NOT NULL CHECK(min_spend>=0),
            discount_percent INTEGER NOT NULL DEFAULT 0 CHECK(discount_percent BETWEEN 0 AND 100),
            point_multiplier INTEGER NOT NULL DEFAULT 10 CHECK(point_multiplier>=10),
            created_at TEXT NOT NULL
        );
        INSERT INTO member_tiers(name,min_spend,discount_percent,point_multiplier,created_at) VALUES
            ('Reguler',0,0,10,strftime('%Y-%m-%dT%H:%M:%f','now','localtime')),
            ('Silver',1000000,2,11,strftime('%Y-%m-%dT%H:%M:%f','now','localtime')),
            ('Gold',5000000,5,12,strftime('%Y-%m-%dT%H:%M:%f','now','localtime')),
            ('Platinum',15000000,8,15,strftime('%Y-%m-%dT%H:%M:%f','now','localtime'));

        CREATE TABLE gift_cards(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL COLLATE NOCASE UNIQUE,
            initial_balance INTEGER NOT NULL CHECK(initial_balance>=0),
            balance INTEGER NOT NULL CHECK(balance>=0),
            active INTEGER NOT NULL DEFAULT 1,
            expires_at TEXT NULL,
            sync_uuid TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE TABLE gift_card_transactions(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            gift_card_id INTEGER NOT NULL REFERENCES gift_cards(id),
            sale_id INTEGER REFERENCES sales(id),
            amount INTEGER NOT NULL CHECK(amount<>0),
            kind TEXT NOT NULL CHECK(kind IN ('topup','redeem','refund','adjust')),
            note TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_gift_card_transactions_card ON gift_card_transactions(gift_card_id, id DESC);

        CREATE TABLE stock_locations(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL COLLATE NOCASE UNIQUE,
            name TEXT NOT NULL,
            is_default INTEGER NOT NULL DEFAULT 0,
            active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL
        );
        CREATE UNIQUE INDEX ux_stock_locations_default ON stock_locations(is_default) WHERE is_default=1;
        INSERT INTO stock_locations(code,name,is_default,active,created_at)
            VALUES('UTAMA','Toko Utama',1,1,strftime('%Y-%m-%dT%H:%M:%f','now','localtime'));
        CREATE TABLE product_stock(
            product_id INTEGER NOT NULL REFERENCES products(id) ON DELETE CASCADE,
            location_id INTEGER NOT NULL REFERENCES stock_locations(id) ON DELETE CASCADE,
            stock INTEGER NOT NULL DEFAULT 0,
            min_stock INTEGER NOT NULL DEFAULT 0,
            updated_at TEXT NOT NULL,
            PRIMARY KEY(product_id, location_id)
        );
        CREATE INDEX ix_product_stock_location ON product_stock(location_id, product_id);
        INSERT INTO product_stock(product_id,location_id,stock,min_stock,updated_at)
            SELECT p.id, l.id, p.stock, p.min_stock, p.updated_at
            FROM products p JOIN stock_locations l ON l.is_default=1;
        CREATE TRIGGER products_stock_location_insert AFTER INSERT ON products
        BEGIN
            INSERT OR IGNORE INTO product_stock(product_id,location_id,stock,min_stock,updated_at)
            SELECT NEW.id, id, NEW.stock, 0, NEW.updated_at FROM stock_locations WHERE is_default=1;
        END;
        CREATE TRIGGER products_stock_location_update AFTER UPDATE OF stock ON products
        BEGIN
            UPDATE product_stock SET stock=NEW.stock, updated_at=NEW.updated_at
            WHERE product_id=NEW.id AND location_id=(SELECT id FROM stock_locations WHERE is_default=1);
        END;
        ALTER TABLE stock_movements ADD COLUMN location_id INTEGER NULL REFERENCES stock_locations(id);
        CREATE TABLE stock_transfers(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL,
            product_id INTEGER NOT NULL REFERENCES products(id),
            from_location_id INTEGER NOT NULL REFERENCES stock_locations(id),
            to_location_id INTEGER NOT NULL REFERENCES stock_locations(id),
            qty INTEGER NOT NULL CHECK(qty>0),
            unit_cost INTEGER NOT NULL DEFAULT 0 CHECK(unit_cost>=0),
            note TEXT NOT NULL DEFAULT '',
            operator_name TEXT NOT NULL DEFAULT '',
            sync_uuid TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            CHECK(from_location_id<>to_location_id)
        );
        CREATE INDEX ix_stock_transfers_number ON stock_transfers(number);
        CREATE INDEX ix_stock_transfers_product ON stock_transfers(product_id, id DESC);

        CREATE TABLE supplier_products(
            product_id INTEGER NOT NULL REFERENCES products(id) ON DELETE CASCADE,
            supplier_id INTEGER NOT NULL REFERENCES suppliers(id) ON DELETE CASCADE,
            supplier_sku TEXT NOT NULL DEFAULT '',
            last_cost INTEGER NOT NULL DEFAULT 0 CHECK(last_cost>=0),
            lead_days INTEGER NOT NULL DEFAULT 0 CHECK(lead_days>=0),
            preferred INTEGER NOT NULL DEFAULT 0,
            note TEXT NOT NULL DEFAULT '',
            updated_at TEXT NOT NULL,
            PRIMARY KEY(product_id, supplier_id)
        );
        CREATE INDEX ix_supplier_products_supplier ON supplier_products(supplier_id, product_id);

        CREATE TABLE markdown_rules(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            days_before INTEGER NOT NULL CHECK(days_before BETWEEN 1 AND 365),
            discount_percent INTEGER NOT NULL CHECK(discount_percent BETWEEN 1 AND 90),
            active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL
        );
        INSERT INTO markdown_rules(name,days_before,discount_percent,active,created_at) VALUES
            ('Kedaluwarsa H-3',3,10,1,strftime('%Y-%m-%dT%H:%M:%f','now','localtime')),
            ('Kedaluwarsa H-1',1,25,1,strftime('%Y-%m-%dT%H:%M:%f','now','localtime'));

        ALTER TABLE price_rules ADD COLUMN source_key TEXT NOT NULL DEFAULT '';
        CREATE UNIQUE INDEX ux_price_rules_source ON price_rules(source_key) WHERE source_key<>'';

        CREATE TABLE cash_denominations(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            value INTEGER NOT NULL UNIQUE CHECK(value>0),
            kind TEXT NOT NULL CHECK(kind IN ('coin','note')),
            label TEXT NOT NULL,
            sort_order INTEGER NOT NULL DEFAULT 0,
            active INTEGER NOT NULL DEFAULT 1
        );
        INSERT INTO cash_denominations(value,kind,label,sort_order,active) VALUES
            (100000,'note','Rp100.000',1,1),(50000,'note','Rp50.000',2,1),
            (20000,'note','Rp20.000',3,1),(10000,'note','Rp10.000',4,1),
            (5000,'note','Rp5.000',5,1),(2000,'note','Rp2.000',6,1),
            (1000,'coin','Rp1.000',7,1),(500,'coin','Rp500',8,1),
            (200,'coin','Rp200',9,1),(100,'coin','Rp100',10,1);
        CREATE TABLE cash_counts(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            shift_id INTEGER NOT NULL REFERENCES cash_shifts(id) ON DELETE CASCADE,
            kind TEXT NOT NULL CHECK(kind IN ('open','close','handover')),
            denominations_json TEXT NOT NULL,
            total INTEGER NOT NULL CHECK(total>=0),
            expected INTEGER NULL,
            difference INTEGER NULL,
            blind INTEGER NOT NULL DEFAULT 0,
            counted_by TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_cash_counts_shift ON cash_counts(shift_id, id DESC);
        ALTER TABLE cash_shifts ADD COLUMN closed_by TEXT NOT NULL DEFAULT '';
        ALTER TABLE cash_shifts ADD COLUMN handover_from TEXT NOT NULL DEFAULT '';
        ALTER TABLE cash_shifts ADD COLUMN handover_to TEXT NOT NULL DEFAULT '';
        ALTER TABLE cash_shifts ADD COLUMN handover_at TEXT NULL;
        ALTER TABLE cash_shifts ADD COLUMN handover_note TEXT NOT NULL DEFAULT '';

        ALTER TABLE sales ADD COLUMN voucher_code TEXT NOT NULL DEFAULT '';
        ALTER TABLE sales ADD COLUMN voucher_discount INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN gift_card_amount INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN gift_card_code TEXT NOT NULL DEFAULT '';
        ALTER TABLE sales ADD COLUMN tier_discount INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        ALTER TABLE products ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        ALTER TABLE members ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        ALTER TABLE suppliers ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        ALTER TABLE purchase_orders ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        ALTER TABLE cash_shifts ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';

        UPDATE products SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        UPDATE members SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        UPDATE suppliers SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        UPDATE purchase_orders SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        UPDATE sales SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        UPDATE cash_shifts SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        CREATE UNIQUE INDEX ux_products_sync_uuid ON products(sync_uuid) WHERE sync_uuid<>'';
        CREATE UNIQUE INDEX ux_members_sync_uuid ON members(sync_uuid) WHERE sync_uuid<>'';
        CREATE UNIQUE INDEX ux_suppliers_sync_uuid ON suppliers(sync_uuid) WHERE sync_uuid<>'';
        CREATE UNIQUE INDEX ux_purchase_orders_sync_uuid ON purchase_orders(sync_uuid) WHERE sync_uuid<>'';
        CREATE UNIQUE INDEX ux_sales_sync_uuid ON sales(sync_uuid) WHERE sync_uuid<>'';
        CREATE UNIQUE INDEX ux_cash_shifts_sync_uuid ON cash_shifts(sync_uuid) WHERE sync_uuid<>'';

        CREATE TRIGGER sales_sync_outbox AFTER INSERT ON sales
        WHEN NEW.sync_uuid <> '' AND COALESCE((SELECT value FROM settings WHERE key='sync.mode'),'standalone')='terminal'
        BEGIN
            INSERT INTO sync_outbox(operation_uuid, entity, entity_uuid, operation, payload, device_id, created_at)
            VALUES(
                lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))),
                'sale', NEW.sync_uuid, 'upsert', CAST(NEW.id AS TEXT),
                COALESCE((SELECT value FROM settings WHERE key='sync.device_id'),'local'), NEW.created_at);
        END;
        """;

    // Skema 19: promo bundle/BXGY, tipe lokasi (outlet/gudang), sinkronisasi shift kas
    // per perangkat, dan dukungan transfer/produk dari terminal.
    private const string Migration19 = """
        ALTER TABLE cash_shifts ADD COLUMN origin_device_id TEXT NOT NULL DEFAULT '';
        DROP INDEX ux_cash_one_open;
        CREATE UNIQUE INDEX ux_cash_one_open ON cash_shifts(status, origin_device_id) WHERE status='Open';
        CREATE UNIQUE INDEX ux_stock_transfers_sync_uuid ON stock_transfers(sync_uuid) WHERE sync_uuid<>'';
        ALTER TABLE stock_locations ADD COLUMN kind TEXT NOT NULL DEFAULT 'outlet' CHECK(kind IN ('outlet','gudang'));
        ALTER TABLE sales ADD COLUMN promo_discount INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE sales ADD COLUMN promo_label TEXT NOT NULL DEFAULT '';

        CREATE TABLE bundle_promos(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            buy_product_id INTEGER NOT NULL REFERENCES products(id) ON DELETE CASCADE,
            buy_qty INTEGER NOT NULL CHECK(buy_qty>0),
            free_product_id INTEGER NOT NULL REFERENCES products(id) ON DELETE CASCADE,
            free_qty INTEGER NOT NULL CHECK(free_qty>0),
            discount_percent INTEGER NOT NULL DEFAULT 100 CHECK(discount_percent BETWEEN 1 AND 100),
            starts_at TEXT NOT NULL,
            ends_at TEXT NOT NULL,
            active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            CHECK(ends_at>=starts_at)
        );
        CREATE INDEX ix_bundle_promos_active ON bundle_promos(active, starts_at, ends_at);

        CREATE TRIGGER cash_shifts_sync_insert AFTER INSERT ON cash_shifts
        WHEN NEW.sync_uuid <> '' AND COALESCE((SELECT value FROM settings WHERE key='sync.mode'),'standalone')='terminal'
        BEGIN
            INSERT INTO sync_outbox(operation_uuid, entity, entity_uuid, operation, payload, device_id, created_at)
            VALUES(
                lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))),
                'shift', NEW.sync_uuid, 'upsert', CAST(NEW.id AS TEXT),
                COALESCE((SELECT value FROM settings WHERE key='sync.device_id'),'local'), COALESCE(NEW.opened_at, ''));
        END;
        CREATE TRIGGER cash_shifts_sync_update AFTER UPDATE ON cash_shifts
        WHEN NEW.sync_uuid <> '' AND COALESCE((SELECT value FROM settings WHERE key='sync.mode'),'standalone')='terminal'
             AND (OLD.status<>NEW.status OR OLD.closing_cash IS NOT NEW.closing_cash OR OLD.handover_at IS NOT NEW.handover_at OR OLD.note<>NEW.note)
        BEGIN
            INSERT INTO sync_outbox(operation_uuid, entity, entity_uuid, operation, payload, device_id, created_at)
            VALUES(
                lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))),
                'shift', NEW.sync_uuid, 'upsert', CAST(NEW.id AS TEXT),
                COALESCE((SELECT value FROM settings WHERE key='sync.device_id'),'local'), COALESCE(NEW.closed_at, NEW.opened_at, ''));
        END;
        CREATE TRIGGER cash_movements_sync AFTER INSERT ON cash_movements
        WHEN COALESCE((SELECT value FROM settings WHERE key='sync.mode'),'standalone')='terminal'
        BEGIN
            INSERT INTO sync_outbox(operation_uuid, entity, entity_uuid, operation, payload, device_id, created_at)
            SELECT
                lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))),
                'shift', s.sync_uuid, 'upsert', CAST(NEW.shift_id AS TEXT),
                COALESCE((SELECT value FROM settings WHERE key='sync.device_id'),'local'), NEW.created_at
            FROM cash_shifts s WHERE s.id=NEW.shift_id AND s.sync_uuid<>'';
        END;
        """;

    // Skema 20: multi-outlet (atribusi penjualan/kas/biaya/PO per outlet) dan
    // dukungan sinkronisasi master (member/voucher/gift card) serta pembelian dari terminal.
    private const string Migration20 = """
        CREATE TABLE outlets(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL COLLATE NOCASE UNIQUE,
            name TEXT NOT NULL,
            address TEXT NOT NULL DEFAULT '',
            phone TEXT NOT NULL DEFAULT '',
            is_default INTEGER NOT NULL DEFAULT 0,
            active INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL
        );
        CREATE UNIQUE INDEX ux_outlets_default ON outlets(is_default) WHERE is_default=1;
        INSERT INTO outlets(code,name,address,phone,is_default,active,created_at)
        SELECT 'PUSAT',
               COALESCE(NULLIF((SELECT value FROM settings WHERE key='store.name'),''),'Toko Utama'),
               COALESCE((SELECT value FROM settings WHERE key='store.address'),''),
               COALESCE((SELECT value FROM settings WHERE key='store.phone'),''),
               1,1,strftime('%Y-%m-%dT%H:%M:%f','now','localtime');
        ALTER TABLE sales ADD COLUMN outlet_id INTEGER NULL REFERENCES outlets(id);
        ALTER TABLE cash_shifts ADD COLUMN outlet_id INTEGER NULL REFERENCES outlets(id);
        ALTER TABLE operating_expenses ADD COLUMN outlet_id INTEGER NULL REFERENCES outlets(id);
        ALTER TABLE purchase_orders ADD COLUMN outlet_id INTEGER NULL REFERENCES outlets(id);
        UPDATE sales SET outlet_id=(SELECT id FROM outlets WHERE is_default=1) WHERE outlet_id IS NULL;
        UPDATE cash_shifts SET outlet_id=(SELECT id FROM outlets WHERE is_default=1) WHERE outlet_id IS NULL;
        UPDATE operating_expenses SET outlet_id=(SELECT id FROM outlets WHERE is_default=1) WHERE outlet_id IS NULL;
        UPDATE purchase_orders SET outlet_id=(SELECT id FROM outlets WHERE is_default=1) WHERE outlet_id IS NULL;
        CREATE INDEX ix_sales_outlet ON sales(outlet_id, created_at);
        CREATE INDEX ix_cash_shifts_outlet ON cash_shifts(outlet_id, opened_at);
        CREATE INDEX ix_expenses_outlet ON operating_expenses(outlet_id, created_at);
        """;

    // Skema 21: sinkronisasi faktur & pembayaran pemasok dan log konflik resolusi master.
    private const string Migration21 = """
        ALTER TABLE supplier_invoices ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        ALTER TABLE supplier_payments ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        UPDATE supplier_invoices SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        UPDATE supplier_payments SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        CREATE UNIQUE INDEX ux_supplier_invoices_sync_uuid ON supplier_invoices(sync_uuid) WHERE sync_uuid<>'';
        CREATE UNIQUE INDEX ux_supplier_payments_sync_uuid ON supplier_payments(sync_uuid) WHERE sync_uuid<>'';
        CREATE TABLE sync_conflicts(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            entity TEXT NOT NULL,
            entity_uuid TEXT NOT NULL,
            device_id TEXT NOT NULL DEFAULT '',
            resolution TEXT NOT NULL,
            detail TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );
        CREATE INDEX ix_sync_conflicts_created ON sync_conflicts(id DESC);
        """;

    // Skema 22: host multi-database per outlet, antrean resolusi konflik, dan sinkronisasi retur/refund pemasok.
    private const string Migration22 = """
        ALTER TABLE outlets ADD COLUMN db_path TEXT NOT NULL DEFAULT '';
        ALTER TABLE sync_conflicts ADD COLUMN payload TEXT NOT NULL DEFAULT '';
        ALTER TABLE sync_conflicts ADD COLUMN resolved_at TEXT NOT NULL DEFAULT '';
        ALTER TABLE supplier_returns ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        ALTER TABLE supplier_refund_receipts ADD COLUMN sync_uuid TEXT NOT NULL DEFAULT '';
        UPDATE supplier_returns SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        UPDATE supplier_refund_receipts SET sync_uuid=lower(hex(randomblob(4))||'-'||hex(randomblob(2))||'-4'||substr(hex(randomblob(2)),2)||'-'||substr('89ab',abs(random())%4+1,1)||substr(hex(randomblob(2)),2)||'-'||hex(randomblob(6))) WHERE sync_uuid='';
        CREATE UNIQUE INDEX ux_supplier_returns_sync_uuid ON supplier_returns(sync_uuid) WHERE sync_uuid<>'';
        CREATE UNIQUE INDEX ux_supplier_refunds_sync_uuid ON supplier_refund_receipts(sync_uuid) WHERE sync_uuid<>'';
        """;
}
