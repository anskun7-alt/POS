using System.Globalization;

namespace CornerTill.Core;

/// <summary>
/// How a purchase is paid, or how the money of returned goods comes back.
/// Later = it goes on the supplier's account. Otherwise it is settled now: from the register when the payment type can
/// give change (cash), or outside the register when there is no payment type.
/// </summary>
public record Settle(bool Later, PaymentType? Type = null, DateTime? Due = null);

/// <summary>One payment on a purchase. Amount is minus when money came back.</summary>
public record SupplierPayment(long Id, DateTime At, string Name, long Amount, bool FromRegister, bool CanUndo, string User);

/// <summary>Goods still on the shelf with the date they go bad. Days = how many are left; below zero means expired.</summary>
public record ExpiryLot(Product Product, DateTime Expires, int Days, long Qty, string Number, DateTime Received, string Supplier)
{
    public long Value => Money.Times(Product.Cost, Qty);
    public bool Expired => Days < 0;
}

/// <summary>One product that has to be bought again, how many, and from whom.</summary>
public record ReorderLine(Product Product, long InStock, long Sold30, long Order, long? SupplierId, string Supplier)
{
    public long Value => Money.Times(Product.Cost, Order);
}

/// <summary>What was sold, without tax, against what it cost. NoCost = lines that were sold before a cost price was known.</summary>
public record ProfitLine(string Name, long Qty, long Sales, long Cost, int NoCost)
{
    public long Earned => Sales - Cost;
    public string Margin => Sales == 0 ? "" : (Earned * 100m / Sales).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}

/// <summary>Dates people type: 31-12-2026, 31/12/26, 311226, or only the month as it is on many packs: 12-2026 (= its last day).</summary>
public static class TypedDate
{
    static readonly string[] Days = ["d-M-yyyy", "d-M-yy", "ddMMyyyy", "ddMMyy"], Months = ["M-yyyy", "M-yy"];

    public static bool TryParse(string text, out DateTime day)
    {
        text = text.Trim().Replace('/', '-').Replace('.', '-').Replace(' ', '-');
        if (DateTime.TryParseExact(text, Days, CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return day.Year is >= 2000 and < 2100;
        if (!DateTime.TryParseExact(text, Months, CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return false;
        day = day.AddMonths(1).AddDays(-1);
        return day.Year is >= 2000 and < 2100;
    }

    /// <summary>Null when nothing was typed.</summary>
    public static DateTime? Read(string text, string what) =>
        text.Trim() == "" ? null : TryParse(text, out var d) ? d : throw new ShopException($"Enter the {what} as day-month-year, for example 31-12-2026.");
}

public sealed partial class Shop
{
    // ---------------------------------------------------- money owed to suppliers

    /// <summary>"billed" is what has to be paid for the paper; minus on goods sent back. 0 on papers from before this was kept.</summary>
    void SettleNew(long id, StockKind kind, long total, Customer? supplier, Settle how)
    {
        if (total == 0) return;
        if (how.Later && supplier == null) throw new ShopException(kind == StockKind.Purchase ? "Choose the supplier you have to pay." : "Choose the supplier the goods go back to.");
        if (how.Due is { } due && due.Date < Now.Date) throw new ShopException("The day to pay by has already passed.");
        var billed = kind == StockKind.Purchase ? total : -total;
        _db.Run("UPDATE stock_doc SET billed = $2, due = $3 WHERE id = $1", id, billed, how.Later && kind == StockKind.Purchase && how.Due is { } d ? Day(d) : "");
        if (how.Later) Net(supplier!.Id); else Pay(id, billed, how.Type);
    }

    static string Day(DateTime? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    void Pay(long doc, long amount, PaymentType? type)
    {
        if (type != null && (!type.MarkAsPaid || type.IsPoints)) throw new ShopException("Choose how it is paid: cash, card or bank.");
        AddPay(doc, amount, type?.Name ?? "Cash, not from the register", type?.Id, type?.ChangeAllowed == true, null, null);
    }

    /// <summary>Cash of the register is also a cash in / out line, so the drawer and the end of day stay right.</summary>
    void AddPay(long doc, long amount, string name, long? type, bool register, long? with, long? undo)
    {
        long? cash = null;
        if (register)
        {
            var d = StockDocument(doc)!;
            AddCash(amount < 0, Math.Abs(amount), $"{(undo != null ? "Payment taken back" : amount > 0 ? "Paid to supplier" : "Money back from supplier")}: {(d.SupplierName == "" ? "" : d.SupplierName + ", ")}{d.Number}");
            cash = _db.Scalar("SELECT MAX(id) FROM cash_entry");
        }
        _db.Run("INSERT INTO supplier_payment (doc_id, amount, payment_type_id, name, with_doc, cash_id, undo_of, user_name, created_at, register_id) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10)",
            doc, amount, type, name, with, cash, undo, CurrentUser.Name, Now, RegisterId);
    }

    /// <summary>Goods sent back are taken off what is still to be paid, oldest bill first.</summary>
    void Net(long supplier)
    {
        var open = UnpaidToSuppliers(supplier);
        var bills = new Queue<StockDocument>(open.Where(d => d.Left > 0));
        foreach (var back in open.Where(d => d.Left < 0))
        {
            var left = -back.Left;
            while (left > 0 && bills.TryPeek(out var bill))
            {
                var part = Math.Min(left, bill.Left);
                AddPay(bill.Id, part, "Goods sent back, " + back.Number, null, false, back.Id, null);
                AddPay(back.Id, -part, "Taken off " + bill.Number, null, false, bill.Id, null);
                bill.PaidAmount += part;
                left -= part;
                if (bill.Left == 0) bills.Dequeue();
            }
        }
    }

    public StockDocument? StockDocument(long id) => _db.Query(StockSelect + "WHERE d.id = $1", ReadStockDocument, id).FirstOrDefault();

    /// <summary>Every purchase not fully paid, and every return whose money has not come back; the first one to pay on top.</summary>
    public List<StockDocument> UnpaidToSuppliers(long? supplier = null) => _db.Query(
        StockSelect + "WHERE d.billed <> 0 AND d.billed <> COALESCE((SELECT SUM(y.amount) FROM supplier_payment y WHERE y.doc_id = d.id), 0) AND ($1 IS NULL OR d.supplier_id = $1) ORDER BY d.id", ReadStockDocument, supplier)
        .OrderBy(d => d.Due ?? DateTime.MaxValue).ThenBy(d => d.Id).ToList();

    /// <summary>Supplier → what the shop owes them. Minus when they owe the shop.</summary>
    public Dictionary<long, long> SupplierDebts() =>
        UnpaidToSuppliers().Where(d => d.SupplierId != null).GroupBy(d => d.SupplierId!.Value).ToDictionary(g => g.Key, g => g.Sum(d => d.Left));

    public List<StockDocument> SupplierDocuments(long supplier) =>
        _db.Query(StockSelect + "WHERE d.supplier_id = $1 AND d.kind IN (1, 4) ORDER BY d.id DESC", ReadStockDocument, supplier);

    public List<SupplierPayment> SupplierPayments(long doc) => _db.Query(
        "SELECT p.*, (p.with_doc IS NULL AND p.undo_of IS NULL AND NOT EXISTS (SELECT 1 FROM supplier_payment u WHERE u.undo_of = p.id)) AS can FROM supplier_payment p WHERE doc_id = $1 ORDER BY id",
        r => new SupplierPayment(r.Long("id"), r.Time("created_at"), r.Text("name"), r.Long("amount"), r.LongOrNull("cash_id") != null, r.Bool("can"), r.Text("user_name")), doc);

    /// <summary>Pays a purchase, all or a part of it. On a return it is the money that came back.</summary>
    /// <param name="type">Null = cash that is not from the register.</param>
    public void PaySupplier(long doc, PaymentType? type, long amount) => _db.InTransaction(() =>
    {
        var d = StockDocument(doc) ?? throw new ShopException("The paper was not found.");
        if (amount <= 0) throw new ShopException("Enter the amount.");
        if (d.Left == 0) throw new ShopException("This paper is paid already.");
        if (amount > Math.Abs(d.Left)) throw new ShopException($"Only {Money.Format(Math.Abs(d.Left))} is left to pay on it.");
        Pay(doc, d.Left > 0 ? amount : -amount, type);
        Note("Customers & suppliers", d.Left > 0 ? "Supplier paid" : "Money back from a supplier", $"{Money.Format(amount)} for {d.KindText} {d.Number}" + (d.SupplierName == "" ? "" : ", " + d.SupplierName) + (type == null ? "" : ", " + type.Name));
        return 0;
    });

    /// <summary>A payment written by mistake: a second line takes it back, and cash goes back into the register. Nothing is deleted.</summary>
    public void UndoSupplierPayment(long doc) => _db.InTransaction(() =>
    {
        var last = SupplierPayments(doc).LastOrDefault(p => p.CanUndo) ?? throw new ShopException("There is no payment to take back.");
        AddPay(doc, -last.Amount, "Taken back: " + last.Name, null, last.FromRegister, null, last.Id);
        Note("Customers & suppliers", "Supplier payment taken back", $"{Money.Format(Math.Abs(last.Amount))} of {last.At:dd-MM-yyyy}, {last.Name}");
        return 0;
    });

    // ----------------------------------------------------------------- expiry

    public const int ExpirySoonDays = 30;

    /// <summary>
    /// What is on the shelf with a date on it, the first to go bad on top. Sales do not say which carton they came from, so what
    /// arrived first counts as sold first: what is left belongs to the newest arrivals. A count with a date stands for all that was there.
    /// </summary>
    public List<ExpiryLot> ExpiryDates()
    {
        var left = Stock().Where(r => r.Qty > 0).ToDictionary(r => r.Product.Id, r => (r.Product, r.Qty));
        var lots = new List<ExpiryLot>();
        foreach (var a in _db.Query("SELECT i.product_id, i.change, i.qty, i.expires, d.kind, d.number, d.created_at, d.supplier_name FROM stock_doc_item i JOIN stock_doc d ON d.id = i.doc_id " +
            "WHERE i.product_id IN (SELECT product_id FROM stock_doc_item WHERE expires <> '') AND (i.change > 0 OR i.expires <> '') ORDER BY d.created_at DESC, i.id DESC",
            r => (Id: r.Long("product_id"), Change: r.Long("change"), Qty: r.Long("qty"), Expires: r.Text("expires"), Count: r.Int("kind") == (int)StockKind.InventoryCount, Number: r.Text("number"), At: r.Time("created_at"), By: r.Text("supplier_name"))))
        {
            if (!left.TryGetValue(a.Id, out var s) || s.Qty <= 0) continue;
            var all = a.Count && a.Expires != "";
            var part = Math.Min(s.Qty, all ? a.Qty : a.Change);
            left[a.Id] = (s.Product, all ? 0 : s.Qty - part);
            if (a.Expires == "" || part <= 0) continue;
            var day = DateTime.ParseExact(a.Expires, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            lots.Add(new(s.Product, day, (day - Now.Date).Days, part, a.Number, a.At, a.By));
        }
        return lots.OrderBy(l => l.Expires).ThenBy(l => l.Product.Name).ToList();
    }

    // ---------------------------------------------------------------- reorder

    /// <summary>
    /// What is at its warning or run out. How many and from whom are on the product; when they are not,
    /// it is what was bought last time.
    /// </summary>
    public List<ReorderLine> Reorder()
    {
        var sold = StockFlows(Now.Date.AddDays(-29), Now);
        var last = _db.Query("SELECT i.product_id, i.change, d.supplier_id FROM stock_doc_item i JOIN stock_doc d ON d.id = i.doc_id WHERE i.id IN " +
            "(SELECT MAX(x.id) FROM stock_doc_item x JOIN stock_doc y ON y.id = x.doc_id WHERE y.kind = 1 GROUP BY x.product_id)",
            r => (Id: r.Long("product_id"), Qty: r.Long("change"), By: r.LongOrNull("supplier_id"))).ToDictionary(x => x.Id);
        var names = Customers().ToDictionary(c => c.Id, c => c.Name);
        return Stock().Where(r => r.IsLow && r.Product.Enabled && !r.Product.IsDeal).Select(r =>
        {
            var p = r.Product;
            var before = last.GetValueOrDefault(p.Id);
            var by = p.SupplierId ?? before.By;
            return new ReorderLine(p, r.Qty, sold.GetValueOrDefault(p.Id)?.Sold ?? 0, p.OrderQty > 0 ? p.OrderQty : before.Qty, by, by is { } id ? names.GetValueOrDefault(id, "") : "");
        }).OrderBy(x => x.Supplier == "").ThenBy(x => x.Supplier).ThenBy(x => x.Product.Name).ToList();
    }

    // ----------------------------------------------------------------- profit

    // A refund takes back the cost its sale was saved with, not today's.
    const string CostThen = "COALESCE(o.cost, i.cost)";

    List<ProfitLine> Profit(string key, string order, DateTime from, DateTime to) => _db.Query(
        $"SELECT {key} AS k, SUM({Sign} * (i.qty * i.contains / 1000)) AS q, SUM({Sign} * (i.total - i.tax)) AS s, SUM({Sign} * ((i.qty * {CostThen} + 500) / 1000)) AS c, " +
        $"SUM(CASE WHEN {CostThen} = 0 AND d.is_refund = 0 THEN 1 ELSE 0 END) AS n FROM document d {Items} LEFT JOIN document_item o ON o.id = i.refund_of " +
        $"WHERE d.created_at >= $1 AND d.created_at < $2 GROUP BY k ORDER BY {order}",
        r => new ProfitLine(r.Text("k"), r.Long("q"), r.Long("s"), r.Long("c"), r.Int("n")), from.Date, to.Date.AddDays(1));

    /// <summary>Under the product's name of today, the most earned on top.</summary>
    public List<ProfitLine> ProfitByProduct(DateTime from, DateTime to) => Profit("COALESCE((SELECT p.name FROM product p WHERE p.id = i.product_id), i.name)", "s - c DESC", from, to);
    public List<ProfitLine> ProfitByDay(DateTime from, DateTime to) => Profit("substr(d.created_at, 1, 10)", "k", from, to);

    /// <summary>All of it in one line.</summary>
    public ProfitLine ProfitTotal(DateTime from, DateTime to) => Profit("''", "k", from, to).FirstOrDefault() ?? new("", 0, 0, 0, 0);

    /// <summary>Expired, spoiled, damaged or missing goods, at what they cost.</summary>
    public long LostCost(DateTime from, DateTime to) => _db.Scalar("SELECT COALESCE(SUM(total), 0) FROM stock_doc WHERE kind = 2 AND created_at >= $1 AND created_at < $2", from.Date, to.Date.AddDays(1));
}
