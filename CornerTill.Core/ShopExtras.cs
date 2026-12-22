namespace CornerTill.Core;

/// <summary>One product inside a deal, and how many of it (thousandths of its own unit) are in one deal.</summary>
public class ProductPart
{
    public long ProductId { get; set; }
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public bool AllowFraction { get; set; }
    public long Qty { get; set; } = Money.One;
    public long Cost { get; set; }
}

/// <summary>A table of the shop. The sale that is open on it carries its name as the order number.</summary>
public class DiningTable
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Area { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public override string ToString() => Name;
}

/// <summary>One time points were given, used or corrected. Minus when they were used.</summary>
public record PointsMove(DateTime At, string What, string Number, long Points, long Left, string User);

public sealed partial class Shop
{
    // ---------------------------------------------------------- loyalty points

    public const string PointsCode = "POINTS";
    enum PointsKind { Earned = 1, Used = 2, GivenBack = 3, TakenBack = 4, ByHand = 5 }

    public bool PointsOn => Flag("points.on");
    /// <summary>Paisa to spend for one point.</summary>
    long PointsPer => Math.Max(1, Number("points.per")) * 100L;
    /// <summary>What one point pays for, paisa.</summary>
    long PointsWorth => Math.Max(1, Number("points.worth"));

    public long Points(long customer) => _db.Scalar("SELECT COALESCE(SUM(points), 0) FROM points_entry WHERE customer_id = $1", customer);

    /// <summary>The most this customer can pay with points.</summary>
    public long PointsMoney(long customer) => Math.Max(0, Points(customer)) * PointsWorth;

    void AddPoints(long customer, long points, PointsKind kind, long? document, long? sale, string note = "")
    {
        if (points == 0) return;
        _db.Run("INSERT INTO points_entry (customer_id, points, kind, document_id, sale_id, note, user_name, created_at) VALUES ($1,$2,$3,$4,$5,$6,$7,$8)",
            customer, points, kind, document, sale, note, CurrentUser.Name, Now);
    }

    /// <summary>For a mistake, or a present from the owner. The old entries stay.</summary>
    public void CorrectPoints(long customer, long change, string note)
    {
        if (change == 0) throw new ShopException("Enter how many points to add, or a minus to take off.");
        AddPoints(customer, change, PointsKind.ByHand, null, null, Need(note, "Write why the points are changed."));
    }

    void PointsOfSale(long doc, Order o, IReadOnlyList<PaymentPart> parts, long total)
    {
        var paid = parts.Where(p => p.Type.IsPoints).Sum(p => p.Amount);
        if (paid > 0)
        {
            if (!PointsOn) throw new ShopException("Points are switched off.");
            var need = (paid + PointsWorth - 1) / PointsWorth;
            var have = Points(o.Customer!.Id);
            if (need > have) throw new ShopException($"{o.Customer.Name} has {have} points, enough for {Money.Format(Math.Max(0, have) * PointsWorth)}.");
            AddPoints(o.Customer.Id, -need, PointsKind.Used, doc, doc);
        }
        if (PointsOn && o.Customer != null) AddPoints(o.Customer.Id, (total - paid) / PointsPer, PointsKind.Earned, doc, doc);
    }

    /// <summary>What was paid with points on this sale and has not come back yet.</summary>
    long PaidWithPoints(long sale) => _db.Scalar("SELECT COALESCE(SUM(CASE WHEN d.is_refund = 1 THEN -p.amount ELSE p.amount END), 0) FROM payment p JOIN document d ON d.id = p.document_id " +
        "JOIN payment_type t ON t.id = p.payment_type_id WHERE t.code = $2 AND (d.id = $1 OR d.refund_of = $1)", sale, PointsCode);

    /// <summary>Points used come back, and points earned on what came back are taken off again.</summary>
    void PointsOfRefund(long refund, SaleDocument sale)
    {
        if (sale.CustomerId is not { } customer) return;
        long Sum(string kinds) => _db.Scalar($"SELECT COALESCE(SUM(points), 0) FROM points_entry WHERE sale_id = $1 AND kind IN ({kinds})", sale.Id);
        var paid = _db.Scalar("SELECT COALESCE(SUM(p.amount), 0) FROM payment p JOIN payment_type t ON t.id = p.payment_type_id WHERE p.document_id = $1 AND t.code = $2", sale.Id, PointsCode);
        var (used, earned) = (-Sum("2"), Sum("1"));
        var open = PaidWithPoints(sale.Id);
        if (paid > 0) AddPoints(customer, Money.Round(used * (decimal)(paid - open) / paid) - Sum("3"), PointsKind.GivenBack, refund, sale.Id);
        var money = sale.Total - paid;
        if (earned > 0 && money > 0) AddPoints(customer, (long)(earned * (decimal)(money - (ReturnedOf(sale.Id) - (paid - open))) / money) - earned - Sum("4"), PointsKind.TakenBack, refund, sale.Id);
    }

    /// <summary>Earned and used on one bill, and what the customer had after it. Null when the bill has nothing to do with points.</summary>
    public (long Earned, long Used, long Left)? PointsOf(SaleDocument d)
    {
        var last = _db.Scalar("SELECT COALESCE(MAX(id), 0) FROM points_entry WHERE document_id = $1", d.Id);
        if (last == 0 || d.CustomerId == null) return null;
        long Sum(string sign) => Math.Abs(_db.Scalar($"SELECT COALESCE(SUM(points), 0) FROM points_entry WHERE document_id = $1 AND points {sign} 0", d.Id));
        return (Sum(">"), Sum("<"), _db.Scalar("SELECT SUM(points) FROM points_entry WHERE customer_id = $1 AND id <= $2", d.CustomerId, last));
    }

    public List<PointsMove> PointsHistory(long customer)
    {
        var left = 0L;
        var list = _db.Query("SELECT e.*, d.number FROM points_entry e LEFT JOIN document d ON d.id = e.document_id WHERE e.customer_id = $1 ORDER BY e.id", r => new PointsMove(r.Time("created_at"),
            (PointsKind)r.Int("kind") switch { PointsKind.Earned => "Earned", PointsKind.Used => "Used to pay", PointsKind.GivenBack => "Given back with a refund", PointsKind.TakenBack => "Taken off with a refund", _ => r.Text("note") },
            r.Text("number"), r.Long("points"), left += r.Long("points"), r.Text("user_name")), customer);
        list.Reverse();
        return list;
    }

    /// <summary>The customer behind a scanned loyalty card.</summary>
    public Customer? CustomerByCard(string card) => card.Trim() == "" ? null :
        _db.Query("SELECT * FROM customer WHERE card = $1 AND is_customer = 1 AND enabled = 1 AND deleted = 0", ReadCustomer, card.Trim()).FirstOrDefault();

    // ------------------------------------------------------------------- deals

    /// <summary>A deal holds no stock of its own. Selling one takes its products off the shelf.</summary>
    void CheckParts(Product p)
    {
        if (p.Parts.Count == 0) return;
        if (p.Packs.Count > 0) throw new ShopException("A deal cannot have packs. Remove the packs or the products in it.");
        if (p.AllowFraction) throw new ShopException("A deal is sold in whole numbers. Choose another unit, for example Piece.");
        if (p.Id != 0 && _db.Scalar("SELECT is_service FROM product WHERE id = $1", p.Id) == 0 && StockOf(p.Id) is not 0 and var left) throw new ShopException($"{Money.FormatQty(left)} of {p.Name} are in stock. Count it to 0 first, then make it a deal.");
        if (p.Id != 0 && UsedIn(p.Id) is { Length: > 0 } other) throw new ShopException($"{p.Name} is itself inside the deal \"{other}\".");
        foreach (var part in p.Parts)
        {
            var q = _db.Query("SELECT p.name, COALESCE(u.allow_fraction, 0) AS part, (SELECT COUNT(*) FROM product_part x WHERE x.product_id = p.id) AS deal FROM product p LEFT JOIN unit u ON u.id = p.unit_id WHERE p.id = $1 AND p.deleted = 0",
                r => (Name: r.Text("name"), Part: r.Bool("part"), Deal: r.Int("deal") > 0), part.ProductId).FirstOrDefault();
            if (q.Name == null) throw new ShopException("A product in this deal is no longer on the list.");
            if (q.Deal || part.ProductId == p.Id) throw new ShopException($"{q.Name} is a deal itself. Put its products in one by one.");
            if (part.Qty <= 0) throw new ShopException($"Enter how many {q.Name} are in the deal.");
            if (!q.Part && part.Qty % Money.One != 0) throw new ShopException($"{q.Name} is counted in whole numbers only.");
        }
        if (p.Parts.GroupBy(x => x.ProductId).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ShopException($"{twice.First().Name} is in the deal twice.");
        p.IsService = true;
    }

    string UsedIn(long product) => _db.Query("SELECT p.name FROM product_part x JOIN product p ON p.id = x.product_id WHERE x.part_id = $1 AND p.deleted = 0", r => r.Text("name"), product).FirstOrDefault() ?? "";

    // ------------------------------------------------------ two of the same product

    /// <summary>
    /// One product was entered twice: the second one's barcodes, packs and stock go to the first, and the second leaves the lists.
    /// The stock moves with a count paper, so nothing that is already written changes.
    /// </summary>
    public void MergeProducts(long keep, long other) => _db.InTransaction(() =>
    {
        var said = Quietly(() => Merge(keep, other));
        Note("Products", "Two products joined", said);
        return 0;
    });

    string Merge(long keep, long other)
    {
        if (keep == other) throw new ShopException("Choose two different products.");
        var all = Products();
        var (a, b) = (all.FirstOrDefault(p => p.Id == keep), all.FirstOrDefault(p => p.Id == other));
        if (a == null || b == null) throw new ShopException("This product is no longer on the list.");
        if (a.IsDeal || b.IsDeal) throw new ShopException("A deal cannot be joined with another product.");
        if (a.IsService != b.IsService) throw new ShopException("One of them is a service and has no stock. They are not the same product.");
        if (a.UnitId != b.UnitId) throw new ShopException($"{a.Name} is counted in {a.UnitName} and {b.Name} in {b.UnitName}. Give them the same unit first.");
        if (_db.Scalar("SELECT COUNT(*) FROM pos_order_item WHERE product_id = $1", other) > 0) throw new ShopException($"{b.Name} is on a sale that is still open. Finish that sale first.");
        if (_db.Scalar("SELECT COUNT(*) FROM product_part x JOIN product_part y ON y.product_id = x.product_id WHERE x.part_id = $1 AND y.part_id = $2", keep, other) > 0) throw new ShopException("Both are inside the same deal. Change the deal first.");
        var moved = a.IsService ? 0 : StockOf(other);
        if (moved != 0)
        {
            var sum = StockOf(keep) + moved;
            if (sum < 0) throw new ShopException("Together they are below zero in stock. Count them first.");
            SaveStock(StockKind.InventoryCount, [new() { Product = b, Qty = 0, Cost = b.Cost }, new() { Product = a, Qty = sum, Cost = a.Cost }], note: $"{b.Name} ({b.Code}) joined with {a.Name} ({a.Code})");
        }
        _db.Run("DELETE FROM barcode WHERE product_id = $1", other);
        a.Barcodes.AddRange(b.Barcodes);
        foreach (var k in b.Packs)
        {
            var same = a.Packs.FirstOrDefault(x => x.UnitId == k.UnitId && x.Contains == k.Contains);
            if (same == null) a.Packs.Add(k);
            else if (same.Barcode == "") same.Barcode = k.Barcode;
            else if (k.Barcode != "") throw new ShopException($"Both have a {k.Label} with a barcode. Remove one of them first.");
        }
        // Its own packs leave it first, or their barcodes would be taken twice.
        _db.Run("DELETE FROM product_pack WHERE product_id = $1", other);
        SaveProduct(a);
        _db.Run("UPDATE product_part SET part_id = $1 WHERE part_id = $2", keep, other);
        _db.Run("UPDATE offer SET product_id = $1 WHERE product_id = $2", keep, other);
        _db.Run("DELETE FROM price_list_item WHERE product_id = $1", other);
        _db.Run("UPDATE product SET deleted = 1, updated_at = $2 WHERE id = $1", other, Now);
        return $"{b.Name} (code {b.Code}) went into {a.Name} (code {a.Code})" + (moved == 0 ? "" : $", with {Money.FormatQty(moved)} in stock");
    }

    // ----------------------------------------------------------- at the counter

    public int OpenOrderCount => (int)_db.Scalar("SELECT COUNT(*) FROM pos_order");

    /// <summary>The cashier's own buttons, in the cashier's own order. An empty list is a choice too: no buttons at all. Null = no own choice, so the till picks what sells most.</summary>
    public void SetQuick(IEnumerable<long>? products, bool everybody = false)
    {
        var text = products == null ? "" : string.Join(",", products.Distinct()) is { Length: > 0 } ids ? ids : NoQuick;
        if (everybody) SetForAll("quick.list", text); else SetMine("quick.list", text);
    }

    const string NoQuick = "none";

    /// <summary>The products on the sale screen's own buttons: the cashier's own, or the ones the owner chose, or else what was sold most in the last 30 days.</summary>
    public (bool Chosen, List<Product> List) QuickProducts(List<Product> all, int most)
    {
        if (Mine("quick.list") == NoQuick) return (true, []);
        var mine = Mine("quick.list").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => all.FirstOrDefault(p => p.Id.ToString() == x)).OfType<Product>().ToList();
        if (mine.Count > 0) return (true, mine);
        if (all.Where(p => p.Favourite).ToList() is { Count: > 0 } own) return (true, own);
        var ids = _db.Query("SELECT i.product_id AS p FROM document_item i JOIN document d ON d.id = i.document_id WHERE d.is_refund = 0 AND i.product_id IS NOT NULL AND d.created_at >= $1 " +
            "GROUP BY i.product_id ORDER BY COUNT(*) DESC, i.product_id LIMIT $2", r => r.Long("p"), Now.Date.AddDays(-30), most);
        return (false, ids.Select(id => all.FirstOrDefault(p => p.Id == id)).OfType<Product>().ToList());
    }

    /// <summary>The age to ask for: the product's own, or the highest of what is inside a deal.</summary>
    public static int AgeFor(Product p, IEnumerable<Product> all) =>
        p.Parts.Select(x => all.FirstOrDefault(y => y.Id == x.ProductId)?.MinAge ?? 0).Append(p.MinAge).Max();

    /// <summary>A label from the scale: which product, and how much was weighed.</summary>
    public (Product Product, long Qty)? Weighed(string code, IEnumerable<Product> products)
    {
        if (!Flag("scale.on") || ScaleLabel.Read(code, Setting("scale.mark")) is not { } label) return null;
        var p = products.FirstOrDefault(p => p.Code.TrimStart('0') == label.Code) ?? throw new ShopException($"The scale label is for code {label.Code}, but no product has this code.");
        return p.AllowFraction ? (p, label.Qty) : throw new ShopException($"{p.Name} is not sold by weight. Give it the unit Kg.");
    }

    /// <summary>True when nothing has happened on this till since its day was closed, so the cash in the drawer should be counted.</summary>
    public bool NeedsStartingCash => Flag("cash.askStart") && _db.Scalar(
        $"SELECT (SELECT COUNT(*) FROM document WHERE z_id IS NULL AND register_id = {RegisterId}) + (SELECT COUNT(*) FROM cash_entry WHERE z_id IS NULL AND register_id = {RegisterId})") == 0;

    public static readonly (string Key, string Text)[] CashierRights =
        [("discount", "Give a discount"), ("price", "Change a price"), ("void", "Void a saved item or a whole sale"), ("refund", "Give a refund"), ("cash", "Put cash in or take it out"), ("drawer", "Open the drawer without a sale"), ("close", "Close the day (Z report)"),
         ("product", "Change a product: name, price, cost, barcode"), ("stock", "Save a stock paper, a count, or a payment to a supplier"), ("lists", "Change a customer, a supplier, a table, a unit or a void reason"),
         ("money", "Add or change offers, price lists, tax rates and payment types"), ("reports", "See the dashboard and the reports"), ("settings", "Change the till's settings")];

    /// <summary>Managers may do everything; what cashiers may do is set in Settings. Adding a product, a customer or a supplier is free for everybody; deleting always asks for a manager and is not on this list.</summary>
    public bool May(string right) => CurrentUser.IsManager || Flag("cashier." + right);

    /// <summary>The manager whose PIN this is, for allowing one thing at a cashier's till.</summary>
    public User ManagerByPin(string pin)
    {
        var managers = Users(true).Where(u => u.IsManager && u.HasPin).ToList();
        if (managers.Count == 0) throw new ShopException("No manager has a PIN yet. Set one in Management, Users & security.");
        return managers.FirstOrDefault(u => CheckPin(u.Id, pin)) ?? throw new ShopException("This is not a manager's PIN.");
    }

    public void LogDrawer(string reason) => _db.Run("INSERT INTO drawer_log (reason, user_name, created_at, register_id) VALUES ($1,$2,$3,$4)", reason.Trim(), CurrentUser.Name, Now, RegisterId);

    public List<string[]> DrawerOpenings(DateTime from, DateTime to) => _db.Query("SELECT l.*, g.name AS register_name FROM drawer_log l JOIN register g ON g.id = l.register_id WHERE l.created_at >= $1 AND l.created_at < $2 ORDER BY l.id DESC",
        r => new[] { r.Time("created_at").ToString("dd-MM-yyyy HH:mm"), r.Text("register_name"), r.Text("reason"), r.Text("user_name") }, from.Date, to.Date.AddDays(1));

    // ------------------------------------------------------ tables and the kitchen

    public List<DiningTable> Tables(bool enabledOnly = false) => _db.Query("SELECT * FROM dining_table WHERE enabled = 1 OR $1 = 0 ORDER BY area, LENGTH(name), name",
        r => new DiningTable { Id = r.Long("id"), Name = r.Text("name"), Area = r.Text("area"), Enabled = r.Bool("enabled") }, enabledOnly);

    public void SaveTable(DiningTable t)
    {
        t.Name = Need(t.Name, "Enter the table's name, for example Table 4.");
        if (t.Name.Length > 20) throw new ShopException("The name is too long.");
        NoTwin("dining_table", t.Id, t.Name, "There is already a table with this name.");
        var (isNew, before) = (t.Id == 0, Was(t.Id, () => Tables(), x => x.Id));
        if (t.Id == 0) t.Id = _db.Insert("INSERT INTO dining_table (name) VALUES ($1)", t.Name);
        _db.Run("UPDATE dining_table SET name=$2, area=$3, enabled=$4 WHERE id=$1", t.Id, t.Name, t.Area.Trim(), t.Enabled);
        Changed("Lists", "Table", isNew, before, t, Facts);
    }

    /// <summary>Those of the items that the kitchen makes: all but the groups switched off for it.</summary>
    public List<OrderItem> ForKitchen(IEnumerable<OrderItem> items)
    {
        var not = _db.Query("SELECT p.id FROM product p JOIN product_group g ON g.id = p.group_id WHERE g.kitchen = 0", r => r.Long("id")).ToHashSet();
        return items.Where(i => !not.Contains(i.ProductId)).ToList();
    }
}
