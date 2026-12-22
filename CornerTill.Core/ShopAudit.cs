namespace CornerTill.Core;

/// <summary>One line of the audit trail: who did what, when, on which till, and which manager allowed it.</summary>
public record AuditLine(long Id, DateTime At, string Register, string User, string AllowedBy, string Area, string What, string Detail);

/// <summary>
/// The audit trail. Every change in the office is written down as it is saved, in the same step as the change itself, so
/// a line is there exactly when the change is. Lines are only ever added; nothing here changes or deletes one.
/// Sales, refunds, voids, cash in and out and drawer openings have their own lists and are not repeated here.
/// </summary>
public sealed partial class Shop
{
    /// <summary>
    /// The manager whose PIN allowed what a cashier is doing right now. The screens set it when the PIN is typed and take it
    /// away when that piece of work is over. It is never used for a manager's own work.
    /// </summary>
    public string Approver { get; set; } = "";

    /// <summary>Above zero while a whole file or a join is being saved: that is one line, not one for each product in it.</summary>
    int _quiet;

    T Quietly<T>(Func<T> work)
    {
        _quiet++;
        try { return work(); }
        finally { _quiet--; }
    }

    /// <summary>Writes one line. <paramref name="allowedBy"/> is only given when a manager's PIN was typed for exactly this.</summary>
    public void Note(string area, string what, string detail = "", string? allowedBy = null)
    {
        if (_quiet > 0) return;
        if (detail.Length > 700) detail = detail[..700] + "…";
        _db.Run("INSERT INTO audit_log (created_at, user_name, allowed_by, area, what, detail, register_id) VALUES ($1,$2,$3,$4,$5,$6,$7)", Now,
            CurrentUser.Id == 0 ? "The till itself" : CurrentUser.Name, allowedBy ?? (CurrentUser.IsManager ? "" : Approver), area, what, detail, RegisterId);
    }

    /// <summary>A manager typed their PIN at a cashier's till. It is written down even when the cashier then changes nothing.</summary>
    public void NoteAllowed(string what, User manager) => Note("Permission", "A manager's PIN was typed", what, manager.Name);

    /// <summary>Newest first. The search looks in every column.</summary>
    public List<AuditLine> AuditTrail(DateTime from, DateTime to, string search = "") => _db.Query(
        "SELECT l.*, COALESCE(g.name, '') AS register_name FROM audit_log l LEFT JOIN register g ON g.id = l.register_id WHERE l.created_at >= $1 AND l.created_at < $2 " +
        "AND ($3 = '' OR l.user_name LIKE $4 ESCAPE '\\' OR l.allowed_by LIKE $4 ESCAPE '\\' OR l.area LIKE $4 ESCAPE '\\' OR l.what LIKE $4 ESCAPE '\\' OR l.detail LIKE $4 ESCAPE '\\') ORDER BY l.id DESC",
        r => new AuditLine(r.Long("id"), r.Time("created_at"), r.Text("register_name"), r.Text("user_name"), r.Text("allowed_by"), r.Text("area"), r.Text("what"), r.Text("detail")),
        from.Date, to.Date.AddDays(1), search.Trim(), Like(search));

    // ------------------------------------------------------- before and after

    static string YesNo(bool b) => b ? "Yes" : "No";
    static string Blank(string v) => v == "" ? "(nothing)" : v;

    /// <summary>What it was before it is saved again. Null for something new, and while a whole file is read.</summary>
    T? Was<T>(long id, Func<List<T>> all, Func<T, long> key) where T : class => _quiet > 0 || id == 0 ? null : all().FirstOrDefault(x => key(x) == id);

    /// <summary>
    /// Writes "added" with what it is, or "changed" with each thing that is different, before and after. Saved again with
    /// nothing different, it writes nothing. The first of the facts is the name.
    /// </summary>
    void Changed<T>(string area, string kind, bool isNew, T? before, T after, Func<T, (string Name, string Value)[]> facts) where T : class
    {
        if (_quiet > 0) return;
        var now = facts(after);
        if (isNew || before == null)
        {
            Note(area, kind + " added", string.Join("; ", now.Where(f => f.Value is not ("" or "No" or "0" or "0.00")).Select((f, i) => i == 0 ? f.Value : $"{f.Name}: {f.Value}")));
            return;
        }
        var was = facts(before);
        var diff = was.Zip(now).Where(x => x.First.Value != x.Second.Value).Select(x => $"{x.First.Name}: {Blank(x.First.Value)} → {Blank(x.Second.Value)}").ToList();
        if (diff.Count > 0) Note(area, kind + " changed", $"{was[0].Value}: {string.Join("; ", diff)}");
    }

    static (string, string)[] Facts(Product p) =>
    [
        ("Name", p.Name), ("Code", p.Code), ("Barcodes", string.Join(", ", p.Barcodes.Order())), ("Group", p.GroupName), ("Unit", p.UnitName), ("Cost", Money.Format(p.Cost)), ("Sale price", Money.Format(p.Price)),
        ("Taxes", p.TaxText), ("Price includes tax", YesNo(p.TaxIncluded)), ("Price can be changed at the till", YesNo(p.PriceChangeAllowed)), ("Service", YesNo(p.IsService)), ("Active", YesNo(p.Enabled)),
        ("Packs", string.Join(", ", p.Packs.Select(k => $"{k.Label} at {Money.Format(k.Price)} {k.Barcode}".Trim()))), ("In the deal", string.Join(", ", p.Parts.Select(x => $"{Money.FormatQty(x.Qty)} {x.Name}"))),
        ("Low stock mark", Money.FormatQty(p.LowStock)), ("Quantity to order", Money.FormatQty(p.OrderQty)), ("Age to ask for", p.MinAge.ToString()), ("Description", p.Description),
    ];

    (string, string)[] Facts(ProductGroup g, List<ProductGroup> all) => [("Name", g.Name), ("Inside", all.FirstOrDefault(x => x.Id == g.ParentId)?.Name ?? ""), ("Colour", g.Color), ("Printed for the kitchen", YesNo(g.Kitchen))];

    (string, string)[] Facts(Customer c) =>
    [
        ("Name", c.Name), ("Code", c.Code), ("Phone", c.Phone), ("Type", c.IsCustomer && c.IsSupplier ? "Customer and supplier" : c.IsSupplier ? "Supplier" : "Customer"), ("Email", c.Email), ("Address", c.Address),
        ("Tax number", c.TaxNumber), ("Discount", c.DiscountPercent == 0 ? "" : $"{c.DiscountPercent / 100m:0.##}%"), ("Pays no tax", YesNo(c.TaxExempt)), ("Card", c.Card), ("Price list", c.PriceListId is { } list ? PriceLists().FirstOrDefault(x => x.Id == list)?.Name ?? "" : ""), ("Active", YesNo(c.Enabled)),
    ];

    static (string, string)[] Facts(User u) => [("Name", u.Name), ("Access", u.LevelText), ("Active", YesNo(u.Enabled))];
    static (string, string)[] Facts(Unit u) => [("Name", u.Name), ("Sold in parts", YesNo(u.AllowFraction)), ("Active", YesNo(u.Enabled))];
    static (string, string)[] Facts(Tax t) => [("Name", t.Name), ("Code", t.Code), ("Rate", t.RateText), ("Active", YesNo(t.Enabled))];
    static (string, string)[] Facts(VoidReason v) => [("Reason", v.Name)];
    static (string, string)[] Facts(Register r) => [("Name", r.Name), ("Active", YesNo(r.Enabled))];
    static (string, string)[] Facts(DiningTable t) => [("Name", t.Name), ("Part of the shop", t.Area), ("Active", YesNo(t.Enabled))];

    static (string, string)[] Facts(PaymentType p) =>
        [("Name", p.Name), ("Quick payment", YesNo(p.Quick)), ("Customer required", YesNo(p.CustomerRequired)), ("Change allowed", YesNo(p.ChangeAllowed)), ("Marks as paid", YesNo(p.MarkAsPaid)), ("Active", YesNo(p.Enabled))];

    static (string, string)[] Facts(Offer o) => [("Name", o.Name), ("The customer gets", o.What), ("For", o.ForText), ("When", o.When), ("Active", YesNo(o.Enabled))];

    static (string, string)[] Facts(PriceList l) =>
        [("Name", l.Name), ("Off every product", l.Percent == 0 ? "" : $"{l.Percent / 100m:0.##}%"), ("Own prices", l.Prices.Count == 0 ? "" : $"{l.Prices.Count} products, {Money.Format(l.Prices.Values.Sum())} together"), ("Active", YesNo(l.Enabled))];

    /// <summary>A stock paper in a line: a few products by name, then how many more.</summary>
    void NoteStock(StockDocument d, IReadOnlyList<StockLine> lines)
    {
        if (_quiet > 0) return;
        var counted = d.Kind == StockKind.InventoryCount;
        var first = StockLines(d.Id).Take(6).Select(l => counted ? $"{l.Name}: {Money.FormatQty(l.Qty - l.Change)} → {Money.FormatQty(l.Qty)}" : $"{l.Name}: {Money.FormatQty(l.Qty)} {l.Unit}".TrimEnd());
        var text = string.Join("; ", first) + (lines.Count > 6 ? $"; and {lines.Count - 6} more" : "");
        var about = string.Join(" · ", new[] { counted ? "" : "Total " + Money.Format(d.Total), d.SupplierName, d.Loss == "" ? "" : "Why: " + d.Loss, d.Note }.Where(x => x != ""));
        Note("Stock", $"{d.KindText} {d.Number}", about == "" ? text : $"{text} ({about})");
    }
}
