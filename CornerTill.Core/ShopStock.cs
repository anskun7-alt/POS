namespace CornerTill.Core;

/// <summary>
/// Stock is never a typed figure. It is always what came in, minus what went out, read from the papers
/// themselves: purchases, sales, returns, losses and shelf counts.
/// </summary>
public sealed partial class Shop
{
    public long StockOf(long product) => _db.Scalar("SELECT SUM(change) FROM stock_move WHERE product_id = $1", product);

    /// <param name="on">What was there when this day ended; null = now.</param>
    public List<StockRow> Stock(DateTime? on = null)
    {
        var q = _db.Query("SELECT product_id AS id, SUM(change) AS q FROM stock_move WHERE at < $1 GROUP BY product_id", r => (Id: r.Long("id"), Q: r.Long("q")), on?.Date.AddDays(1) ?? DateTime.MaxValue.Date).ToDictionary(x => x.Id, x => x.Q);
        return Products().Where(p => !p.IsService).Select(p => new StockRow { Product = p, Qty = q.GetValueOrDefault(p.Id) }).ToList();
    }

    /// <summary>
    /// Saves a stock paper. For a count, the quantity is what is on the shelf and the stock moves by the difference;
    /// the others add or take off what is typed.
    /// </summary>
    /// <param name="settle">How a purchase or a return is paid. Null = not asked; nothing is owed.</param>
    public StockDocument SaveStock(StockKind kind, IReadOnlyList<StockLine> lines, Customer? supplier = null, string reference = "", string note = "", string loss = "", Settle? settle = null) => _db.InTransaction(() =>
    {
        if (kind is StockKind.Sale or StockKind.CustomerReturn) throw new ShopException("Sales are made on the sale screen.");
        if (lines.Count == 0) throw new ShopException("Add at least one product.");
        var at = Now;
        if (kind == StockKind.LossAndDamage)
        {
            if (loss == "") loss = LossReason.OfReturn(note) is { Length: > 0 } named ? named : "Other";
            if (!LossReason.All.Contains(loss)) throw new ShopException("Choose why these products are lost.");
            if (loss == "Other") note = Need(note, "Write what happened to these products.");
        }
        else loss = "";
        var id = AddStockDoc(kind, lines.Sum(l => l.Total), supplier, reference, note, loss, null);
        foreach (var l in lines)
        {
            if (l.Product.IsService) throw new ShopException($"{l.Product.Name} is a service and has no stock.");
            if (l.Cost < 0) throw new ShopException("The cost cannot be below zero.");
            if (l.Expires != null && kind is not (StockKind.Purchase or StockKind.InventoryCount)) throw new ShopException("An expiry date is for goods that come in or are counted.");
            if (l.Qty < 0 || (l.Qty == 0 && kind != StockKind.InventoryCount)) throw new ShopException($"Enter a quantity for {l.Product.Name}.");
            if (kind == StockKind.InventoryCount && l.Pack != null) throw new ShopException("A count is typed in single units.");
            if (l.Pack != null && l.Qty % Money.One != 0) throw new ShopException($"A {l.Pack.Label} of {l.Product.Name} is counted in whole numbers only.");
            if (!l.Product.AllowFraction && l.Qty % Money.One != 0) throw new ShopException($"{l.Product.Name} is counted in whole numbers only.");
            var had = kind == StockKind.Purchase ? StockOf(l.Product.Id) : 0;
            var change = kind switch { StockKind.Purchase => l.Singles, StockKind.InventoryCount => l.Qty - StockOf(l.Product.Id), _ => -l.Singles };
            _db.Run("INSERT INTO stock_doc_item (doc_id, product_id, code, name, unit, qty, change, cost, total, contains, expires) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)",
                id, l.Product.Id, l.Product.Code, l.Product.Name, l.Pack?.Label ?? l.Product.UnitName, l.Qty, change, l.Cost, l.Total, l.Pack?.Contains ?? Money.One, l.Qty == 0 ? "" : Day(l.Expires));
            if (kind == StockKind.Purchase && l.Cost > 0 && Flag("stock.updateCost"))
            {
                var one = l.Pack == null ? l.Cost : l.Cost * (decimal)Money.One / l.Pack.Contains;
                // Average cost: what is on the shelf at its old cost and what came in at the new one, shared over all of it.
                if (Flag("stock.averageCost") && had > 0) one = (had * (decimal)_db.Scalar("SELECT cost FROM product WHERE id = $1", l.Product.Id) + l.Singles * one) / (had + l.Singles);
                _db.Run("UPDATE product SET cost = $2, updated_at = $3 WHERE id = $1", l.Product.Id, Money.Round(one), at);
            }
        }
        if (settle != null && kind is (StockKind.Purchase or StockKind.ReturnToSupplier)) SettleNew(id, kind, lines.Sum(l => l.Total), supplier, settle);
        var saved = StockDocument(id)!;
        NoteStock(saved, lines);
        return saved;
    });

    long AddStockDoc(StockKind kind, long total, Customer? supplier, string reference, string note, string loss, long? refund)
    {
        var at = Now;
        var seq = _db.Scalar("SELECT COALESCE(MAX(seq), 0) + 1 FROM stock_doc WHERE year = $1 AND kind = $2 AND register_id = $3", at.Year, kind, RegisterId);
        var code = kind switch { StockKind.Purchase => "PU", StockKind.LossAndDamage => "LD", StockKind.InventoryCount => "IC", _ => "PR" };
        return _db.Insert("INSERT INTO stock_doc (kind, number, year, seq, supplier_id, supplier_name, reference, note, total, user_name, created_at, register_id, loss_reason, refund_id) " +
            "VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14)", kind, $"{code}{RegisterId}-{at.Year}-{seq:00000}", at.Year, seq, supplier?.Id, supplier?.Name ?? "",
            reference.Trim(), note.Trim(), total, CurrentUser.Name, at, RegisterId, loss, refund);
    }

    // ---------------------------------------------- expired, spoiled, damaged

    /// <summary>
    /// What came back with a refund but cannot be sold again: it is taken off the stock on a loss paper of its own,
    /// at what it cost on the day. Null when nothing on the refund has a stock.
    /// </summary>
    StockDocument? LoseReturn(long refund, string loss)
    {
        if (!LossReason.OfReturns.Contains(loss)) throw new ShopException("Choose whether the products are expired, spoiled or damaged.");
        if (_db.Scalar("SELECT COUNT(*) FROM stock_doc WHERE refund_id = $1", refund) > 0) throw new ShopException("These products are out of stock already.");
        var doc = Document(refund)!;
        var lines = _db.Query("SELECT i.product_id, i.code, i.name, COALESCE(u.name, i.unit) AS unit, i.qty * i.contains / 1000 AS singles, CAST(ROUND(i.cost * 1000.0 / i.contains) AS INTEGER) AS one " +
            "FROM document_item i JOIN product p ON p.id = i.product_id LEFT JOIN unit u ON u.id = p.unit_id WHERE i.document_id = $1 AND p.is_service = 0 " +
            "UNION ALL SELECT x.product_id, p.code, p.name, COALESCE(u.name, ''), i.qty * x.qty / 1000, x.cost FROM document_item_part x JOIN document_item i ON i.id = x.item_id JOIN product p ON p.id = x.product_id " +
            "LEFT JOIN unit u ON u.id = p.unit_id WHERE i.document_id = $1 AND p.is_service = 0",
            r => (Id: r.Long("product_id"), Code: r.Text("code"), Name: r.Text("name"), Unit: r.Text("unit"), Qty: r.Long("singles"), Cost: r.Long("one")), refund);
        if (lines.Count == 0) return null;
        var id = AddStockDoc(StockKind.LossAndDamage, lines.Sum(l => Money.Times(l.Cost, l.Qty)), null, "", doc.Note, loss, refund);
        foreach (var l in lines)
            _db.Run("INSERT INTO stock_doc_item (doc_id, product_id, code, name, unit, qty, change, cost, total, contains) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10)",
                id, l.Id, l.Code, l.Name, l.Unit, l.Qty, -l.Qty, l.Cost, Money.Times(l.Cost, l.Qty), Money.One);
        return StockDocuments(Now, Now).First(d => d.Id == id);
    }

    /// <summary>The loss paper made with a refund; null when its products went back on the shelf.</summary>
    public StockDocument? LossOfRefund(long refund) => _db.Query(StockSelect + "WHERE d.refund_id = $1", ReadStockDocument, refund).FirstOrDefault();

    /// <summary>Refunds from before bad returns were kept apart: the reason says expired, spoiled or damaged, but the goods still count as sellable.</summary>
    public List<SaleDocument> OldBadReturns()
    {
        var skip = Setting("loss.skip").Split(',').ToHashSet();
        return _db.Query(DocumentSelect + "WHERE d.is_refund = 1 AND d.id <= $1 AND NOT EXISTS (SELECT 1 FROM stock_doc s WHERE s.refund_id = d.id) ORDER BY d.id", ReadDocument, Number("loss.oldUntil"))
            .Where(d => LossReason.OfReturn(d.Note) != "" && !skip.Contains(d.Id.ToString())).ToList();
    }

    /// <summary>Settles one of them: off the stock for this reason, or (null) left as it is and not asked about again.</summary>
    public void SettleOldReturn(long refund, string? loss) => _db.InTransaction(() =>
    {
        if (OldBadReturns().All(d => d.Id != refund)) throw new ShopException("This refund was settled already.");
        if (loss == null || LoseReturn(refund, loss) == null) Set("loss.skip", Setting("loss.skip") + "," + refund);
        return 0;
    });

    public List<LostItem> LostItems(DateTime from, DateTime to) => _db.Query(
        "SELECT d.created_at, d.number, d.loss_reason, i.product_id, i.code, i.name, COALESCE(u.name, i.unit) AS unit, -i.change AS lost, i.total, d.refund_id, COALESCE(r.number, '') AS refund, " +
        "COALESCE(r.customer_name, '') AS customer, d.note, d.user_name FROM stock_doc_item i JOIN stock_doc d ON d.id = i.doc_id LEFT JOIN document r ON r.id = d.refund_id " +
        "LEFT JOIN product p ON p.id = i.product_id LEFT JOIN unit u ON u.id = p.unit_id WHERE d.kind = 2 AND d.created_at >= $1 AND d.created_at < $2 ORDER BY d.created_at, i.id",
        r => new LostItem(r.Time("created_at"), r.Text("number"), r.Text("loss_reason"), r.Long("product_id"), r.Text("code"), r.Text("name"), r.Text("unit"), r.Long("lost"), r.Long("total"),
            r.LongOrNull("refund_id"), r.Text("refund"), r.Text("customer"), r.Text("note"), r.Text("user_name")), from.Date, to.Date.AddDays(1));

    /// <summary>The same product lost for the same reason is one line, found in the shop and brought back together.</summary>
    public List<LostStock> LostStock(DateTime from, DateTime to) => LostItems(from, to).GroupBy(i => (i.Reason, i.ProductId)).Select(g =>
        new LostStock(g.Key.Reason, g.Last().Code, g.Last().Name, g.Last().Unit, g.Where(i => i.RefundId == null).Sum(i => i.Qty), g.Where(i => i.RefundId != null).Sum(i => i.Qty), g.Sum(i => i.Value)))
        .OrderBy(x => Array.IndexOf(LossReason.All, x.Reason)).ThenBy(x => x.Name).ToList();

    const string StockSelect = "SELECT d.*, COALESCE((SELECT r.number FROM document r WHERE r.id = d.refund_id), '') AS refund_number, COALESCE((SELECT SUM(y.amount) FROM supplier_payment y WHERE y.doc_id = d.id), 0) AS paid FROM stock_doc d ";

    public List<StockDocument> StockDocuments(DateTime from, DateTime to, string search = "") => _db.Query(
        StockSelect + "WHERE d.created_at >= $1 AND d.created_at < $2 AND ($3 = '' OR d.number LIKE $4 ESCAPE '\\' OR d.supplier_name LIKE $4 ESCAPE '\\' " +
        "OR d.reference LIKE $4 ESCAPE '\\' OR d.loss_reason LIKE $4 ESCAPE '\\' OR refund_number LIKE $4 ESCAPE '\\') ORDER BY d.id DESC", ReadStockDocument, from.Date, to.Date.AddDays(1), search.Trim(), Like(search));

    static StockDocument ReadStockDocument(Db.Row r) => new()
        {
            Loss = r.Text("loss_reason"), Refund = r.Text("refund_number"), Id = r.Long("id"), Kind = (StockKind)r.Int("kind"), Number = r.Text("number"), SupplierId = r.LongOrNull("supplier_id"), SupplierName = r.Text("supplier_name"), Reference = r.Text("reference"),
            Note = r.Text("note"), Total = r.Long("total"), UserName = r.Text("user_name"), CreatedAt = r.Time("created_at"),
            Billed = r.Long("billed"), PaidAmount = r.Long("paid"), Due = r.Text("due") == "" ? null : r.Time("due"),
        };

    public List<StockDocLine> StockLines(long document) => _db.Query("SELECT * FROM stock_doc_item WHERE doc_id = $1 ORDER BY id",
        r => new StockDocLine(r.Text("code"), r.Text("name"), r.Text("unit"), r.Long("qty"), r.Long("change"), r.Long("cost"), r.Long("total"), r.Text("expires") == "" ? null : r.Time("expires")), document);

    /// <summary>Every in and out of one product, newest first, with what was left after each.</summary>
    public List<StockMove> StockHistory(long product, DateTime from, DateTime to)
    {
        var left = _db.Scalar("SELECT SUM(change) FROM stock_move WHERE product_id = $1 AND at < $2", product, from.Date);
        var list = _db.Query("SELECT * FROM stock_move WHERE product_id = $1 AND at >= $2 AND at < $3 ORDER BY at, kind DESC", r =>
            new StockMove(r.Time("at"), (StockKind)r.Int("kind"), r.Text("number"), r.Text("party"), r.Long("change"), left += r.Long("change"), r.Long("cost")),
            product, from.Date, to.Date.AddDays(1));
        list.Reverse();
        return list;
    }

    public List<StockFlow> StockInOut(DateTime from, DateTime to, bool onlyMoved = true) => Flows(from, to, onlyMoved).Select(x => x.Flow).ToList();

    /// <summary>The same for every product that has a stock, found by the product's id.</summary>
    public Dictionary<long, StockFlow> StockFlows(DateTime from, DateTime to) => Flows(from, to, false).ToDictionary(x => x.Id, x => x.Flow);

    List<(long Id, StockFlow Flow)> Flows(DateTime from, DateTime to, bool onlyMoved)
    {
        static string Sum(string kinds) => $"COALESCE(SUM(CASE WHEN m.at >= $1 AND m.kind IN ({kinds}) THEN m.change END), 0)";
        return _db.Query("SELECT p.id, p.code, p.name, COALESCE(u.name, '') AS unit, COALESCE(SUM(CASE WHEN m.at < $1 THEN m.change END), 0) AS opening, " +
            $"{Sum("1,4")} AS came, {Sum("10")} AS sold, {Sum("11")} AS back, {Sum("2")} AS lost, {Sum("3")} AS counted, COALESCE(SUM(m.change), 0) AS closing, " +
            "COUNT(CASE WHEN m.at >= $1 THEN 1 END) AS n FROM product p LEFT JOIN unit u ON u.id = p.unit_id LEFT JOIN stock_move m ON m.product_id = p.id AND m.at < $2 " +
            "WHERE p.is_service = 0 GROUP BY p.id HAVING (n > 0 OR ($3 = 0 AND p.deleted = 0)) ORDER BY p.name",
            r => (r.Long("id"), new StockFlow(r.Text("code"), r.Text("name"), r.Text("unit"), r.Long("opening"), r.Long("came"), -r.Long("sold"), r.Long("back"), -r.Long("lost"), r.Long("counted"), r.Long("closing"))),
            from.Date, to.Date.AddDays(1), onlyMoved);
    }

    /// <summary>Stops the sale when the owner does not allow selling more than is on the shelf.</summary>
    public void CheckStock(IEnumerable<OrderItem> items)
    {
        if (!Flag("stock.prevent")) return;
        // A deal needs what is inside it.
        var parts = _db.Query("SELECT x.*, p.name FROM product_part x JOIN product p ON p.id = x.part_id", r => (Deal: r.Long("product_id"), Id: r.Long("part_id"), Name: r.Text("name"), Qty: r.Long("qty"))).ToLookup(x => x.Deal);
        var need = items.Where(i => i.Counts).SelectMany(i => parts[i.ProductId].Select(x => (x.Id, x.Name, Qty: Money.Times(x.Qty, i.Singles))).Append((Id: i.ProductId, i.Name, Qty: i.Singles)));
        foreach (var g in need.GroupBy(x => x.Id))
        {
            if (_db.Scalar("SELECT is_service FROM product WHERE id = $1", g.Key) != 0) continue;
            var have = StockOf(g.Key);
            if (g.Sum(x => x.Qty) > have) throw new ShopException($"Not enough stock: only {Money.FormatQty(Math.Max(0, have))} of {g.First().Name} left.");
        }
    }

    // ---------------------------------------------- what each customer bought

    public List<SaleDocument> CustomerDocuments(long customer) =>
        _db.Query(DocumentSelect + "WHERE d.customer_id = $1 ORDER BY d.id DESC", ReadDocument, customer);

    /// <summary>Every line this customer ever bought or brought back, newest first.</summary>
    public List<CustomerItem> CustomerItems(long customer) => _db.Query(
        "SELECT d.created_at, d.number, d.is_refund, i.name, i.unit, i.qty, i.price, i.total, i.contains FROM document_item i JOIN document d ON d.id = i.document_id " +
        "WHERE d.customer_id = $1 ORDER BY d.id DESC, i.id", r =>
        {
            var sign = r.Bool("is_refund") ? -1 : 1;
            return new CustomerItem(r.Time("created_at"), r.Text("number"), r.Text("name"), r.Text("unit"), sign * r.Long("qty"), r.Long("price"), sign * r.Long("total"), sign < 0, sign * Money.Times(r.Long("contains"), r.Long("qty")));
        }, customer);

    public List<NameAmount> CustomerProducts(long customer) => CustomerItems(customer).GroupBy(i => i.Name)
        .Select(g => new NameAmount(g.Key, g.Sum(i => i.Total), g.Sum(i => i.Singles), g.Select(i => i.Number).Distinct().Count())).OrderByDescending(x => x.Amount).ToList();
}