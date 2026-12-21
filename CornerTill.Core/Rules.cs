using System.Globalization;

namespace CornerTill.Core;

/// <summary>A refusal written for the person at the till. Shown as it is.</summary>
public class ShopException(string message) : Exception(message);

/// <summary>Money is whole paisa, quantity is thousandths. Never floating point.</summary>
public static class Money
{
    public const long One = 1000;

    public static string Format(long paisa, int decimals = 2) =>
        (paisa / 100m).ToString("N" + decimals, CultureInfo.InvariantCulture);

    public static string FormatQty(long qty) =>
        (qty / 1000m).ToString("0.###", CultureInfo.InvariantCulture);

    public static bool TryParse(string? text, out long paisa)
    {
        paisa = 0;
        if (!TryNumber(text, out var d)) return false;
        paisa = Round(d * 100m);
        return true;
    }

    public static bool TryParseQty(string? text, out long qty)
    {
        qty = 0;
        if (!TryNumber(text, out var d)) return false;
        qty = Round(d * 1000m);
        return true;
    }

    static bool TryNumber(string? text, out decimal d)
    {
        d = 0;
        text = (text ?? "").Replace(",", "").Trim();
        return text.Length > 0
            && decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out d)
            && Math.Abs(d) < 100_000_000m;
    }

    public static long Round(decimal d) => (long)Math.Round(d, MidpointRounding.AwayFromZero);

    public static long Times(long price, long qty) => Round(price * (decimal)qty / One);
}

public enum DiscountKind { None, Percent, Fixed }

/// <summary>Percent is kept in hundredths (10% = 1000), fixed in paisa.</summary>
public readonly record struct Discount(DiscountKind Kind, long Value)
{
    public static readonly Discount None = new(DiscountKind.None, 0);
    public bool IsSet => Kind != DiscountKind.None && Value > 0;

    /// <summary>Never more than the amount it is taken from.</summary>
    public long On(long amount)
    {
        if (!IsSet || amount <= 0) return 0;
        var off = Kind == DiscountKind.Percent ? Money.Round(amount * (decimal)Value / 10000m) : Value;
        return Math.Clamp(off, 0, amount);
    }

    public override string ToString() => Kind switch
    {
        DiscountKind.Percent when IsSet => $"-{(Value / 100m).ToString("0.##", CultureInfo.InvariantCulture)}%",
        DiscountKind.Fixed when IsSet => $"-{Money.Format(Value)}",
        _ => "",
    };
}

public enum ServiceType { Takeaway, DineIn }

/// <summary>
/// The rule: takeaway is on and dine in is off to begin with, and the
/// choice is shown only when both are switched on.
/// </summary>
public readonly record struct ServiceRule(bool TakeawayOn, bool DineInOn)
{
    public bool ShowChoice => TakeawayOn && DineInOn;
    public ServiceType Start => TakeawayOn || !DineInOn ? ServiceType.Takeaway : ServiceType.DineIn;
    public static string Label(ServiceType t) => t == ServiceType.DineIn ? "Dine in" : "Takeaway";
}

public enum ItemState { New, Confirmed, Voided }

public class OrderItem
{
    public long Id { get; set; }
    public long ProductId { get; init; }
    public string Code { get; init; } = "";
    public string Name { get; init; } = "";
    public string Unit { get; init; } = "";
    /// <summary>How many singles are in one of these, thousandths. 1000 = it is a single.</summary>
    public long Contains { get; init; } = Money.One;
    public bool IsPack => Contains != Money.One;
    /// <summary>What leaves the shelf, in singles.</summary>
    public long Singles => Money.Times(Contains, Qty);
    /// <summary>Two cartons are not two pieces, so a pack is always named.</summary>
    public string NameAndPack => IsPack ? $"{Name} · {Unit}" : Name;
    public bool AllowFraction { get; init; }
    public bool PriceChangeAllowed { get; init; }
    /// <summary>What the customer pays for one, tax included.</summary>
    public long Price { get; set; }
    /// <summary>The shop's normal price, before a customer's price list.</summary>
    public long BasePrice { get; init; }
    /// <summary>Typed by hand: no price list or offer changes it any more.</summary>
    public bool PriceTyped { get; set; }
    /// <summary>What the running offer takes off; see <see cref="Offers.Apply"/>.</summary>
    public long OfferOff { get; set; }
    public string OfferName { get; set; } = "";
    /// <summary>All the product's taxes together, hundredths of a percent.</summary>
    public long TaxRate { get; init; }
    public long Qty { get; set; } = Money.One;
    public Discount Discount { get; set; }
    public string Comment { get; set; } = "";
    public int Round { get; set; } = 1;
    public DateTime Time { get; init; }
    public ItemState State { get; set; }
    public string VoidReason { get; set; } = "";

    public bool Counts => State != ItemState.Voided;
    public long Gross => Counts ? Money.Times(Price, Qty) : 0;
    public long ItemDiscount => Discount.IsSet ? Discount.On(Gross) : Math.Clamp(OfferOff, 0, Gross);
    public long Total => Gross - ItemDiscount;

    public OrderItem Copy(int round, DateTime time) => new()
    {
        ProductId = ProductId, Code = Code, Name = Name, Unit = Unit, Contains = Contains, AllowFraction = AllowFraction,
        PriceChangeAllowed = PriceChangeAllowed, Price = Price, BasePrice = BasePrice, PriceTyped = PriceTyped, TaxRate = TaxRate, Qty = Qty,
        Discount = Discount, Comment = Comment, Round = round, Time = time,
    };
}

public record LineAmounts(OrderItem Item, long Gross, long Discount, long Tax, long Total);

public record OrderTotals(long BeforeDiscount, long Discount, long Subtotal, long Tax, long Total,
    IReadOnlyList<LineAmounts> Lines)
{
    /// <summary>
    /// The cart discount is shared over the lines by amount, the last one taking
    /// the remainder, so the lines always add up to the bill.
    /// </summary>
    /// <param name="whole">What is over a whole rupee is left out, as part of the discount: nobody has coins for it.</param>
    public static OrderTotals Of(IEnumerable<OrderItem> items, Discount cart, bool taxFree, bool whole = false)
    {
        var live = items.Where(i => i.Counts).ToList();
        var sums = live.Select(i => WithoutTax(i.Total, i.TaxRate, taxFree)).ToList();
        var sum = sums.Sum();
        var cartOff = cart.On(sum);
        if (whole) cartOff += (sum - cartOff) % 100;
        var lines = new List<LineAmounts>();
        long shared = 0, tax = 0, before = 0;
        for (var n = 0; n < live.Count; n++)
        {
            var i = live[n];
            var off = n == live.Count - 1 ? cartOff - shared
                : sum == 0 ? 0 : Money.Round(cartOff * (decimal)sums[n] / sum);
            shared += off;
            var total = sums[n] - off;
            var gross = WithoutTax(i.Gross, i.TaxRate, taxFree);
            var lineTax = taxFree ? 0 : total - Net(total, i.TaxRate);
            tax += lineTax;
            before += gross;
            lines.Add(new(i, gross, gross - total, lineTax, total));
        }
        var grand = sum - cartOff;
        return new(before, before - grand, grand - tax, tax, grand, lines);
    }

    static long Net(long gross, long rate) => Money.Round(gross * 10000m / (10000m + rate));
    static long WithoutTax(long gross, long rate, bool taxFree) => taxFree ? Net(gross, rate) : gross;
}

/// <summary>The sale on the screen. Items stay "new" until the sale is saved.</summary>
public class Order
{
    public long Id { get; set; }
    public string Number { get; set; } = "";
    /// <summary>Who it is for while it is on hold: "Blue car", "Aunt of Bilal".</summary>
    public string Note { get; set; } = "";
    public List<OrderItem> Items { get; } = [];
    public Discount Discount { get; set; }
    public Customer? Customer { get; set; }
    public ServiceType Service { get; set; }
    public bool Locked { get; set; }
    public bool TaxFree { get; set; }
    public string UserName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    /// <summary>The cashier said this customer is at least so old, so it is asked once for each sale.</summary>
    public int AgeChecked { get; set; }
    /// <summary>The quotation this sale was opened from; paying it marks that quotation sold.</summary>
    public long? QuoteId { get; set; }

    public OrderTotals Totals => OrderTotals.Of(Items, Discount, TaxFree || Customer?.TaxExempt == true, Whole);
    /// <summary>The shop leaves out what is over a whole rupee.</summary>
    public bool Whole { get; set; }
    public int NewItems => Items.Count(i => i.State == ItemState.New);
    public bool HasItems => Items.Any(i => i.Counts);
    public int LastRound => Items.Where(i => i.State != ItemState.New).Select(i => i.Round).DefaultIfEmpty(0).Max();
    public int NextRound => LastRound + 1;
    public IEnumerable<int> Rounds => Items.Where(i => i.Counts).Select(i => i.Round).Distinct().Order();

    public OrderItem Add(Product p, long qty, bool rowPerItem, DateTime now, ProductPack? pack = null)
    {
        NotLocked();
        Sane(qty);
        if (pack != null && qty % Money.One != 0) throw new ShopException($"A {pack.Label} is sold in whole numbers only.");
        var item = Make(p, pack, qty, NextRound, now);
        if (!rowPerItem)
        {
            var same = Items.LastOrDefault(i => i.State == ItemState.New && i.ProductId == p.Id
                && i.Unit == item.Unit && i.Contains == item.Contains && i.BasePrice == item.BasePrice && !i.PriceTyped && i.Comment == "" && !i.Discount.IsSet);
            if (same != null) { Sane(same.Qty + qty); same.Qty += qty; return same; }
        }
        Items.Add(item);
        return item;
    }

    static OrderItem Make(Product p, ProductPack? pack, long qty, int round, DateTime time) => new()
    {
        ProductId = p.Id, Code = p.Code, Name = p.Name, Unit = pack?.Label ?? p.UnitName, Contains = pack?.Contains ?? Money.One,
        AllowFraction = pack == null && p.AllowFraction, PriceChangeAllowed = p.PriceChangeAllowed, Price = p.PriceOf(pack), BasePrice = p.PriceOf(pack), TaxRate = p.TaxRate,
        Qty = qty, Round = round, Time = time,
    };

    /// <summary>The same item as a carton instead of a piece, or the other way round, at that pack's price.</summary>
    public OrderItem SetPack(OrderItem item, Product p, ProductPack? pack)
    {
        NotLocked();
        if (item.State != ItemState.New) throw new ShopException("This item is already saved. Delete it or add another one.");
        if (pack != null && item.Qty % Money.One != 0) throw new ShopException($"A {pack.Label} is sold in whole numbers only.");
        var next = Make(p, pack, item.Qty, item.Round, item.Time);
        next.Comment = item.Comment;
        if (item.Discount.Kind == DiscountKind.Percent) next.Discount = item.Discount;
        Items[Items.IndexOf(item)] = next;
        return next;
    }

    /// <summary>A barcode that lands in the quantity box must never become a quantity.</summary>
    static void Sane(long qty)
    {
        if (qty <= 0) throw new ShopException("The quantity must be more than zero.");
        if (qty >= 100_000 * Money.One) throw new ShopException("This quantity is too large. Was a barcode typed into it?");
    }

    public void SetQty(OrderItem item, long qty)
    {
        NotLocked();
        if (item.State != ItemState.New) throw new ShopException("This item is already saved. Delete it or add another one.");
        Sane(qty);
        if (!item.AllowFraction && qty % Money.One != 0)
            throw new ShopException($"{item.Name} is sold in whole numbers only.");
        item.Qty = qty;
    }

    public void SetPrice(OrderItem item, long price)
    {
        NotLocked();
        if (!item.PriceChangeAllowed) throw new ShopException($"Price change is not allowed for \"{item.Name}\".");
        if (price < 0) throw new ShopException("The price cannot be below zero.");
        item.Price = price;
        item.PriceTyped = true;
    }

    /// <summary>The product was changed while it is on this sale: new items take its new name and price, unless a price was typed.</summary>
    public void Follow(Product p)
    {
        foreach (var i in Items.Where(i => i.State == ItemState.New && i.ProductId == p.Id && !i.PriceTyped).ToList())
        {
            var pack = p.Packs.FirstOrDefault(k => k.Label == i.Unit && k.Contains == i.Contains);
            if (i.IsPack && pack == null) continue;
            var next = Make(p, pack, i.Qty, i.Round, i.Time);
            (next.Comment, next.Discount) = (i.Comment, i.Discount);
            if (!next.AllowFraction && next.Qty % Money.One != 0) continue;
            Items[Items.IndexOf(i)] = next;
        }
    }

    public void RepeatRound(DateTime now)
    {
        NotLocked();
        var live = Items.Where(i => i.Counts && i.State == ItemState.Confirmed).ToList();
        if (live.Count == 0) throw new ShopException("There is no saved round to repeat yet.");
        var last = live.Max(i => i.Round);
        var round = NextRound;
        Items.AddRange(live.Where(i => i.Round == last).Select(i => i.Copy(round, now)).ToList());
    }

    public void NotLocked()
    {
        if (Locked) throw new ShopException("This sale is locked. Press F8 for a new sale; only a manager can unlock this one.");
    }
}
