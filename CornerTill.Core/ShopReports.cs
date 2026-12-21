namespace CornerTill.Core;

public enum CashKind { Sale = 1, Refund = 2, Collected = 3, In = 4, Out = 5 }

/// <summary>One time cash went into or came out of a register. Amount is minus when it came out.</summary>
public record CashMove(DateTime At, CashKind Kind, string Number, string Customer, string Reason, string User, string Register, long Amount)
{
    /// <summary>What was in the register after it. Only filled for the day that is still open.</summary>
    public long Left { get; init; }
    public string KindText => Kind switch
    {
        CashKind.Sale => "Cash sale", CashKind.Refund => "Refund", CashKind.Collected => "Credit paid", CashKind.In => "Cash in", _ => "Cash out",
    };
}

/// <summary>Who came on one day. Every bill is one customer served; a name is known only when one was chosen on the sale.</summary>
public record DayCustomers(DateTime Day, int Bills, int People, int NoName, int Refunds, long Sales, long RefundTotal);

/// <summary>The whole shop between two dates, on one paper.</summary>
public record PeriodSummary(int Bills, int People, int WithName, int NoName, long Sales, long Discount, long Tax, int Refunds, long RefundTotal, long CreditCollected,
    long CashSales, long CashRefunds, long CashCollected, long CashIn, long CashOut)
{
    public long Net => Sales - RefundTotal;
    public long CashChange => CashSales - CashRefunds + CashCollected + CashIn - CashOut;
}

public sealed partial class Shop
{
    // Cash is every payment type that can give change. A refund taken off a debt (collected = 2) moves no money.
    const string CashSelect = "SELECT c.*, COALESCE((SELECT g.name FROM register g WHERE g.id = c.register_id), '') AS register_name FROM (" +
        "SELECT p.created_at AS at, CASE WHEN d.is_refund = 1 THEN 2 WHEN p.collected = 1 THEN 3 ELSE 1 END AS kind, d.number AS number, d.customer_name AS customer, " +
        "CASE WHEN d.is_refund = 1 THEN d.note ELSE '' END AS reason, p.user_name AS user_name, CASE WHEN d.is_refund = 1 THEN -p.amount ELSE p.amount END AS amount, " +
        "p.z_id AS z_id, p.register_id AS register_id, p.id AS id FROM payment p JOIN document d ON d.id = p.document_id JOIN payment_type t ON t.id = p.payment_type_id " +
        "WHERE p.collected < 2 AND t.change_allowed = 1 AND p.amount <> 0 " +
        "UNION ALL SELECT created_at, CASE WHEN is_in = 1 THEN 4 ELSE 5 END, '', '', reason, user_name, CASE WHEN is_in = 1 THEN amount ELSE -amount END, z_id, register_id, id FROM cash_entry) c ";

    static CashMove ReadCash(Db.Row r) => new(r.Time("at"), (CashKind)r.Int("kind"), r.Text("number"), r.Text("customer"), r.Text("reason"), r.Text("user_name"), r.Text("register_name"), r.Long("amount"));

    /// <summary>This register since its last end of day, oldest first, with what was left after each.</summary>
    public List<CashMove> CashNow()
    {
        var left = 0L;
        return _db.Query(CashSelect + "WHERE c.z_id IS NULL AND c.register_id = $1 ORDER BY c.at, c.kind, c.id", ReadCash, RegisterId).Select(m => m with { Left = left += m.Amount }).ToList();
    }

    /// <summary>Every register between two dates, oldest first.</summary>
    public List<CashMove> CashMoves(DateTime from, DateTime to) =>
        _db.Query(CashSelect + "WHERE c.at >= $1 AND c.at < $2 ORDER BY c.at, c.kind, c.id", ReadCash, from.Date, to.Date.AddDays(1));

    /// <summary>The cash a refund took out of the register; 0 when it was given back another way.</summary>
    public long CashGiven(long refund) => _db.Scalar("SELECT COALESCE(SUM(p.amount), 0) FROM payment p JOIN document d ON d.id = p.document_id JOIN payment_type t ON t.id = p.payment_type_id " +
        "WHERE p.document_id = $1 AND d.is_refund = 1 AND p.collected < 2 AND t.change_allowed = 1", refund);

    public List<DayCustomers> CustomersByDay(DateTime from, DateTime to) => _db.Query(
        "SELECT substr(created_at, 1, 10) AS k, SUM(CASE WHEN is_refund = 0 THEN 1 ELSE 0 END) AS bills, COUNT(DISTINCT CASE WHEN is_refund = 0 THEN customer_id END) AS people, " +
        "SUM(CASE WHEN is_refund = 0 AND customer_id IS NULL THEN 1 ELSE 0 END) AS noname, SUM(CASE WHEN is_refund = 1 THEN 1 ELSE 0 END) AS refunds, " +
        "SUM(CASE WHEN is_refund = 0 THEN total ELSE 0 END) AS sales, SUM(CASE WHEN is_refund = 1 THEN total ELSE 0 END) AS back " +
        "FROM document WHERE created_at >= $1 AND created_at < $2 GROUP BY k ORDER BY k",
        r => new DayCustomers(DateTime.ParseExact(r.Text("k"), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), r.Int("bills"), r.Int("people"), r.Int("noname"), r.Int("refunds"), r.Long("sales"), r.Long("back")),
        from.Date, to.Date.AddDays(1));

    public PeriodSummary Summary(DateTime from, DateTime to)
    {
        var docs = Documents(from, to);
        var sales = docs.Where(d => !d.IsRefund).ToList();
        var back = docs.Where(d => d.IsRefund).ToList();
        var cash = CashMoves(from, to);
        long Cash(CashKind k) => Math.Abs(cash.Where(m => m.Kind == k).Sum(m => m.Amount));
        var named = sales.Where(d => d.CustomerId != null).ToList();
        return new(sales.Count, named.Select(d => d.CustomerId).Distinct().Count(), named.Count, sales.Count - named.Count, sales.Sum(d => d.Total),
            sales.Sum(d => d.Discount) - back.Sum(d => d.Discount), sales.Sum(d => d.Tax) - back.Sum(d => d.Tax), back.Count, back.Sum(d => d.Total),
            _db.Scalar("SELECT COALESCE(SUM(amount), 0) FROM payment WHERE collected = 1 AND created_at >= $1 AND created_at < $2", from.Date, to.Date.AddDays(1)),
            Cash(CashKind.Sale), Cash(CashKind.Refund), Cash(CashKind.Collected), Cash(CashKind.In), Cash(CashKind.Out));
    }
}

/// <summary>All lines sold at one tax rate. Rate is hundredths of a percent; Unknown = older lines sold before the rate was kept.</summary>
public record TaxAtRate(long Rate, bool Unknown, long Net, long Tax, long Total, int Bills)
{
    public string RateText => Unknown ? "Rate not saved (older sales)" : Rate == 0 ? "No tax" : (Rate / 100m).ToString("0.##") + "%";
}

/// <summary>What came in from suppliers for one product. Quantities are singles (thousandths), money paisa.</summary>
public record BoughtProduct(long ProductId, string Code, string Name, string Unit, long Bought, long Cost, long Returned, long ReturnedCost, int Papers, DateTime Last, string Suppliers)
{
    public long NetQty => Bought - Returned;
    public long NetCost => Cost - ReturnedCost;
    /// <summary>What one single cost on average, returns left out.</summary>
    public long AverageCost => Bought == 0 ? 0 : Money.Round(Cost * 1000m / Bought);
}

public sealed partial class Shop
{
    /// <summary>Sales and refunds between two dates, one line per tax rate. Refunds are taken off.</summary>
    public List<TaxAtRate> TaxByRate(DateTime from, DateTime to) => _db.Query(
        "SELECT i.tax_rate AS r, CASE WHEN i.tax_rate = 0 AND i.tax <> 0 THEN 1 ELSE 0 END AS u, " +
        "SUM(CASE WHEN d.is_refund = 1 THEN -1 ELSE 1 END * (i.total - i.tax)) AS net, SUM(CASE WHEN d.is_refund = 1 THEN -1 ELSE 1 END * i.tax) AS tax, " +
        "SUM(CASE WHEN d.is_refund = 1 THEN -1 ELSE 1 END * i.total) AS total, COUNT(DISTINCT CASE WHEN d.is_refund = 0 THEN d.id END) AS n " +
        "FROM document d JOIN document_item i ON i.document_id = d.id WHERE d.created_at >= $1 AND d.created_at < $2 GROUP BY r, u ORDER BY u, r DESC",
        r => new TaxAtRate(r.Long("r"), r.Bool("u"), r.Long("net"), r.Long("tax"), r.Long("total"), r.Int("n")), from.Date, to.Date.AddDays(1));

    /// <summary>Purchases and returns to suppliers between two dates, one line per product, most spent first.</summary>
    public List<BoughtProduct> PurchasesByProduct(DateTime from, DateTime to) => _db.Query(
        "SELECT i.product_id AS pid, COALESCE(p.code, MAX(i.code)) AS code, COALESCE(p.name, MAX(i.name)) AS name, COALESCE((SELECT u.name FROM unit u WHERE u.id = p.unit_id), MAX(i.unit)) AS unit, " +
        "SUM(CASE WHEN d.kind = 1 THEN ABS(i.change) ELSE 0 END) AS bought, SUM(CASE WHEN d.kind = 1 THEN i.total ELSE 0 END) AS cost, " +
        "SUM(CASE WHEN d.kind = 4 THEN ABS(i.change) ELSE 0 END) AS back, SUM(CASE WHEN d.kind = 4 THEN ABS(i.total) ELSE 0 END) AS backcost, " +
        "COUNT(DISTINCT CASE WHEN d.kind = 1 THEN d.id END) AS papers, MAX(CASE WHEN d.kind = 1 THEN d.created_at END) AS last, " +
        "GROUP_CONCAT(DISTINCT CASE WHEN d.kind = 1 AND d.supplier_name <> '' THEN d.supplier_name END) AS who " +
        "FROM stock_doc_item i JOIN stock_doc d ON d.id = i.doc_id LEFT JOIN product p ON p.id = i.product_id " +
        "WHERE d.kind IN (1, 4) AND d.created_at >= $1 AND d.created_at < $2 GROUP BY i.product_id ORDER BY cost DESC, name",
        r => new BoughtProduct(r.Long("pid"), r.Text("code"), r.Text("name"), r.Text("unit"), r.Long("bought"), r.Long("cost"), r.Long("back"), r.Long("backcost"), r.Int("papers"),
            r.Text("last") == "" ? DateTime.MinValue : r.Time("last"), r.Text("who").Replace(",", ", ")),
        from.Date, to.Date.AddDays(1));
}
