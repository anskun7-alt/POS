namespace CornerTill.Core;

public enum OfferKind
{
    /// <summary>Value = hundredths of a percent.</summary>
    Percent,
    /// <summary>Value = paisa off every single.</summary>
    AmountOff,
    /// <summary>Buy 2, get 1 free: the cheapest ones are the free ones.</summary>
    BuyGetFree,
    /// <summary>Any 3 for Value paisa.</summary>
    SetForPrice,
}

/// <summary>A price the shop gives by itself: on one product, a group, or everything, on the days and hours chosen.</summary>
public class Offer
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public OfferKind Kind { get; set; }
    public long Value { get; set; }
    /// <summary>How many must be bought (free ones not counted), or how many are in the set.</summary>
    public int Buy { get; set; } = 2;
    public int Free { get; set; } = 1;
    public long? ProductId { get; set; }
    public long? GroupId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    /// <summary>Bit 0 = Monday … bit 6 = Sunday.</summary>
    public int Days { get; set; } = 127;
    /// <summary>Minutes after midnight. The same start and end = all day. An end before the start goes past midnight.</summary>
    public int Start { get; set; }
    public int End { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>The products it is for; null = everything. Filled when the offers are read.</summary>
    public HashSet<long>? Products { get; set; }
    public string ForText { get; set; } = "Everything";

    public bool Runs(DateTime t)
    {
        if (!Enabled) return false;
        var minute = t.Hour * 60 + t.Minute;
        var day = t.Date;
        if (Start > End && minute < End) day = day.AddDays(-1); // still last night's offer
        else if (Start != End && (Start < End ? minute < Start || minute >= End : minute < Start)) return false;
        return (From == null || day >= From.Value.Date) && (To == null || day <= To.Value.Date) && (Days >> (((int)day.DayOfWeek + 6) % 7) & 1) == 1;
    }

    /// <summary>Packs, parts of a kilo and prices typed by hand are left out where an offer counts pieces.</summary>
    public bool Fits(OrderItem i) => i.Counts && !i.PriceTyped && !i.Discount.IsSet && (Products == null || Products.Contains(i.ProductId)) && Runs(i.Time)
        && (Kind < OfferKind.BuyGetFree || (!i.IsPack && i.Qty % Money.One == 0));

    public string What => Kind switch
    {
        OfferKind.Percent => $"{(Value / 100m).ToString("0.##")}% off", OfferKind.AmountOff => $"{Money.Format(Value)} off each",
        OfferKind.BuyGetFree => $"Buy {Buy}, get {Free} free", _ => $"{Buy} for {Money.Format(Value)}",
    };

    static string Clock(int m) => $"{m / 60:00}:{m % 60:00}";
    public string When
    {
        get
        {
            var parts = new List<string>();
            if (From != null || To != null) parts.Add($"{(From == null ? "" : From.Value.ToString("dd-MM-yyyy"))} to {(To == null ? "no end" : To.Value.ToString("dd-MM-yyyy"))}".Trim());
            if (Days != 127) parts.Add(string.Join(" ", DayNames.Where((_, n) => (Days >> n & 1) == 1)));
            if (Start != End) parts.Add($"{Clock(Start)} to {Clock(End)}");
            return parts.Count == 0 ? "Always" : string.Join(", ", parts);
        }
    }
    public static readonly string[] DayNames = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
    public override string ToString() => Name;
}

public static class Offers
{
    /// <summary>
    /// Puts the best offer on every item. Offers are never added together, and a discount given by hand goes before any offer.
    /// An item keeps the offer that ran when it was added, so a customer in the queue does not lose it.
    /// </summary>
    public static void Apply(IReadOnlyList<OrderItem> items, IReadOnlyList<Offer> offers)
    {
        foreach (var i in items) (i.OfferOff, i.OfferName) = (0, "");
        foreach (var o in offers.Where(o => o.Kind < OfferKind.BuyGetFree))
            foreach (var i in items.Where(o.Fits))
            {
                var off = Math.Clamp(o.Kind == OfferKind.Percent ? new Discount(DiscountKind.Percent, o.Value).On(i.Gross) : Money.Times(o.Value, i.Singles), 0, i.Gross);
                if (off > i.OfferOff) (i.OfferOff, i.OfferName) = (off, o.Name);
            }
        var used = new HashSet<OrderItem>();
        foreach (var o in offers.Where(o => o.Kind >= OfferKind.BuyGetFree))
        {
            var fit = items.Where(i => !used.Contains(i) && o.Fits(i)).ToList();
            var off = Share(o, fit);
            if (off.Sum() <= fit.Sum(i => i.OfferOff)) continue;
            for (var n = 0; n < fit.Count; n++) { (fit[n].OfferOff, fit[n].OfferName) = (off[n], off[n] > 0 ? o.Name : ""); used.Add(fit[n]); }
        }
    }

    /// <summary>What a "2 + 1 free" or "3 for" offer takes off each item.</summary>
    static long[] Share(Offer o, List<OrderItem> items)
    {
        var off = new long[items.Count];
        var size = o.Kind == OfferKind.BuyGetFree ? o.Buy + o.Free : o.Buy;
        var sets = size <= 0 ? 0 : items.Sum(i => i.Qty / Money.One) / size;
        if (sets == 0) return off;
        var free = o.Kind == OfferKind.BuyGetFree;
        var left = sets * (free ? o.Free : size);
        var order = Enumerable.Range(0, items.Count);
        foreach (var n in free ? order.OrderBy(n => items[n].Price) : order.OrderByDescending(n => items[n].Price))
        {
            var take = Math.Min(left, items[n].Qty / Money.One);
            off[n] = take * items[n].Price;
            if ((left -= take) == 0) break;
        }
        if (free) return off;
        // The set's price is shared over the pieces in it; the last one takes the rest.
        var (whole, save) = (off.Sum(), Math.Max(0, off.Sum() - sets * o.Value));
        var last = Array.FindLastIndex(off, x => x > 0);
        var given = 0L;
        for (var n = 0; n < off.Length; n++)
        {
            if (off[n] == 0) continue;
            off[n] = n == last ? save - given : Money.Round(save * (decimal)off[n] / whole);
            given += off[n];
        }
        return off;
    }
}

/// <summary>Special prices for some customers, for example shopkeepers who buy to sell again.</summary>
public class PriceList
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Off every product without a price of its own here, hundredths of a percent.</summary>
    public long Percent { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Product id → what one single costs these customers, tax included.</summary>
    public Dictionary<long, long> Prices { get; set; } = [];

    public long PriceOf(OrderItem i)
    {
        if (Prices.TryGetValue(i.ProductId, out var own)) return i.IsPack ? Math.Min(i.BasePrice, Money.Times(own, i.Contains)) : own;
        return i.BasePrice - new Discount(DiscountKind.Percent, Percent).On(i.BasePrice);
    }
    public override string ToString() => Name;
}

/// <summary>The notes a customer is likely to hand over for an amount.</summary>
public static class CashNotes
{
    public static List<long> For(long total)
    {
        if (total <= 0) return [];
        long[] notes = [50_00, 100_00, 500_00, 1000_00, 5000_00];
        return notes.Select(n => (total + n - 1) / n * n).Where(x => x > total).Distinct().Order().Take(4).ToList();
    }
}

/// <summary>A label from the shop's scale: two digits that mark it, five for the product's code, five for the grams, one check digit.</summary>
public static class ScaleLabel
{
    public static (string Code, long Qty)? Read(string s, string mark) =>
        mark.Length == 2 && s.StartsWith(mark) && Ean13.IsValid(s) && long.Parse(s[7..12]) is > 0 and var grams ? (s[2..7].TrimStart('0'), grams) : null;
}

public sealed partial class Shop
{
    // ------------------------------------------------------------------ offers

    public List<Offer> OfferList(bool enabledOnly = false)
    {
        static DateTime? Day(string s) => DateTime.TryParse(s, out var d) ? d : null;
        var list = _db.Query("SELECT o.*, p.name AS product_name, g.name AS group_name FROM offer o LEFT JOIN product p ON p.id = o.product_id LEFT JOIN product_group g ON g.id = o.group_id " +
            "WHERE o.enabled = 1 OR $1 = 0 ORDER BY o.name", r => new Offer
            {
                Id = r.Long("id"), Name = r.Text("name"), Kind = (OfferKind)r.Int("kind"), Value = r.Long("value"), Buy = r.Int("buy"), Free = r.Int("free"),
                ProductId = r.LongOrNull("product_id"), GroupId = r.LongOrNull("group_id"), From = Day(r.Text("starts")), To = Day(r.Text("ends")), Days = r.Int("days"),
                Start = r.Int("start_min"), End = r.Int("end_min"), Enabled = r.Bool("enabled"),
                ForText = r.Text("product_name") is { Length: > 0 } p ? p : r.Text("group_name") is { Length: > 0 } g ? "Group: " + g : "Everything",
            }, enabledOnly);
        if (list.All(o => o.GroupId == null)) { foreach (var o in list) o.Products = o.ProductId is { } id ? [id] : null; return list; }
        var groups = _db.Query("SELECT id, parent_id FROM product_group", r => (Id: r.Long("id"), Parent: r.LongOrNull("parent_id")));
        var products = _db.Query("SELECT id, group_id FROM product WHERE group_id IS NOT NULL", r => (Id: r.Long("id"), Group: r.Long("group_id")));
        foreach (var o in list)
        {
            if (o.ProductId is { } id) { o.Products = [id]; continue; }
            if (o.GroupId is not { } top) continue;
            var inside = new HashSet<long> { top };
            while (groups.Where(g => g.Parent is { } p && inside.Contains(p)).Any(g => inside.Add(g.Id))) { }
            o.Products = products.Where(p => inside.Contains(p.Group)).Select(p => p.Id).ToHashSet();
        }
        return list;
    }

    public void SaveOffer(Offer o)
    {
        o.Name = Need(o.Name, "Enter the offer's name. It is printed on the receipt.");
        NoTwin("offer", o.Id, o.Name, "There is already an offer with this name.");
        if (o.Kind == OfferKind.Percent && o.Value is <= 0 or > 10000) throw new ShopException("Enter a percent from 1 to 100.");
        if (o.Kind is OfferKind.AmountOff or OfferKind.SetForPrice && o.Value <= 0) throw new ShopException("Enter the amount.");
        if (o.Kind == OfferKind.BuyGetFree && (o.Buy < 1 || o.Free < 1)) throw new ShopException("Enter how many are bought and how many are free.");
        if (o.Kind == OfferKind.SetForPrice && o.Buy < 2) throw new ShopException("A set needs at least 2 pieces.");
        if (o.From is { } f && o.To is { } t && t.Date < f.Date) throw new ShopException("The last day is before the first one.");
        if ((o.Days & 127) == 0) throw new ShopException("Choose at least one day of the week.");
        var (isNew, before) = (o.Id == 0, Was(o.Id, () => OfferList(), x => x.Id));
        if (o.Id == 0) o.Id = _db.Insert("INSERT INTO offer (name) VALUES ($1)", o.Name);
        _db.Run("UPDATE offer SET name=$2, kind=$3, value=$4, buy=$5, free=$6, product_id=$7, group_id=$8, starts=$9, ends=$10, days=$11, start_min=$12, end_min=$13, enabled=$14 WHERE id=$1",
            o.Id, o.Name, o.Kind, o.Value, o.Buy, o.Free, o.ProductId, o.ProductId == null ? o.GroupId : null, o.From?.ToString("yyyy-MM-dd") ?? "", o.To?.ToString("yyyy-MM-dd") ?? "", o.Days & 127, o.Start, o.End, o.Enabled);
        if (_quiet == 0) Changed("Lists", "Offer", isNew, before, OfferList().First(x => x.Id == o.Id), Facts);
    }

    // ------------------------------------------------------------- price lists

    public List<PriceList> PriceLists(bool enabledOnly = false)
    {
        var list = _db.Query("SELECT * FROM price_list WHERE enabled = 1 OR $1 = 0 ORDER BY name",
            r => new PriceList { Id = r.Long("id"), Name = r.Text("name"), Percent = r.Long("percent"), Enabled = r.Bool("enabled") }, enabledOnly);
        var prices = _db.Query("SELECT * FROM price_list_item", r => (List: r.Long("list_id"), Product: r.Long("product_id"), Price: r.Long("price"))).ToLookup(x => x.List);
        foreach (var l in list) l.Prices = prices[l.Id].ToDictionary(x => x.Product, x => x.Price);
        return list;
    }

    public void SavePriceList(PriceList l) => _db.InTransaction(() =>
    {
        l.Name = Need(l.Name, "Enter the price list's name.");
        NoTwin("price_list", l.Id, l.Name, "There is already a price list with this name.");
        if (l.Percent is < 0 or > 10000) throw new ShopException("The discount must be between 0 and 100%.");
        if (l.Prices.Values.Any(p => p < 0)) throw new ShopException("Prices cannot be below zero.");
        var (isNew, before) = (l.Id == 0, Was(l.Id, () => PriceLists(), x => x.Id));
        if (l.Id == 0) l.Id = _db.Insert("INSERT INTO price_list (name) VALUES ($1)", l.Name);
        _db.Run("UPDATE price_list SET name=$2, percent=$3, enabled=$4 WHERE id=$1", l.Id, l.Name, l.Percent, l.Enabled);
        _db.Run("DELETE FROM price_list_item WHERE list_id = $1", l.Id);
        foreach (var (product, price) in l.Prices) _db.Run("INSERT INTO price_list_item (list_id, product_id, price) VALUES ($1,$2,$3)", l.Id, product, price);
        Changed("Lists", "Price list", isNew, before, l, Facts);
        return 0;
    });

    /// <summary>
    /// Sets each item's price for this customer and puts the running offers on. Called whenever the sale changes and again
    /// when it is paid, so the screen and the bill always agree.
    /// </summary>
    public void Prepare(Order o, IReadOnlyList<OrderItem>? only = null)
    {
        var items = only ?? o.Items;
        o.Whole = Flag("total.whole");
        var list = o.Customer?.PriceListId is { } id ? PriceLists(true).FirstOrDefault(l => l.Id == id) : null;
        foreach (var i in items.Where(i => i.Counts && !i.PriceTyped)) i.Price = list?.PriceOf(i) ?? i.BasePrice;
        Offers.Apply(items, OfferList(true));
    }

    public List<NameAmount> ByOffer(DateTime from, DateTime to) => _db.Query(
        $"SELECT i.offer AS k, SUM({Sign} * i.discount) AS a, SUM({Sign} * i.qty * i.contains / 1000) AS q, COUNT(DISTINCT d.id) AS n FROM document d {Items} " +
        "WHERE i.offer <> '' AND d.created_at >= $1 AND d.created_at < $2 GROUP BY k ORDER BY a DESC", r => new NameAmount(r.Text("k"), r.Long("a"), r.Long("q"), r.Int("n")), from.Date, to.Date.AddDays(1));
}
