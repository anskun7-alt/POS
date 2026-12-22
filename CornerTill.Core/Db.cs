using Microsoft.Data.Sqlite;

namespace CornerTill.Core;

/// <summary>One SQLite file. Changes to its shape are numbered and only ever added.</summary>
public sealed class Db : IDisposable
{
    readonly SqliteConnection _c;
    SqliteTransaction? _tx;

    public Db(string path)
    {
        if (path != ":memory:")
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        _c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _c.Open();
        Run("PRAGMA foreign_keys = ON");
        if (path != ":memory:") Run("PRAGMA journal_mode = WAL");
        Migrate();
    }

    /// <summary>The newest shape of the data this program knows.</summary>
    internal static int Version => Migrations.Length;

    void Migrate()
    {
        var version = (int)Scalar("PRAGMA user_version");
        if (version > Migrations.Length)
            throw new ShopException("This data was made by a newer CornerTill. Please update the program.");
        for (var n = version; n < Migrations.Length; n++)
        {
            var sql = Migrations[n];
            InTransaction(() => { Run(sql); Run($"PRAGMA user_version = {n + 1}"); return 0; });
        }
    }

    public T InTransaction<T>(Func<T> work)
    {
        if (_tx != null) return work();
        using var tx = _c.BeginTransaction();
        _tx = tx;
        try { var r = work(); tx.Commit(); return r; }
        catch { tx.Rollback(); throw; }
        finally { _tx = null; }
    }

    SqliteCommand Command(string sql, object?[] args)
    {
        var cmd = _c.CreateCommand();
        cmd.Transaction = _tx;
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++)
            cmd.Parameters.AddWithValue("$" + (i + 1), args[i] switch
            {
                null => DBNull.Value,
                bool b => b ? 1L : 0L,
                Enum e => Convert.ToInt64(e),
                DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss.fff"),
                var v => v,
            });
        return cmd;
    }

    public int Run(string sql, params object?[] args) { using var c = Command(sql, args); return c.ExecuteNonQuery(); }

    public long Insert(string sql, params object?[] args)
    {
        Run(sql, args);
        return Scalar("SELECT last_insert_rowid()");
    }

    public long Scalar(string sql, params object?[] args)
    {
        using var c = Command(sql, args);
        return c.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt64(v) : 0;
    }

    public List<T> Query<T>(string sql, Func<Row, T> map, params object?[] args)
    {
        using var c = Command(sql, args);
        using var r = c.ExecuteReader();
        var list = new List<T>();
        var row = new Row(r);
        while (r.Read()) list.Add(map(row));
        return list;
    }

    public void Dispose() => _c.Dispose();

    public readonly struct Row(SqliteDataReader r)
    {
        int At(string n) => r.GetOrdinal(n);
        public long Long(string n) => r.IsDBNull(At(n)) ? 0 : r.GetInt64(At(n));
        public long? LongOrNull(string n) => r.IsDBNull(At(n)) ? null : r.GetInt64(At(n));
        public int Int(string n) => (int)Long(n);
        public bool Bool(string n) => Long(n) != 0;
        public string Text(string n) => r.IsDBNull(At(n)) ? "" : r.GetString(At(n));
        public DateTime Time(string n) => DateTime.TryParse(Text(n), out var d) ? d : DateTime.MinValue;
    }

    static readonly string[] Migrations =
    [
        """
        CREATE TABLE setting (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE unit (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE,
            allow_fraction INTEGER NOT NULL DEFAULT 0, enabled INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE tax (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, code TEXT NOT NULL DEFAULT '',
            rate INTEGER NOT NULL, enabled INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE product_group (id INTEGER PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE,
            parent_id INTEGER REFERENCES product_group(id), color TEXT NOT NULL DEFAULT '', deleted INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE product (id INTEGER PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE, code TEXT NOT NULL DEFAULT '' COLLATE NOCASE,
            group_id INTEGER REFERENCES product_group(id), unit_id INTEGER REFERENCES unit(id),
            price INTEGER NOT NULL, cost INTEGER NOT NULL DEFAULT 0, tax_included INTEGER NOT NULL DEFAULT 1,
            price_change INTEGER NOT NULL DEFAULT 0, default_qty INTEGER NOT NULL DEFAULT 1, is_service INTEGER NOT NULL DEFAULT 0,
            enabled INTEGER NOT NULL DEFAULT 1, color TEXT NOT NULL DEFAULT '', description TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL, updated_at TEXT NOT NULL, deleted INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE barcode (value TEXT PRIMARY KEY, product_id INTEGER NOT NULL REFERENCES product(id));
        CREATE TABLE product_tax (product_id INTEGER NOT NULL REFERENCES product(id), tax_id INTEGER NOT NULL REFERENCES tax(id),
            PRIMARY KEY (product_id, tax_id));
        CREATE TABLE product_comment (id INTEGER PRIMARY KEY, product_id INTEGER NOT NULL REFERENCES product(id), text TEXT NOT NULL);
        CREATE TABLE customer (id INTEGER PRIMARY KEY, code TEXT NOT NULL DEFAULT '', name TEXT NOT NULL COLLATE NOCASE,
            tax_number TEXT NOT NULL DEFAULT '', phone TEXT NOT NULL DEFAULT '', email TEXT NOT NULL DEFAULT '',
            address TEXT NOT NULL DEFAULT '', discount INTEGER NOT NULL DEFAULT 0, tax_exempt INTEGER NOT NULL DEFAULT 0,
            is_customer INTEGER NOT NULL DEFAULT 1, is_supplier INTEGER NOT NULL DEFAULT 0, enabled INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE payment_type (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, code TEXT NOT NULL DEFAULT '',
            position INTEGER NOT NULL DEFAULT 0, enabled INTEGER NOT NULL DEFAULT 1, quick INTEGER NOT NULL DEFAULT 0,
            customer_required INTEGER NOT NULL DEFAULT 0, change_allowed INTEGER NOT NULL DEFAULT 0,
            mark_paid INTEGER NOT NULL DEFAULT 1, shortcut TEXT NOT NULL DEFAULT '');
        CREATE TABLE void_reason (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE);
        CREATE TABLE user (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, level INTEGER NOT NULL DEFAULT 0,
            pin_hash TEXT NOT NULL DEFAULT '', pin_salt TEXT NOT NULL DEFAULT '', enabled INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE pos_order (id INTEGER PRIMARY KEY, number TEXT NOT NULL, user_name TEXT NOT NULL,
            customer_id INTEGER REFERENCES customer(id), service INTEGER NOT NULL, discount_kind INTEGER NOT NULL DEFAULT 0,
            discount_value INTEGER NOT NULL DEFAULT 0, locked INTEGER NOT NULL DEFAULT 0, tax_free INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL);
        CREATE TABLE pos_order_item (id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES pos_order(id),
            product_id INTEGER NOT NULL REFERENCES product(id), code TEXT NOT NULL, name TEXT NOT NULL, unit TEXT NOT NULL,
            allow_fraction INTEGER NOT NULL, price_change INTEGER NOT NULL, price INTEGER NOT NULL, tax_rate INTEGER NOT NULL,
            qty INTEGER NOT NULL, discount_kind INTEGER NOT NULL, discount_value INTEGER NOT NULL, comment TEXT NOT NULL,
            round INTEGER NOT NULL, time TEXT NOT NULL, state INTEGER NOT NULL, void_reason TEXT NOT NULL DEFAULT '');
        CREATE TABLE z_report (id INTEGER PRIMARY KEY, number INTEGER NOT NULL UNIQUE, created_at TEXT NOT NULL,
            user_name TEXT NOT NULL, body TEXT NOT NULL);
        CREATE TABLE document (id INTEGER PRIMARY KEY, is_refund INTEGER NOT NULL DEFAULT 0, number TEXT NOT NULL UNIQUE,
            year INTEGER NOT NULL, seq INTEGER NOT NULL, order_number TEXT NOT NULL, service INTEGER NOT NULL,
            user_name TEXT NOT NULL, customer_id INTEGER REFERENCES customer(id), customer_name TEXT NOT NULL DEFAULT '',
            before_discount INTEGER NOT NULL, discount INTEGER NOT NULL, subtotal INTEGER NOT NULL, tax INTEGER NOT NULL,
            total INTEGER NOT NULL, tendered INTEGER NOT NULL DEFAULT 0, change_due INTEGER NOT NULL DEFAULT 0,
            refund_of INTEGER REFERENCES document(id), note TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL,
            z_id INTEGER REFERENCES z_report(id));
        CREATE INDEX document_time ON document(created_at);
        CREATE TABLE document_item (id INTEGER PRIMARY KEY, document_id INTEGER NOT NULL REFERENCES document(id),
            product_id INTEGER REFERENCES product(id), code TEXT NOT NULL, name TEXT NOT NULL, unit TEXT NOT NULL,
            group_name TEXT NOT NULL DEFAULT '', price INTEGER NOT NULL, qty INTEGER NOT NULL, discount INTEGER NOT NULL,
            tax INTEGER NOT NULL, total INTEGER NOT NULL, cost INTEGER NOT NULL DEFAULT 0, comment TEXT NOT NULL DEFAULT '',
            refund_of INTEGER REFERENCES document_item(id));
        CREATE INDEX document_item_doc ON document_item(document_id);
        CREATE TABLE payment (id INTEGER PRIMARY KEY, document_id INTEGER NOT NULL REFERENCES document(id),
            payment_type_id INTEGER NOT NULL REFERENCES payment_type(id), name TEXT NOT NULL, amount INTEGER NOT NULL,
            is_paid INTEGER NOT NULL DEFAULT 1, collected INTEGER NOT NULL DEFAULT 0, user_name TEXT NOT NULL,
            created_at TEXT NOT NULL, z_id INTEGER REFERENCES z_report(id));
        CREATE INDEX payment_doc ON payment(document_id);
        CREATE TABLE cash_entry (id INTEGER PRIMARY KEY, is_in INTEGER NOT NULL, amount INTEGER NOT NULL, reason TEXT NOT NULL,
            user_name TEXT NOT NULL, created_at TEXT NOT NULL, z_id INTEGER REFERENCES z_report(id));
        CREATE TABLE void_log (id INTEGER PRIMARY KEY, order_number TEXT NOT NULL, name TEXT NOT NULL, qty INTEGER NOT NULL,
            amount INTEGER NOT NULL, reason TEXT NOT NULL, user_name TEXT NOT NULL, created_at TEXT NOT NULL);
        """,
        """
        ALTER TABLE product ADD COLUMN low_stock INTEGER NOT NULL DEFAULT 0;
        CREATE TABLE stock_doc (id INTEGER PRIMARY KEY, kind INTEGER NOT NULL, number TEXT NOT NULL UNIQUE, year INTEGER NOT NULL,
            seq INTEGER NOT NULL, supplier_id INTEGER REFERENCES customer(id), supplier_name TEXT NOT NULL DEFAULT '',
            reference TEXT NOT NULL DEFAULT '', note TEXT NOT NULL DEFAULT '', total INTEGER NOT NULL, user_name TEXT NOT NULL,
            created_at TEXT NOT NULL);
        CREATE INDEX stock_doc_time ON stock_doc(created_at);
        CREATE TABLE stock_doc_item (id INTEGER PRIMARY KEY, doc_id INTEGER NOT NULL REFERENCES stock_doc(id),
            product_id INTEGER NOT NULL REFERENCES product(id), code TEXT NOT NULL, name TEXT NOT NULL, unit TEXT NOT NULL,
            qty INTEGER NOT NULL, change INTEGER NOT NULL, cost INTEGER NOT NULL, total INTEGER NOT NULL);
        CREATE INDEX stock_doc_item_product ON stock_doc_item(product_id);
        CREATE INDEX document_item_product ON document_item(product_id);
        CREATE INDEX document_customer ON document(customer_id);
        CREATE VIEW stock_move AS
            SELECT i.product_id, d.created_at AS at, i.change, d.kind AS kind, d.number, d.supplier_name AS party, i.cost
                FROM stock_doc_item i JOIN stock_doc d ON d.id = i.doc_id
            UNION ALL
            SELECT i.product_id, d.created_at, CASE WHEN d.is_refund = 1 THEN i.qty ELSE -i.qty END,
                CASE WHEN d.is_refund = 1 THEN 11 ELSE 10 END, d.number, d.customer_name, i.cost
                FROM document_item i JOIN document d ON d.id = i.document_id WHERE i.product_id IS NOT NULL;
        """,
        // Who sold is kept by number as well as by name, so a renamed user stays one person in the reports.
        $"""
        ALTER TABLE document ADD COLUMN user_id INTEGER REFERENCES user(id);
        UPDATE document SET user_id = (SELECT id FROM user WHERE name = document.user_name);
        UPDATE user SET name = '{Shop.OwnerName}' WHERE name = 'Admin' AND level = 1;
        """,
        // More than one till. Everything so far was sold on the first one.
        """
        CREATE TABLE register (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, enabled INTEGER NOT NULL DEFAULT 1);
        INSERT INTO register (id, name) VALUES (1, 'Register 1');
        ALTER TABLE document ADD COLUMN register_id INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE payment ADD COLUMN register_id INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE cash_entry ADD COLUMN register_id INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE pos_order ADD COLUMN register_id INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE void_log ADD COLUMN register_id INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE stock_doc ADD COLUMN register_id INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE z_report ADD COLUMN register_id INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE z_report ADD COLUMN seq INTEGER NOT NULL DEFAULT 0;
        UPDATE z_report SET seq = number;
        INSERT INTO setting (key, value) SELECT 'order.counter.1', value FROM setting WHERE key = 'order.counter';
        """,
        // Packs: every line says how many singles are in one of it ("contains", thousandths), so the stock is always singles.
        """
        CREATE TABLE product_pack (id INTEGER PRIMARY KEY, product_id INTEGER NOT NULL REFERENCES product(id),
            unit_id INTEGER NOT NULL REFERENCES unit(id), contains INTEGER NOT NULL CHECK (contains > 0), price INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX product_pack_product ON product_pack(product_id);
        ALTER TABLE barcode ADD COLUMN pack_id INTEGER REFERENCES product_pack(id);
        ALTER TABLE pos_order_item ADD COLUMN contains INTEGER NOT NULL DEFAULT 1000;
        ALTER TABLE document_item ADD COLUMN contains INTEGER NOT NULL DEFAULT 1000;
        ALTER TABLE stock_doc_item ADD COLUMN contains INTEGER NOT NULL DEFAULT 1000;
        INSERT OR IGNORE INTO unit (name) VALUES ('Tray'), ('Sack'), ('Bundle');
        DROP VIEW stock_move;
        CREATE VIEW stock_move AS
            SELECT i.product_id, d.created_at AS at, i.change, d.kind AS kind, d.number, d.supplier_name AS party,
                CAST(ROUND(i.cost * 1000.0 / i.contains) AS INTEGER) AS cost
                FROM stock_doc_item i JOIN stock_doc d ON d.id = i.doc_id
            UNION ALL
            SELECT i.product_id, d.created_at, (CASE WHEN d.is_refund = 1 THEN 1 ELSE -1 END) * i.qty * i.contains / 1000,
                CASE WHEN d.is_refund = 1 THEN 11 ELSE 10 END, d.number, d.customer_name, CAST(ROUND(i.cost * 1000.0 / i.contains) AS INTEGER)
                FROM document_item i JOIN document d ON d.id = i.document_id WHERE i.product_id IS NOT NULL;
        """,
        // The tax rate each line was sold with, so a receipt can name it years later.
        "ALTER TABLE document_item ADD COLUMN tax_rate INTEGER NOT NULL DEFAULT 0;",
        // Why goods were lost, and the refund they came back with. Older papers get the reason their note names.
        """
        ALTER TABLE stock_doc ADD COLUMN loss_reason TEXT NOT NULL DEFAULT '';
        ALTER TABLE stock_doc ADD COLUMN refund_id INTEGER REFERENCES document(id);
        UPDATE stock_doc SET loss_reason = CASE WHEN note LIKE '%expir%' THEN 'Expired' WHEN note LIKE '%spoil%' OR note LIKE '%rotten%' THEN 'Spoiled'
            WHEN note LIKE '%damag%' OR note LIKE '%broke%' OR note LIKE '%leak%' THEN 'Damaged' WHEN note LIKE '%missing%' OR note LIKE '%stolen%' THEN 'Missing' ELSE 'Other' END WHERE kind = 2;
        INSERT OR REPLACE INTO setting (key, value) SELECT 'loss.oldUntil', COALESCE(MAX(id), 0) FROM document;
        """,
        // Offers, price lists, deals, loyalty points, tables, the kitchen, and what a cashier may do. Items that are on an open sale keep their price.
        """
        CREATE TABLE offer (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, kind INTEGER NOT NULL DEFAULT 0, value INTEGER NOT NULL DEFAULT 0,
            buy INTEGER NOT NULL DEFAULT 2, free INTEGER NOT NULL DEFAULT 1, product_id INTEGER REFERENCES product(id), group_id INTEGER REFERENCES product_group(id),
            starts TEXT NOT NULL DEFAULT '', ends TEXT NOT NULL DEFAULT '', days INTEGER NOT NULL DEFAULT 127, start_min INTEGER NOT NULL DEFAULT 0, end_min INTEGER NOT NULL DEFAULT 0,
            enabled INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE price_list (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, percent INTEGER NOT NULL DEFAULT 0, enabled INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE price_list_item (list_id INTEGER NOT NULL REFERENCES price_list(id), product_id INTEGER NOT NULL REFERENCES product(id), price INTEGER NOT NULL, PRIMARY KEY (list_id, product_id));
        CREATE TABLE product_part (product_id INTEGER NOT NULL REFERENCES product(id), part_id INTEGER NOT NULL REFERENCES product(id), qty INTEGER NOT NULL CHECK (qty > 0), PRIMARY KEY (product_id, part_id));
        CREATE TABLE document_item_part (item_id INTEGER NOT NULL REFERENCES document_item(id), product_id INTEGER NOT NULL REFERENCES product(id), qty INTEGER NOT NULL, cost INTEGER NOT NULL, PRIMARY KEY (item_id, product_id));
        CREATE INDEX document_item_part_product ON document_item_part(product_id);
        CREATE TABLE points_entry (id INTEGER PRIMARY KEY, customer_id INTEGER NOT NULL REFERENCES customer(id), points INTEGER NOT NULL, kind INTEGER NOT NULL,
            document_id INTEGER REFERENCES document(id), sale_id INTEGER REFERENCES document(id), note TEXT NOT NULL DEFAULT '', user_name TEXT NOT NULL, created_at TEXT NOT NULL);
        CREATE INDEX points_entry_customer ON points_entry(customer_id);
        CREATE INDEX points_entry_sale ON points_entry(sale_id);
        CREATE TABLE drawer_log (id INTEGER PRIMARY KEY, reason TEXT NOT NULL, user_name TEXT NOT NULL, created_at TEXT NOT NULL, register_id INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE dining_table (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, area TEXT NOT NULL DEFAULT '', enabled INTEGER NOT NULL DEFAULT 1);
        ALTER TABLE customer ADD COLUMN price_list_id INTEGER REFERENCES price_list(id);
        ALTER TABLE customer ADD COLUMN card TEXT NOT NULL DEFAULT '';
        ALTER TABLE product ADD COLUMN min_age INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE product ADD COLUMN favourite INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE product_group ADD COLUMN kitchen INTEGER NOT NULL DEFAULT 1;
        ALTER TABLE document_item ADD COLUMN offer TEXT NOT NULL DEFAULT '';
        ALTER TABLE pos_order_item ADD COLUMN base_price INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE pos_order_item ADD COLUMN price_typed INTEGER NOT NULL DEFAULT 0;
        UPDATE pos_order_item SET base_price = price, price_typed = 1;
        INSERT INTO payment_type (name, code, position, customer_required) VALUES ('Loyalty points', 'POINTS', 99, 1);
        DROP VIEW stock_move;
        CREATE VIEW stock_move AS
            SELECT i.product_id, d.created_at AS at, i.change, d.kind AS kind, d.number, d.supplier_name AS party,
                CAST(ROUND(i.cost * 1000.0 / i.contains) AS INTEGER) AS cost
                FROM stock_doc_item i JOIN stock_doc d ON d.id = i.doc_id
            UNION ALL
            SELECT i.product_id, d.created_at, (CASE WHEN d.is_refund = 1 THEN 1 ELSE -1 END) * i.qty * i.contains / 1000,
                CASE WHEN d.is_refund = 1 THEN 11 ELSE 10 END, d.number, d.customer_name, CAST(ROUND(i.cost * 1000.0 / i.contains) AS INTEGER)
                FROM document_item i JOIN document d ON d.id = i.document_id WHERE i.product_id IS NOT NULL
            UNION ALL
            SELECT x.product_id, d.created_at, (CASE WHEN d.is_refund = 1 THEN 1 ELSE -1 END) * i.qty * x.qty / 1000,
                CASE WHEN d.is_refund = 1 THEN 11 ELSE 10 END, d.number, d.customer_name, x.cost
                FROM document_item_part x JOIN document_item i ON i.id = x.item_id JOIN document d ON d.id = i.document_id;
        """,
        // What is owed to suppliers, when goods go bad, and what to buy again. Purchases from before this have billed = 0: nobody asked whether they were paid.
        """
        ALTER TABLE stock_doc ADD COLUMN billed INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE stock_doc ADD COLUMN due TEXT NOT NULL DEFAULT '';
        ALTER TABLE stock_doc_item ADD COLUMN expires TEXT NOT NULL DEFAULT '';
        ALTER TABLE product ADD COLUMN order_qty INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE product ADD COLUMN supplier_id INTEGER REFERENCES customer(id);
        CREATE TABLE supplier_payment (id INTEGER PRIMARY KEY, doc_id INTEGER NOT NULL REFERENCES stock_doc(id), amount INTEGER NOT NULL, payment_type_id INTEGER REFERENCES payment_type(id),
            name TEXT NOT NULL, with_doc INTEGER REFERENCES stock_doc(id), cash_id INTEGER REFERENCES cash_entry(id), undo_of INTEGER REFERENCES supplier_payment(id),
            user_name TEXT NOT NULL, created_at TEXT NOT NULL, register_id INTEGER NOT NULL DEFAULT 1);
        CREATE INDEX supplier_payment_doc ON supplier_payment(doc_id);
        CREATE INDEX stock_doc_supplier ON stock_doc(supplier_id);
        """,
        // Who a sale on hold is for, in the cashier's own words.
        """
        ALTER TABLE pos_order ADD COLUMN note TEXT NOT NULL DEFAULT '';
        """,
        // Receipt numbers in the shop's own pattern: what a bill counts with, and its place there. Earlier numbers all end in six digits.
        """
        ALTER TABLE document ADD COLUMN bill_key TEXT NOT NULL DEFAULT '';
        ALTER TABLE document ADD COLUMN bill_count INTEGER NOT NULL DEFAULT 0;
        UPDATE document SET bill_key = substr(number, 1, length(number) - length(printf('%06d', seq))) || '*', bill_count = seq;
        CREATE INDEX document_bill ON document(bill_key, bill_count);
        """,
        // A picture for a product, small and inside the data file so a backup carries it.
        """
        CREATE TABLE product_picture (product_id INTEGER PRIMARY KEY REFERENCES product(id), data TEXT NOT NULL, updated_at TEXT NOT NULL);
        """,
        // Offers to a customer (quotations): never stock, never money. A quotation that is sold points at its bill.
        """
        CREATE TABLE quote (id INTEGER PRIMARY KEY, number TEXT NOT NULL UNIQUE, seq INTEGER NOT NULL, customer_id INTEGER REFERENCES customer(id),
            customer_name TEXT NOT NULL DEFAULT '', valid_until TEXT NOT NULL DEFAULT '', note TEXT NOT NULL DEFAULT '', items TEXT NOT NULL,
            subtotal INTEGER NOT NULL, discount INTEGER NOT NULL, tax INTEGER NOT NULL, total INTEGER NOT NULL,
            user_name TEXT NOT NULL, created_at TEXT NOT NULL, sold_id INTEGER REFERENCES document(id), cancelled INTEGER NOT NULL DEFAULT 0);
        """,
        // Who changed what in the office, and which manager allowed it at a cashier's till. Lines are only ever added.
        """
        CREATE TABLE audit_log (id INTEGER PRIMARY KEY, created_at TEXT NOT NULL, user_name TEXT NOT NULL, allowed_by TEXT NOT NULL DEFAULT '', area TEXT NOT NULL,
            what TEXT NOT NULL, detail TEXT NOT NULL DEFAULT '', register_id INTEGER NOT NULL DEFAULT 1);
        CREATE INDEX audit_log_at ON audit_log(created_at);
        ALTER TABLE customer ADD COLUMN deleted INTEGER NOT NULL DEFAULT 0;
        """,
    ];
}
